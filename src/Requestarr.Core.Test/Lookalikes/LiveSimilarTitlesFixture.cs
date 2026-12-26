using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using Requestarr.Core.Backends;
using Requestarr.Core.Lookalikes;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Provisioning;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.Lookalikes
{
    // Live: titles that differ only by "The" or "A", or by their year, from the request to the file and what Plex shows, on
    // the dev stack's TEST Sonarr and Radarr (in the automated run, its lane's own). A stand-in finds releases by a title's
    // ID, as indexers do, some of them named as the other title and of a better quality, so only the name tells them apart. It
    // "downloads" them, and a Plex of its own matches the files itself (docker/test-similar-titles.py). Interactions run
    // in process. Removes the titles, their files and what the script made. Never runs in CI (ManualTest).
    //   set -a; . docker/secrets.env; set +a
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveSimilarTitlesFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LiveSimilarTitlesFixture : FeedScenario
    {
        private const string Script = "test-similar-titles.py";
        private const string Good = "1080p.WEB-DL.H264-FAKE";
        private const string Better = "1080p.BluRay.x264-FAKE";
        private const string Plain = "/data/similar-plain";
        private const int MovieLibrary = 1;
        private const int ShowLibrary = 2;
        private const int PlainLibrary = 3;
        private const int Kingdom = 469578;
        private const int TheKingdom = 462015;

        private static readonly Movie Runner = new(1377237, "tt31349844", "Runner", 2026);
        private static readonly Movie TheRunner = new(1386315, "tt34564059", "The Runner", 2026);
        private static readonly Movie GoodPerson = new(742755, "tt15426988", "Good Person", 2021);
        private static readonly Movie AGoodPerson = new(749807, null, "A Good Person", 2020);
        private static readonly Movie Monster2022 = new(896166, "tt15816392", "Monster", 2022);
        private static readonly Movie Monster2023 = new(1050035, "tt23736044", "Monster", 2023);
        private static readonly Movie Heat = new(949, "tt0113277", "Heat", 1995);
        private static readonly Movie[] Movies = { Runner, TheRunner, GoodPerson, AGoodPerson, Monster2022, Monster2023, Heat };
        private static readonly TimeSpan ImportWithin = TimeSpan.FromMinutes(3);
        private static readonly TimeSpan ScanWithin = TimeSpan.FromMinutes(3);
        private static readonly TimeSpan LookAgain = TimeSpan.FromSeconds(3);

        // The test Radarr's own naming, put back when the check is done with it.
        private JObject _namingBefore;

        private static JObject Apps { get; set; }

        private IHttpClient Http => Mocker.Resolve<IHttpClient>();

        private IRadarrApi RadarrLive => Mocker.Resolve<IRadarrApi>();

        private BackendInstance RadarrInstance => Mocker.Resolve<IBackendService>().Default(ContentType.Movie);

        private BackendInstance SonarrInstance => Mocker.Resolve<IBackendService>().Default(ContentType.Tv);

        [OneTimeSetUp]
        public void StartApps()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.RadarrKey) || string.IsNullOrWhiteSpace(LiveDev.SonarrKey))
            {
                Assert.Ignore("RADARR_TEST_API_KEY / SONARR_TEST_API_KEY not set");
            }

            Apps = JObject.Parse(LiveStackScript.Run(Script, "up"));
        }

        [OneTimeTearDown]
        public void StopApps()
        {
            if (Apps != null)
            {
                LiveStackScript.Run(Script, "down");
            }
        }

        protected override void UseBackends()
        {
            UseRealHttp();
            Mocker.SetConstant<IRadarrApi>(Mocker.Resolve<RadarrApi>());
            Mocker.SetConstant<ISonarrApi>(Mocker.Resolve<SonarrApi>());
            Mocker.SetConstant<IBackendService>(Mocker.Resolve<BackendService>());
            Mocker.Resolve<IBackendService>().SyncFromProvisioning(new BackendsProvisioning
            {
                Radarr = new() { new() { Name = "Radarr (test)", Url = LiveDev.RadarrUrl, ApiKey = LiveDev.RadarrKey, DefaultAccess = "auto", QualityProfile = "HD-1080p", RootFolder = "/data/movies", Default = true } },
                Sonarr = new() { new() { Name = "Sonarr (test)", Url = LiveDev.SonarrUrl, ApiKey = LiveDev.SonarrKey, DefaultAccess = "auto", QualityProfile = "HD-1080p", RootFolder = "/data/tv", Default = true } }
            });
        }

        [SetUp]
        public async Task StartClean()
        {
            Now = DateTime.UtcNow;
            await SetAccess(Alice, "movie", "auto");
            await SetAccess(Alice, "tv", "auto");
            var plex = new MediaServerDefinition { Id = 1, Name = "Plex", Implementation = "Plex", Enable = true, Settings = new PlexSettings { AuthToken = "none", ServerId = "check", Url = (string)Apps["plex"] } };
            Mocker.SetConstant<IPlexServerApi>(Mocker.Resolve<PlexServerApi>());
            var server = Mocker.Resolve<Plex>();
            server.Definition = plex;
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition> { plex });
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.GetInstance(plex)).Returns(server);
            await RemoveTitlesAsync();
        }

        [TearDown]
        public Task CleanUp() => RemoveTitlesAsync();

        [TestCase(false)]
        [TestCase(true)]
        public async Task runner_and_the_runner_both_end_with_their_own_file_in_either_order(bool isTheRunnerFirst)
        {
            await OfferAsync(Named(Runner, Good), Named(TheRunner, Good), Named(Runner, Better, foundAs: TheRunner), Named(TheRunner, Better, foundAs: Runner));
            var order = isTheRunnerFirst ? new[] { TheRunner, Runner } : new[] { Runner, TheRunner };

            foreach (var movie in order)
            {
                await RequestedAsync("the pair", movie);
            }

            foreach (var movie in order)
            {
                await HasItsOwnFileAsync("the pair", movie);
            }

            await ShowsAsync("the pair", order);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task only_one_of_the_two_requested(bool isTheRunner)
        {
            var (asked, other) = isTheRunner ? (TheRunner, Runner) : (Runner, TheRunner);
            await OfferAsync(Named(other, Better, foundAs: asked), Named(asked, Good));

            await RequestedAsync("only one", asked);

            await HasItsOwnFileAsync("only one", asked);
            await ShowsAsync("only one", asked);
        }

        [Test]
        public async Task a_pair_that_differs_by_a_and_one_name_in_two_years()
        {
            await OfferAsync(
                Named(GoodPerson, Good),
                Named(AGoodPerson, Good),
                Named(AGoodPerson, Better, foundAs: GoodPerson),
                Named(GoodPerson, Better, foundAs: AGoodPerson),
                Named(Monster2022, Good),
                Named(Monster2023, Good),
                Named(Monster2023, Better, foundAs: Monster2022),
                Named(Monster2022, Better, foundAs: Monster2023));
            var all = new[] { GoodPerson, AGoodPerson, Monster2022, Monster2023 };

            foreach (var movie in all)
            {
                await RequestedAsync("A, and the year", movie);
            }

            foreach (var movie in all)
            {
                await HasItsOwnFileAsync("A, and the year", movie);
            }

            await ShowsAsync("A, and the year", all);
        }

        [Test]
        public async Task an_ordinary_movie_goes_in_as_it_always_did()
        {
            await OfferAsync(Named(Heat, Good));

            var request = await RequestedAsync("ordinary", Heat);
            await HasItsOwnFileAsync("ordinary", Heat);

            var item = await RadarrLive.GetItemAsync(RadarrInstance.Config, request.ExternalItemId.Value);
            var tags = (JArray)(await RadarrAsync(HttpMethod.Get, $"movie/{request.ExternalItemId}"))["tags"];
            Log($"[ordinary] folder {item.Path}, {tags.Count} tags, {(await RadarrLive.GetReleaseProfilesAsync(RadarrInstance.Config)).Count} release profiles, {Mocker.Resolve<ITitleWatchRepository>().All().Count()} watched");
            item.Path.Should().Be("/data/movies/Heat (1995)");
            tags.Should().BeEmpty();
            Mocker.Resolve<ITitleWatchRepository>().All().Should().BeEmpty();
            await ShowsAsync("ordinary", Heat);
        }

        [Test]
        public async Task two_shows_each_get_their_own_episode()
        {
            object Episode(string name, string quality, int tvdbId) => new { name = $"{name}.2025.S01E01.{quality}", tvdbid = tvdbId };
            await OfferAsync(Episode("Kingdom", Good, Kingdom), Episode("The.Kingdom", Good, TheKingdom), Episode("Kingdom", Better, TheKingdom), Episode("The.Kingdom", Better, Kingdom));
            var sonarr = Mocker.Resolve<ISonarrApi>();

            foreach (var (tvdbId, name) in new[] { (Kingdom, "Kingdom"), (TheKingdom, "The.Kingdom") })
            {
                await AskSeasons(Alice, tvdbId, 1);
                var request = RequestStore.All().Single(r => r.TvdbId == tvdbId);
                var episode = (await sonarr.GetEpisodesAsync(SonarrInstance.Config, request.ExternalItemId.Value)).First(e => e.SeasonNumber == 1 && e.EpisodeNumber == 1);
                await sonarr.SearchEpisodesAsync(SonarrInstance.Config, new[] { episode.Id });
                var file = (await UntilAsync(() => sonarr.GetFilesAsync(SonarrInstance.Config, request.ExternalItemId.Value), f => f.Count > 0, ImportWithin)).First();
                Log($"[shows] {request.Title}: {file.Path} from {file.Release}");
                file.Path.Should().Contain($"{{tvdb-{tvdbId}}}/");
                file.Release.Should().StartWith($"{name}.2025.S01E01").And.Contain("WEB-DL");
            }

            await ScanAsync(ShowLibrary);
            var shown = await UntilAsync(() => ShownAsync(ShowLibrary), all => IsShown(all, $"tvdb://{Kingdom}") && IsShown(all, $"tvdb://{TheKingdom}"), ScanWithin);
            Log($"[shows] Plex: {string.Join("; ", shown.Select(Describe))}");
            IsShown(shown, $"tvdb://{Kingdom}").Should().BeTrue();
            IsShown(shown, $"tvdb://{TheKingdom}").Should().BeTrue();
        }

        // An admin picks the other title's release for this one, whatever its release profile says: the wrong file gets in,
        // and is caught.
        [Test]
        public async Task the_other_titles_file_is_caught_and_the_right_one_takes_its_place()
        {
            await OfferAsync(Named(TheRunner, Better, foundAs: Runner));
            var request = await RequestedAsync("caught", Runner);
            var movie = request.ExternalItemId.Value;
            var release = (await RadarrListAsync($"release?movieId={movie}")).Single();
            Log($"[caught] Radarr on {release["title"]}: {string.Join(" ", release["rejections"])}");
            await RadarrAsync(HttpMethod.Post, "release", new JObject { ["guid"] = release["guid"], ["indexerId"] = release["indexerId"], ["movieId"] = movie });
            var wrong = (await UntilAsync(() => RadarrLive.GetFilesAsync(RadarrInstance.Config, movie), f => f.Count > 0, ImportWithin)).Single();
            Log($"[caught] in Runner's folder: {wrong.Path}, from {wrong.Release}");

            await IsPutRightAsync("caught", request);
        }

        // What happened before the two were told apart, with their release profiles off: Radarr takes the release by its ID,
        // then the finished download by its name, for the other movie, and waits for a person.
        [Test]
        public async Task the_other_titles_download_that_got_stuck_is_blocked_and_searched_again()
        {
            await OfferAsync();
            var request = await RequestedAsync("stuck", Runner);
            var other = await RequestedAsync("stuck", TheRunner);

            foreach (var profile in await RadarrLive.GetReleaseProfilesAsync(RadarrInstance.Config))
            {
                profile.Enabled = false;
                await RadarrLive.SaveReleaseProfileAsync(RadarrInstance.Config, profile);
            }

            await OfferAsync(Named(TheRunner, Better, foundAs: Runner));
            await RadarrLive.SearchAsync(RadarrInstance.Config, request.ExternalItemId.Value);
            var queued = (await UntilAsync(() => RadarrLive.GetDownloadsAsync(RadarrInstance.Config), q => q.Any(d => d.IsStuck), ImportWithin)).Single();
            Log($"[stuck] grabbed for movie {request.ExternalItemId}, waiting in Radarr under movie {queued.ItemId}");
            queued.ItemId.Should().Be(other.ExternalItemId);

            await IsPutRightAsync("stuck", request);
        }

        // A file somebody put there, that Radarr never searched for: only its name speaks against it.
        [Test]
        public async Task a_file_that_cant_be_told_stays_and_the_admins_are_asked()
        {
            await OfferAsync();
            var request = await RequestedAsync("can't tell", Runner);
            var movie = request.ExternalItemId.Value;
            var left = (string)(await SendAsync(HttpMethod.Post, $"{Apps["standIn"]}/stand-in/leave", new JObject { ["name"] = ReleaseOf(TheRunner, Better) }))["path"];
            await ImportByHandAsync(movie, left);

            await Availability.CheckAllAsync();

            var files = await RadarrLive.GetFilesAsync(RadarrInstance.Config, movie);
            Log($"[can't tell] the admins read \"{AdminLine()}\"; still there: {files.Single().Path}");
            AdminLine().Should().Be("Check **Runner** (2026): the file may be another title.");
        }

        // Files that were there before, named as most libraries name them and in folders without an ID: Plex puts the two
        // under one title.
        [Test]
        public async Task plex_showing_the_wrong_movie_is_corrected_by_its_id()
        {
            await OfferAsync(Named(Runner, Good), Named(TheRunner, Good));
            await RenameFilesAsync();

            foreach (var movie in new[] { Runner, TheRunner })
            {
                var request = await RequestedAsync("plex", movie);
                await HasItsOwnFileAsync("plex", movie);
                await MoveToAsync(request.ExternalItemId.Value, $"{Plain}/{movie.Title} ({movie.Year})");
            }

            await ScanAsync(PlainLibrary);
            var before = await UntilAsync(() => ShownAsync(PlainLibrary), all => all.SelectMany(PathsOf).Count() == 2, ScanWithin);
            Log($"[plex] on its own: {string.Join("; ", before.Select(Describe))}");
            (IsShown(before, Id(Runner)) && IsShown(before, Id(TheRunner))).Should().BeFalse("that's the fault");

            foreach (var request in RequestStore.All().ToList())
            {
                Mocker.Resolve<IMatchCheck>().Queue(ContentType.Movie, request.BackendId.Value, request.ExternalItemId.Value);
            }

            await Mocker.Resolve<IMatchCheck>().CheckAsync();
            await ShowsAsync("plex", PlainLibrary, Runner, TheRunner);
        }

        // A release a stand-in search for foundAs (the movie itself, or another it's wrongly listed under) finds.
        private static object Named(Movie movie, string quality, Movie foundAs = null) =>
            new { name = ReleaseOf(movie, quality), tmdbid = (foundAs ?? movie).TmdbId, imdbid = (foundAs ?? movie).ImdbId ?? "tt0" };

        private static string ReleaseOf(Movie movie, string quality) => $"{movie.Title.Replace(' ', '.')}.{movie.Year}.{quality}";

        private static string Id(Movie movie) => $"tmdb://{movie.TmdbId}";

        private Task OfferAsync(params object[] releases) => SendAsync(HttpMethod.Post, $"{Apps["standIn"]}/stand-in/offer", JArray.FromObject(releases));

        private async Task<Request> RequestedAsync(string part, Movie movie)
        {
            await PendingMovie(Alice, movie.TmdbId);
            var request = RequestStore.All().Single(r => r.TmdbId == movie.TmdbId);
            request.Status.Should().Be(RequestStatus.Approved);
            Log($"[{part}] {request.Label} requested, in Radarr as {request.ExternalItemId}");

            return request;
        }

        private async Task HasItsOwnFileAsync(string part, Movie movie)
        {
            var request = RequestStore.All().Single(r => r.TmdbId == movie.TmdbId);
            var files = await UntilAsync(() => RadarrLive.GetFilesAsync(RadarrInstance.Config, request.ExternalItemId.Value), f => f.Count > 0, ImportWithin);
            var file = files.Single();
            await Availability.CheckAllAsync();
            Log($"[{part}] {movie.Title} ({movie.Year}): {file.Path} from {file.Release}; the request is {Reload(request.Id).Status}");
            file.Release.Should().Be(ReleaseOf(movie, Good));
            file.Path.Should().StartWith($"/data/movies/{movie.Title} ({movie.Year})");
            Reload(request.Id).Status.Should().Be(RequestStatus.Available);
        }

        // Plex shows each of them, under its own ID, with only its own file.
        private Task ShowsAsync(string part, params Movie[] movies) => ShowsAsync(part, MovieLibrary, movies);

        private async Task ShowsAsync(string part, int library, params Movie[] movies)
        {
            var files = new Dictionary<Movie, string>();

            foreach (var movie in movies)
            {
                var request = RequestStore.All().Single(r => r.TmdbId == movie.TmdbId);
                files[movie] = (await RadarrLive.GetFilesAsync(RadarrInstance.Config, request.ExternalItemId.Value)).Single().Path;
            }

            bool IsRight(List<JToken> all) => movies.All(m => all.Count(e => IdsOf(e).Contains(Id(m)) && PathsOf(e).SequenceEqual(new[] { files[m] })) == 1);
            await ScanAsync(library);
            var shown = await UntilAsync(() => ShownAsync(library), IsRight, ScanWithin);
            Log($"[{part}] Plex: {string.Join("; ", shown.Select(Describe))}");
            IsRight(shown).Should().BeTrue("Plex shows each under its own ID, with its own file");
        }

        private async Task IsPutRightAsync(string part, Request request)
        {
            await OfferAsync(Named(TheRunner, Better, foundAs: Runner), Named(Runner, Good));
            await Availability.CheckAllAsync();

            var blocked = (await RadarrAsync(HttpMethod.Get, "blocklist"))["records"].Select(b => (string)b["sourceTitle"]).ToList();
            Log($"[{part}] the admins read \"{AdminLine()}\"; blocked: {string.Join(", ", blocked)}; the request is {Reload(request.Id).Status}");
            AdminLine().Should().Be("Runner arrived as **The Runner** (2026). Removed, and searching again.");
            blocked.Should().Contain(ReleaseOf(TheRunner, Better));
            await HasItsOwnFileAsync(part, Runner);
        }

        private string AdminLine() => Admins.Messages.Last(m => m.Content?.Contains("Runner") is true).Content;

        private async Task ImportByHandAsync(int movieId, string path)
        {
            var file = (await RadarrListAsync($"manualimport?folder={Uri.EscapeDataString(path)}&filterExistingFiles=false")).Single();
            await RadarrAsync(HttpMethod.Post, "command", new JObject
            {
                ["name"] = "ManualImport",
                ["importMode"] = "move",
                ["files"] = new JArray(new JObject { ["path"] = file["path"], ["folderName"] = file["folderName"], ["movieId"] = movieId, ["quality"] = file["quality"], ["languages"] = file["languages"] })
            });
            await UntilAsync(() => RadarrLive.GetFilesAsync(RadarrInstance.Config, movieId), f => f.Count > 0, ImportWithin);
        }

        private async Task MoveToAsync(int movieId, string folder)
        {
            var movie = await RadarrAsync(HttpMethod.Get, $"movie/{movieId}");
            movie["path"] = folder;
            await RadarrAsync(HttpMethod.Put, $"movie/{movieId}?moveFiles=true", movie);
            await UntilAsync(() => RadarrLive.GetFilesAsync(RadarrInstance.Config, movieId), f => f.Any(x => x.Path.StartsWith(folder + "/")), ImportWithin);
        }

        private async Task RenameFilesAsync()
        {
            var naming = (JObject)await RadarrAsync(HttpMethod.Get, "config/naming");
            _namingBefore = (JObject)naming.DeepClone();
            naming["renameMovies"] = true;
            naming["standardMovieFormat"] = "{Movie Title} ({Release Year})";
            await RadarrAsync(HttpMethod.Put, "config/naming", naming);
        }

        private async Task PutNamingBackAsync()
        {
            if (_namingBefore != null)
            {
                await RadarrAsync(HttpMethod.Put, "config/naming", _namingBefore);
                _namingBefore = null;
            }
        }

        private async Task RemoveTitlesAsync()
        {
            await PutNamingBackAsync();
            await RemoveAsync(RadarrLive, RadarrInstance, t => Movies.Any(m => m.TmdbId == t.TmdbId));
            await RemoveAsync(Mocker.Resolve<ISonarrApi>(), SonarrInstance, t => t.TvdbId is Kingdom or TheKingdom);
            await RemoveOwnAsync(RadarrInstance);
            await RemoveOwnAsync(SonarrInstance);
        }

        private static async Task RemoveAsync(IBackendApi api, BackendInstance instance, Func<LibraryTitle, bool> ours)
        {
            foreach (var queued in await api.GetDownloadsAsync(instance.Config))
            {
                await api.BlockQueuedAsync(instance.Config, queued.QueueId);
            }

            foreach (var title in (await api.GetLibraryAsync(instance.Config)).Where(ours))
            {
                await api.DeleteItemAsync(instance.Config, title.Id);
            }
        }

        // Requestarr's release profiles and tags for these titles.
        private async Task RemoveOwnAsync(BackendInstance app)
        {
            foreach (var (resource, name, prefix) in new[] { ("releaseprofile", "name", "Requestarr: only "), ("tag", "label", "requestarr-only-") })
            {
                foreach (var ours in (await ListAsync(app, resource)).Where(r => ((string)r[name])?.StartsWith(prefix) is true))
                {
                    await SendAsync(HttpMethod.Delete, $"{app.Config.Url}/api/v3/{resource}/{ours["id"]}", null, app.Config.ApiKey);
                }
            }
        }

        private Task<List<JToken>> RadarrListAsync(string resource) => ListAsync(RadarrInstance, resource);

        private async Task<List<JToken>> ListAsync(BackendInstance app, string resource) =>
            (await SendAsync(HttpMethod.Get, $"{app.Config.Url.TrimEnd('/')}/api/v3/{resource}", null, app.Config.ApiKey)).ToList();

        private Task<JToken> RadarrAsync(HttpMethod method, string resource, JToken body = null) =>
            SendAsync(method, $"{RadarrInstance.Config.Url.TrimEnd('/')}/api/v3/{resource}", body, RadarrInstance.Config.ApiKey);

        private Task<JToken> PlexAsync(HttpMethod method, string path) => SendAsync(method, $"{Apps["plex"]}{path}", null);

        private Task ScanAsync(int library) => PlexAsync(HttpMethod.Get, $"/library/sections/{library}/refresh");

        private async Task<List<JToken>> ShownAsync(int library) => ((await PlexAsync(HttpMethod.Get, $"/library/sections/{library}/all?includeGuids=1"))["MediaContainer"]["Metadata"] ?? new JArray()).ToList();

        private static bool IsShown(IEnumerable<JToken> entries, string id) => entries.Any(e => IdsOf(e).Contains(id));

        private static List<string> IdsOf(JToken entry) => (entry["Guid"] ?? new JArray()).Select(g => (string)g["id"]).ToList();

        private static List<string> PathsOf(JToken entry) => (entry["Media"] ?? new JArray()).SelectMany(m => m["Part"]).Select(p => (string)p["file"]).ToList();

        private static string Describe(JToken entry) => $"{entry["title"]} ({entry["year"]}) {string.Join(" ", IdsOf(entry).Where(i => i.StartsWith("tmdb") || i.StartsWith("tvdb")))} [{string.Join(", ", PathsOf(entry))}]";

        private static async Task<T> UntilAsync<T>(Func<Task<T>> read, Func<T, bool> isThere, TimeSpan within)
        {
            var until = DateTime.UtcNow + within;
            var found = await read();

            while (!isThere(found) && DateTime.UtcNow < until)
            {
                await Task.Delay(LookAgain);
                found = await read();
            }

            return found;
        }

        private async Task<JToken> SendAsync(HttpMethod method, string url, JToken body, string key = null)
        {
            var request = new HttpRequestBuilder(url).Accept(HttpAccept.Json).Build();
            request.Method = method;
            request.RequestTimeout = TimeSpan.FromMinutes(2);

            if (key != null)
            {
                request.Headers.Add("X-Api-Key", key);
            }

            if (body != null)
            {
                request.Headers.ContentType = "application/json";
                request.SetContent(body.ToString());
            }

            var answer = (await Http.ExecuteAsync(request)).Content;

            return string.IsNullOrWhiteSpace(answer) ? null : JToken.Parse(answer);
        }

        private static void Log(string line) => TestContext.Progress.WriteLine(line);

        private sealed record Movie(int TmdbId, string ImdbId, string Title, int Year);
    }
}
