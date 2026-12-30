using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Portal;
using Requestarr.Core.Provisioning;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.Portal
{
    // Live: a movie, a show and an artist nobody requested, in the test Radarr, Sonarr and Lidarr: what each one's page in
    // the web app says of it and of what a real Plex shows (LivePlexScenario); a show Plex hasn't got and a movie it has under
    // another's name, both put right from their pages; and the movie removed from its page, which is then gone. Removes the
    // titles, their files and what the script made. Never runs in CI (ManualTest).
    //   set -a; . docker/secrets.env; set +a
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveLibraryTitleFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LiveLibraryTitleFixture : LivePlexScenario
    {
        private const int Heat = 949;
        private const int Ronin = 8195;
        private const int NewShow = 371980;
        private const string Portishead = "8f6bd1e4-fbe1-4f50-aa9b-94c450ec0f11";
        private const string MissingShow = "missing show";
        private static readonly TimeSpan Within = TimeSpan.FromMinutes(3);
        private static readonly Actor WebAdmin = Actor.Web("qa-checks");

        private ISonarrApi SonarrLive => Mocker.Resolve<ISonarrApi>();

        private ILidarrApi LidarrLive => Mocker.Resolve<ILidarrApi>();

        private BackendInstance LidarrInstance => Mocker.Resolve<IBackendService>().Default(ContentType.Music);

        private PortalLibrary Pages => Mocker.Resolve<PortalLibrary>();

        protected override void UseBackends()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.LidarrKey))
            {
                Assert.Ignore("LIDARR_TEST_API_KEY not set");
            }

            base.UseBackends();
        }

        protected override BackendsProvisioning Connections()
        {
            var connections = base.Connections();
            connections.Lidarr = new() { new() { Name = "Lidarr (test)", Url = LiveDev.LidarrUrl, ApiKey = LiveDev.LidarrKey, DefaultAccess = "auto", QualityProfile = "Standard", RootFolder = "/data/music", MetadataProfile = "Standard" } };

            return connections;
        }

        [SetUp]
        public Task StartClean()
        {
            Mocker.SetConstant<IPortalQueries>(Mocker.Resolve<PortalQueries>());
            ConnectPlex((string)Apps["plex"]);

            return RemoveTitlesAsync();
        }

        [TearDown]
        public Task RemoveTitlesAsync() => Task.WhenAll(
            RemoveAsync(RadarrLive, RadarrInstance, t => t.TmdbId == Heat),
            RemoveAsync(SonarrLive, SonarrInstance, t => t.TvdbId == NewShow),
            RemoveAsync(LidarrLive, LidarrInstance, t => t.MusicBrainzId == Portishead));

        [Test]
        public async Task a_title_nobody_requested_is_looked_at_put_right_and_removed_from_its_page()
        {
            var movie = await AddMovieAsync();
            await ScanAsync(MovieLibrary);
            await UntilAsync(() => ShownAsync(MovieLibrary), all => IsShown(all, $"tmdb://{Heat}"), Within);

            // Looked through while it's empty: Plex passes over a single folder of it then, so the fix has it look at everything.
            await ScanAsync(ShowLibrary);
            var show = await AddShowAsync();
            var artist = await AddArtistAsync();

            var movies = await PageAsync("movie", RadarrInstance, movie, ShownState.Right);
            movies.Label.Should().Be("Heat (1995)");
            movies.Downloaded.Quality.Should().Be("WEBDL-1080p");
            var shows = await PageAsync("show", SonarrInstance, show, ShownState.Missing);
            shows.Downloaded.Seasons.Should().Equal(1);
            shows.Downloaded.Parts.Should().Be(2);
            var artists = await PageAsync("artist", LidarrInstance, artist, null);
            artists.Downloaded.Should().BeNull("nothing of it has come in");

            await ListedAsync("Heat (1995)", "Portishead");

            await FixAsync(MissingShow, SonarrInstance, show);
            await PageAsync($"{MissingShow} fixed", SonarrInstance, show, ShownState.Right);

            await ShowAsAsync(MovieLibrary, Ronin);
            await PageAsync("wrong movie", RadarrInstance, movie, ShownState.AsAnother);
            await FixAsync("wrong movie", RadarrInstance, movie);
            await PageAsync("wrong movie fixed", RadarrInstance, movie, ShownState.Right);

            var removed = await Mocker.Resolve<PortalActions>().StartLibraryRemovalAsync(RadarrInstance.Id, movie, new List<int>(), true, WebAdmin);
            var gone = await Pages.PageAsync(RadarrInstance.Id, movie);
            Log($"[removed] {removed.Message} | its page: {gone.Error ?? gone.Value?.Label ?? "no longer in the library"}");
            removed.Success.Should().BeTrue();
            gone.Error.Should().BeNull();
            gone.Value.Should().BeNull();
        }

        private async Task<IReadOnlyList<PortalNotRequestedTitle>> ListAsync() => (await Mocker.Resolve<PortalNotRequested>().TitlesAsync(null)).Titles;

        // Requests, then Not requested: from the apps' own lists, with a size once something is in.
        private async Task ListedAsync(string withFiles, string empty)
        {
            var listed = await UntilAsync(() => ListAsync(), all => all.Any(t => t.Title == withFiles && t.Downloaded > 0) && all.Any(t => t.Title == empty), Within);
            var (there, none) = (listed.Single(t => t.Title == withFiles), listed.Single(t => t.Title == empty));
            Log($"[not requested] {there.Title} in {there.Instance}, {there.Downloaded} bytes, added {there.Added:u}; {none.Title}: {none.Downloaded?.ToString() ?? "nothing yet"}");
            there.Added.Should().BeAfter(DateTime.UtcNow.AddHours(-1));
            none.Downloaded.Should().BeNull();
        }

        // Downloaded by Radarr itself: its release says which movie the file is, which a fix goes by.
        private async Task<int> AddMovieAsync()
        {
            await OfferAsync(new { name = "Heat.1995.1080p.WEB-DL.H264-FAKE", tmdbid = Heat, imdbid = "tt0113277" });
            var movie = await RadarrLive.LookupTmdbAsync(RadarrInstance.Config, Heat);
            var id = await RadarrLive.AddMovieAsync(RadarrInstance.Config, movie, await ProfileAsync(RadarrLive, RadarrInstance), "/data/movies");
            await UntilAsync(() => RadarrLive.GetFilesAsync(RadarrInstance.Config, id), f => f.Count == 1, Within);

            return id;
        }

        private async Task<int> AddShowAsync()
        {
            var show = await SonarrLive.LookupTvdbAsync(SonarrInstance.Config, NewShow);
            var id = await SonarrLive.AddSeriesAsync(SonarrInstance.Config, show, await ProfileAsync(SonarrLive, SonarrInstance), "/data/tv", "standard", new[] { 1 }, false);
            await UntilAsync(() => SonarrLive.GetEpisodesAsync(SonarrInstance.Config, id), e => e.Any(x => x.SeasonNumber == 1), Within);
            var folder = (await SonarrLive.GetItemAsync(SonarrInstance.Config, id)).Path;

            foreach (var episode in new[] { 1, 2 })
            {
                LiveStackScript.Run(Script, "make", $"{folder}/Season 1/Severance - S01E0{episode} WEBDL-1080p.mkv");
            }

            await SendAsync(HttpMethod.Post, $"{LiveDev.SonarrUrl}/api/v3/command", JObject.FromObject(new { name = "RescanSeries", seriesId = id }), LiveDev.SonarrKey);
            await UntilAsync(() => SonarrLive.GetFilesAsync(SonarrInstance.Config, id), f => f.Count == 2, Within);

            return id;
        }

        private async Task<int> AddArtistAsync()
        {
            var artist = await LidarrLive.LookupArtistAsync(LidarrInstance.Config, Portishead);
            var metadata = (await LidarrLive.GetMetadataProfilesAsync(LidarrInstance.Config)).First(p => p.Name == "Standard").Id;

            return await LidarrLive.AddArtistAsync(LidarrInstance.Config, artist, new ArtistOptions(await ProfileAsync(LidarrLive, LidarrInstance), metadata, "/data/music", false, Array.Empty<string>()));
        }

        private static async Task<int> ProfileAsync(IBackendApi api, BackendInstance instance) => (await api.GetQualityProfilesAsync(instance.Config)).First(p => p.Name == instance.Config.QualityProfile).Id;

        // Plex given another title's information for its only entry there.
        private async Task ShowAsAsync(int library, int tmdbId)
        {
            var key = (string)(await ShownAsync(library)).Single()["ratingKey"];
            var other = (await PlexAsync(HttpMethod.Get, $"/library/metadata/{key}/matches?manual=1&title=tmdb-{tmdbId}"))["MediaContainer"]["SearchResult"][0];
            await PlexAsync(HttpMethod.Put, $"/library/metadata/{key}/match?guid={Uri.EscapeDataString((string)other["guid"])}&name={Uri.EscapeDataString((string)other["name"])}");
            await UntilAsync(() => ShownAsync(library), all => IsShown(all, $"tmdb://{tmdbId}"), Within);
        }

        // The title's page, with what Plex shows for it. looks: what that should be, null when there's nothing to look for.
        private async Task<PortalLibraryPage> PageAsync(string part, BackendInstance instance, int item, ShownState? looks)
        {
            var read = await Pages.PageAsync(instance.Id, item);
            read.Error.Should().BeNull();
            var page = read.Value;
            page.Should().NotBeNull($"{instance.Name} has the {part}");
            var look = (await Pages.ServerLookAsync(instance.Id, item)).Look;
            var files = page.Downloaded;
            Log($"[{part}] {page.Label} in {page.Instance}: {(files == null ? "nothing yet" : $"{files.Quality}, {files.Size} bytes, seasons {string.Join(",", files.Seasons)}, {files.Parts} parts")}; in {page.Server}: {look?.State.ToString() ?? "not asked"} {look?.As}; picture {page.Media.Poster}; opens {page.Media.OpenUrl}");
            page.RequestId.Should().BeNull();
            page.Media.Poster.Should().StartWith("http");
            page.Media.OpenUrl.Should().StartWith(instance.Config.Url);
            (look?.State).Should().Be(looks);

            return page;
        }

        private async Task FixAsync(string part, BackendInstance instance, int item)
        {
            var fix = Mocker.Resolve<PortalMediaServerFix>();
            var asked = await fix.StartAsync(instance.Id, item, WebAdmin);
            var state = await UntilAsync(() => Task.FromResult(fix.StateOf(instance.Id, item)), s => !s.IsRunning, Within);
            Log($"[{part}] Fix in Plex: {asked.Message} -> {state.Message} {Mocker.Resolve<IMediaServerFixes>().LatestFor(instance.Id, item)?.Reason}");
            asked.Success.Should().BeTrue();
            state.Succeeded.Should().BeTrue();
        }
    }
}
