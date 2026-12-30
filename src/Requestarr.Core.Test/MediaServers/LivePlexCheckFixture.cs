using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.MediaServers
{
    // Live: a real Plex (LivePlexScenario) whose entries have gone wrong, compared with the test Sonarr and Radarr. An
    // episode under another show's entry, with and without files of that show's own, a show that's there twice and a movie
    // shown as another are put right with nobody pressing anything; a movie whose file is gone waits in the private list for
    // Fix, and stays while its disk is away. Plex may delete files here, and the files on the disk are the same before and
    // after each. Interactions run in process. Removes the titles, their files and what the script made. Never runs in CI
    // (ManualTest).
    //   set -a; . docker/secrets.env; set +a
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LivePlexCheckFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LivePlexCheckFixture : LivePlexScenario
    {
        private const int Show = 433637;
        private const string ShowName = "Harry Potter";
        private const string OtherName = "Harry Potter at Home";
        private const string OtherShow = "/data/tv/Harry Potter at Home (2020)";
        private const string OtherFile = $"{OtherShow}/Season 1/Harry Potter at Home (2020) - S01E01.mkv";
        private const int Runner = 1377237;
        private const int TheRunner = 1386315;
        private const int Heat = 949;
        private const string Movies = "/data/movies";
        private const string LeftOver = $"{Movies}/Heat (1995)";
        private static readonly TimeSpan ImportWithin = TimeSpan.FromMinutes(3);
        private static readonly TimeSpan ShownWithin = TimeSpan.FromMinutes(2);

        private static readonly TimeSpan AnswerWithin = TimeSpan.FromMinutes(4);

        private int _series;

        private ISonarrApi SonarrLive => Mocker.Resolve<ISonarrApi>();

        private IMediaServerProblems Problems => Mocker.Resolve<IMediaServerProblems>();

        private List<string> Told => Admins.Messages.Select(m => m.Content).Where(c => c?.StartsWith("**Library repair:**") == true).ToList();

        [SetUp]
        public async Task StartClean()
        {
            Now = DateTime.UtcNow;
            await SetAccess(Alice, "movie", "auto");
            await SetAccess(Alice, "tv", "auto");
            ConnectPlex((string)Apps["plex"]);
            await RemoveTitlesAsync();
        }

        [TearDown]
        public async Task RemoveTitlesAsync()
        {
            LiveStackScript.Run(Script, "back", Movies);
            LiveStackScript.Run(Script, "remove", OtherShow);
            LiveStackScript.Run(Script, "remove", LeftOver);
            await Task.WhenAll(
                RemoveAsync(RadarrLive, RadarrInstance, t => t.TmdbId == Runner),
                RemoveAsync(SonarrLive, SonarrInstance, t => t.TvdbId == Show));
        }

        [Test]
        public async Task what_is_wrong_in_plex_is_found_and_put_right_and_no_file_is_touched()
        {
            ((bool)(await PlexAsync(HttpMethod.Get, "/:/prefs"))["MediaContainer"]["Setting"].Single(s => (string)s["id"] == "allowMediaDeletion")["value"])
                .Should().BeTrue("a file has to be safe with Plex's deleting turned on");
            await DownloadAsync();

            await EpisodeUnderAnotherShowAsync("stray episode", keepsItsOwn: false);
            await EpisodeUnderAnotherShowAsync("own files", keepsItsOwn: true);
            await TwiceAsync();
            await ShownAsAnotherAsync();
            await LeftOverAsync();
        }

        private async Task DownloadAsync()
        {
            await OfferAsync(
                new { name = "Harry.Potter.2026.S01E01.1080p.WEB-DL.H264-FAKE", tvdbid = Show },
                new { name = "Harry.Potter.2026.S01E02.1080p.WEB-DL.H264-FAKE", tvdbid = Show },
                new { name = "Runner.2026.1080p.WEB-DL.H264-FAKE", tmdbid = Runner, imdbid = "tt31349844" });
            await PendingMovie(Alice, Runner);
            await AskSeasons(Alice, Show, 1);
            _series = RequestStore.All().Single(r => r.TvdbId == Show).ExternalItemId.Value;
            var movie = RequestStore.All().Single(r => r.TmdbId == Runner).ExternalItemId.Value;
            var episodes = (await SonarrLive.GetEpisodesAsync(SonarrInstance.Config, _series)).Where(e => e.SeasonNumber == 1 && e.EpisodeNumber <= 2).Select(e => e.Id).ToList();
            await SonarrLive.SearchEpisodesAsync(SonarrInstance.Config, episodes);

            (await UntilAsync(() => SonarrLive.GetFilesAsync(SonarrInstance.Config, _series), f => f.Count == 2, ImportWithin)).Should().HaveCount(2);
            (await UntilAsync(() => RadarrLive.GetFilesAsync(RadarrInstance.Config, movie), f => f.Count > 0, ImportWithin)).Should().ContainSingle();
            await ScanAsync(ShowLibrary);
            await ScanAsync(MovieLibrary);
            (await UntilAsync(() => ShownAsync(ShowLibrary), all => IsShown(all, $"tvdb://{Show}"), ShownWithin)).Should().NotBeEmpty();
            (await UntilAsync(() => ShownAsync(MovieLibrary), all => all.Count > 0, ShownWithin)).Should().NotBeEmpty();
        }

        // Episode 1 goes under the other show's episode 1, and that show's own file stays or goes.
        private async Task EpisodeUnderAnotherShowAsync(string part, bool keepsItsOwn)
        {
            LiveStackScript.Run(Script, "make", OtherFile);
            await ScanAsync(ShowLibrary);
            await UntilAsync(ShowsAsync, all => all.Exists(s => s.StartsWith(OtherName)), ShownWithin);
            var theirs = (await EpisodesAsync(OtherName)).Single();
            var ours = (await EpisodesAsync(ShowName)).Single(e => (int)e["index"] == 1);
            await PlexAsync(HttpMethod.Put, $"/library/metadata/{theirs["ratingKey"]}/merge?ids={ours["ratingKey"]}");
            await UntilAsync(() => EpisodesAsync(ShowName), e => e.Count == 1, ShownWithin);

            if (!keepsItsOwn)
            {
                LiveStackScript.Run(Script, "remove", OtherShow);
                await ScanAsync(ShowLibrary);
                await UntilAsync(() => EpisodesAsync(OtherName), e => PathsOf(e[0]).Count == 1, ShownWithin);
            }

            var shown = await CheckAsync(part, ShowsAsync);

            shown.Single(s => s.StartsWith($"{ShowName}:")).Should().Contain("S01E01").And.Contain("S01E02");
            shown.Should().HaveCount(keepsItsOwn ? 2 : 1);
            Told.Last().Should().Be("**Library repair:** fixed 1 title.");

            if (keepsItsOwn)
            {
                shown.Single(s => s.StartsWith(OtherName)).Should().Be($"{OtherName}: {OtherFile}");
                LiveStackScript.Run(Script, "remove", OtherShow);
                await ScanAsync(ShowLibrary);
                await UntilAsync(ShowsAsync, all => all.Count == 1, ShownWithin);
            }
        }

        // An episode in a second folder of the show, split off by hand.
        private async Task TwiceAsync()
        {
            const string second = "/data/tv/Harry Potter (2026) more";
            LiveStackScript.Run(Script, "make", $"{second}/Season 1/Harry Potter (2026) - S01E03.mkv");

            try
            {
                await ScanAsync(ShowLibrary);
                await UntilAsync(() => EpisodesAsync(ShowName), e => e.Count == 3, ShownWithin);
                var show = (await ShownAsync(ShowLibrary)).Single();
                await PlexAsync(HttpMethod.Put, $"/library/metadata/{show["ratingKey"]}/split");
                (await UntilAsync(ShowsAsync, all => all.Count == 2, ShownWithin)).Should().HaveCount(2, "that's the fault");

                (await CheckAsync("twice", ShowsAsync)).Should().ContainSingle();
            }
            finally
            {
                LiveStackScript.Run(Script, "remove", second);
            }

            await ScanAsync(ShowLibrary);
            await UntilAsync(() => EpisodesAsync(ShowName), e => e.Count == 2, ShownWithin);
        }

        private async Task ShownAsAnotherAsync()
        {
            var key = (string)(await ShownAsync(MovieLibrary)).Single()["ratingKey"];
            var other = (await PlexAsync(HttpMethod.Get, $"/library/metadata/{key}/matches?manual=1&title=tmdb-{TheRunner}"))["MediaContainer"]["SearchResult"][0];
            await PlexAsync(HttpMethod.Put, $"/library/metadata/{key}/match?guid={Uri.EscapeDataString((string)other["guid"])}&name={Uri.EscapeDataString((string)other["name"])}");
            await UntilAsync(() => ShownAsync(MovieLibrary), all => IsShown(all, $"tmdb://{TheRunner}"), ShownWithin);

            await CheckAsync("shown as another", MoviesAsync);

            var right = await ShownAsync(MovieLibrary);
            right.Should().ContainSingle();
            IsShown(right, $"tmdb://{Runner}").Should().BeTrue();
        }

        // Nobody requested it, so it waits for Fix; and while the disk is away it stays.
        private async Task LeftOverAsync()
        {
            LiveStackScript.Run(Script, "make", $"{LeftOver}/Heat (1995).mkv");
            await ScanAsync(MovieLibrary);
            await UntilAsync(() => ShownAsync(MovieLibrary), all => IsShown(all, $"tmdb://{Heat}"), ShownWithin);
            LiveStackScript.Run(Script, "remove", LeftOver);

            (await CheckAsync("left over", MoviesAsync)).Should().HaveCount(2, "nobody requested it, so it's an admin's to press");
            Told.Last().Should().Be("**Library repair:** 1 title needs a look.");
            var list = await PressAsync(Admins.Messages.Last(m => m.Content == Told.Last()).Buttons.Single().CustomId);
            Log($"[left over] the private list: {list.Cards.Single().Text.Replace("\n", " | ")}");
            list.Cards.Single().Text.Should().Be("**Heat (1995)** \u00b7 Movie\nPlex still lists it, but the file is gone.\nNo app has it.\nRemove the empty entry from Plex.");
            var fix = list.Cards[0].Buttons.Single().CustomId;

            await IgnoredAsync();

            LiveStackScript.Run(Script, "away", Movies);
            var refused = (await PressAsync(fix)).Cards[0].Text;
            Log($"[disk away] Fix: {refused.Replace("\n", " | ")}");
            refused.Should().Contain("may only be on a disk that's away");
            await ComparedAsync();
            Log($"[disk away] listed: {string.Join("; ", Problems.All().Select(p => $"{p.Title}: {p.Problem}"))}");
            Problems.All().Should().NotContain(p => p.Title.StartsWith("Runner"));
            Log($"[disk away] Plex: {string.Join("; ", await MoviesAsync())}");
            (await MoviesAsync()).Should().HaveCount(2, "a disk that's away takes nothing out of Plex");
            LiveStackScript.Run(Script, "back", Movies);

            await ComparedAsync();
            var before = Files();
            fix = (await PressAsync(MediaServerProblemRoutes.Show)).Cards[0].Buttons.Single().CustomId;
            var after = await PressAsync(fix);
            Log($"[left over] after Fix: {after.Cards.Single().Text}; Plex: {string.Join("; ", await MoviesAsync())}");
            after.Cards.Single().Text.Should().Be(MediaServerProblemText.NothingToRepair);
            (await MoviesAsync()).Should().ContainSingle(m => m.StartsWith("Runner"));
            Files().Should().Equal(before);
        }

        // Ignored, it's listed nowhere but under Ignored, whatever the next check finds; then it's back.
        private async Task IgnoredAsync()
        {
            var row = Problems.All().Single();
            Problems.Ignore(row.Id, Actor.System).Success.Should().BeTrue();
            await ComparedAsync();
            Problems.All().Should().BeEmpty();
            Log($"[ignored] after a check: listed {Problems.All().Count}, ignored {string.Join("; ", Problems.Ignored().Select(p => p.Title))}");
            Problems.StopIgnoring(Problems.Ignored().Single().Id, Actor.System).Success.Should().BeTrue();
            Problems.All().Single().Id.Should().Be(row.Id);
        }

        // One check, as the daily one runs it: Plex and the disk before and after.
        private async Task<List<string>> CheckAsync(string part, Func<Task<List<string>>> shown)
        {
            var before = Files();
            Log($"[{part}] Plex before: {string.Join("; ", await shown())}");
            var clock = System.Diagnostics.Stopwatch.StartNew();

            await ComparedAsync();

            var after = await shown();
            Log($"[{part}] Plex after {clock.Elapsed.TotalSeconds:0} s: {string.Join("; ", after)}");
            Log($"[{part}] said: {Told.LastOrDefault()}; listed: {string.Join("; ", Problems.All().Select(p => $"{p.Title}: {p.Problem} {p.Reason}"))}");
            Log($"[{part}] disk before: {string.Join("; ", before)}");
            Log($"[{part}] disk after: {string.Join("; ", Files())}");
            Files().Should().Equal(before);

            return after;
        }

        // The repairs go on behind the check.
        private async Task ComparedAsync()
        {
            await Problems.CheckAsync();
            await UntilAsync(() => Task.FromResult(Problems.All()), all => all.All(p => !p.IsWaiting), AnswerWithin);
        }

        private static List<string> Files() => LiveStackScript.Run(Script, "files").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToList();

        private async Task<InteractionReply> PressAsync(string customId) =>
            (await Harness.SendAsync(FakeInteraction.Button(customId).By(FakeDiscordGuild.Owner, "owner").InGuild(FakeDiscordGuild.Guild).InChannel(AdminChannel))).LastReply;

        private async Task<List<string>> MoviesAsync() => (await ShownAsync(MovieLibrary)).Select(Describe).ToList();

        // Each show, and the files under it.
        private async Task<List<string>> ShowsAsync()
        {
            var shows = new List<string>();

            foreach (var show in await ShownAsync(ShowLibrary))
            {
                shows.Add($"{show["title"]}: {string.Join(", ", (await LeavesAsync(show)).SelectMany(PathsOf))}");
            }

            return shows;
        }

        private async Task<List<JToken>> EpisodesAsync(string show) =>
            (await ShownAsync(ShowLibrary)).Find(s => (string)s["title"] == show) is { } entry ? await LeavesAsync(entry) : new List<JToken>();

        private async Task<List<JToken>> LeavesAsync(JToken show)
        {
            try
            {
                return ((await PlexAsync(HttpMethod.Get, $"/library/metadata/{show["ratingKey"]}/allLeaves"))["MediaContainer"]["Metadata"] ?? new JArray()).ToList();
            }
            catch (HttpException ex) when (ex.Response.StatusCode == HttpStatusCode.NotFound)
            {
                // Plex let go of it since it was listed.
                return new List<JToken>();
            }
        }
    }
}
