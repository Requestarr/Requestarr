using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.MediaServers
{
    // Live: two shows whose names begin the same, both downloaded by the test Sonarr, on a real Plex that matches files
    // itself (LivePlexScenario). One's episodes are put under the other, as a second copy of its episode and with its whole
    // entry, and repaired from either show; then a file of the one is put in the other's own folder. What each episode plays
    // is read back from Plex, and the files on the disk are the same before and after. Interactions run in process. Removes
    // the titles, their files and what the script made. Never runs in CI (ManualTest).
    //   set -a; . docker/secrets.env; set +a
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveOtherTitlesFilesFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LiveOtherTitlesFilesFixture : LivePlexScenario
    {
        private const int OlderId = 383099;
        private const int NewerId = 433637;
        private const string Older = "Harry Potter at Home (2020)";
        private const string Newer = "Harry Potter (2026)";
        private static readonly TimeSpan ImportWithin = TimeSpan.FromMinutes(3);
        private static readonly TimeSpan ShownWithin = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan AnswerWithin = TimeSpan.FromMinutes(4);

        private readonly List<string> _wrong = new();
        private int _older;
        private int _newer;

        private ISonarrApi SonarrLive => Mocker.Resolve<ISonarrApi>();

        private IMediaServerProblems Problems => Mocker.Resolve<IMediaServerProblems>();

        [SetUp]
        public async Task StartClean()
        {
            Now = DateTime.UtcNow;
            _wrong.Clear();
            await SetAccess(Alice, "tv", "auto");
            ConnectPlex((string)Apps["plex"]);
            await RemoveTitlesAsync();
        }

        [TearDown]
        public Task RemoveTitlesAsync() => RemoveAsync(SonarrLive, SonarrInstance, t => t.TvdbId is OlderId or NewerId);

        [Test]
        public async Task each_show_plays_its_own_files_or_the_answer_says_which_file_is_wrong()
        {
            await DownloadAsync();

            await SecondCopyAsync("a second copy, repaired from the older", _older, Older);
            await SecondCopyAsync("a second copy, repaired from the newer", _newer, Newer);
            await WholeEntryAsync("the whole entry, repaired from the older", _older, Older);
            await WholeEntryAsync("the whole entry, repaired from the newer", _newer, Newer);
            await NothingWrongAsync("nothing wrong with the older", _older, Older);
            await NothingWrongAsync("nothing wrong with the newer", _newer, Newer);
            await WrongFileAsync();
            await BothAtOnceAsync();
            await OneInTheLibraryAsync();

            _wrong.Should().BeEmpty();
        }

        private async Task DownloadAsync()
        {
            await OfferAsync(
                new { name = "Harry.Potter.at.Home.S01E01.1080p.WEB-DL.H264-FAKE", tvdbid = OlderId },
                new { name = "Harry.Potter.at.Home.S01E02.1080p.WEB-DL.H264-FAKE", tvdbid = OlderId },
                new { name = "Harry.Potter.2026.S01E01.1080p.WEB-DL.H264-FAKE", tvdbid = NewerId },
                new { name = "Harry.Potter.2026.S01E02.1080p.WEB-DL.H264-FAKE", tvdbid = NewerId });
            _older = await DownloadedAsync(OlderId);
            _newer = await DownloadedAsync(NewerId);
            await ScanAsync(ShowLibrary);
            var shown = await UntilAsync(ShownFilesAsync, s => s.Count == 2 && s.Values.All(f => f.Count == 2), ShownWithin);
            Log($"[downloaded] {Told(shown)}");
            Differences(shown).Should().BeEmpty();
        }

        private async Task<int> DownloadedAsync(int tvdbId)
        {
            await AskSeasons(Alice, tvdbId, 1);
            var series = RequestStore.All().Single(r => r.TvdbId == tvdbId).ExternalItemId.Value;
            var episodes = (await SonarrLive.GetEpisodesAsync(SonarrInstance.Config, series)).Where(e => e.SeasonNumber == 1 && e.EpisodeNumber <= 2).Select(e => e.Id).ToList();
            await SonarrLive.SearchEpisodesAsync(SonarrInstance.Config, episodes);
            var files = await UntilAsync(() => SonarrLive.GetFilesAsync(SonarrInstance.Config, series), f => f.Count == 2, ImportWithin);
            Log($"[downloaded] {string.Join("; ", files.Select(f => $"{f.Path} from {f.OriginalName}"))}");
            files.Should().HaveCount(2);

            return series;
        }

        // The newer show's first episode is a second copy of the older one's.
        private async Task SecondCopyAsync(string part, int repaired, string name)
        {
            var theirs = (await EpisodesAsync(Older)).Single(e => (int)e["index"] == 1);
            var ours = (await EpisodesAsync(Newer)).Single(e => (int)e["index"] == 1);
            await PlexAsync(HttpMethod.Put, $"/library/metadata/{theirs["ratingKey"]}/merge?ids={ours["ratingKey"]}");
            await UntilAsync(ShownFilesAsync, s => s[Older].Count == 3, ShownWithin);

            await RepairedAsync(part, repaired, name);
        }

        private async Task WholeEntryAsync(string part, int repaired, string name)
        {
            var shows = await ShownAsync(ShowLibrary);
            await PlexAsync(HttpMethod.Put, $"/library/metadata/{KeyOf(shows, Older)}/merge?ids={KeyOf(shows, Newer)}");
            await UntilAsync(ShownFilesAsync, s => s.Count == 1, ShownWithin);

            await RepairedAsync(part, repaired, name);
        }

        private async Task RepairedAsync(string part, int repaired, string name)
        {
            var before = Files();
            Log($"[{part}] Plex before: {Told(await ShownFilesAsync())}");
            var said = await RepairAsync(repaired, null);
            var after = await UntilAsync(ShownFilesAsync, s => Differences(s).Count == 0, TimeSpan.FromSeconds(30));
            Log($"[{part}] said: {said}");
            Log($"[{part}] Plex after: {Told(after)}");
            Files().Should().Equal(before);
            _wrong.AddRange(Differences(after).Select(d => $"[{part}] {d}"));

            if (!said.StartsWith($"Repaired **{name}**"))
            {
                _wrong.Add($"[{part}] {said}");
            }
        }

        private async Task NothingWrongAsync(string part, int repaired, string name)
        {
            var said = await RepairAsync(repaired, null);
            Log($"[{part}] said: {said}");

            if (!said.StartsWith($"Nothing was wrong: Plex has it as **{name}**, with only its own files."))
            {
                _wrong.Add($"[{part}] {said}");
            }
        }

        // The older show's third episode is a file of the newer one: every ID agrees.
        private async Task WrongFileAsync()
        {
            var place = (await SonarrLive.GetPlacesAsync(SonarrInstance.Config)).Single(p => p.Title.Id == _older);
            var file = $"{place.Path}/Season 1/Harry.Potter.2026.S01E03.1080p.WEB-DL.H264-FAKE.mkv";
            LiveStackScript.Run(Script, "make", file);
            await SendAsync(HttpMethod.Post, $"{LiveDev.SonarrUrl}/api/v3/command", new JObject { ["name"] = "RescanSeries", ["seriesId"] = _older }, LiveDev.SonarrKey);
            (await UntilAsync(() => SonarrLive.GetFilesAsync(SonarrInstance.Config, _older), f => f.Count == 3, ImportWithin)).Should().HaveCount(3);
            await ScanAsync(ShowLibrary);
            await UntilAsync(ShownFilesAsync, s => s.Values.Sum(f => f.Count) == 5, ShownWithin);
            var before = Files();
            var coming = (await SonarrLive.GetDownloadsAsync(SonarrInstance.Config)).Select(d => d.DownloadId).ToList();
            Log($"[wrong file] Plex: {Told(await ShownFilesAsync())}");

            var said = await RepairAsync(_older, 3);

            Log($"[wrong file] said: {said}");
            Files().Should().Equal(before);
            (await SonarrLive.GetDownloadsAsync(SonarrInstance.Config)).Select(d => d.DownloadId).Should().BeSubsetOf(coming, "a repair downloads nothing");

            if (!said.Contains($"the file is an episode of **{Newer}**"))
            {
                _wrong.Add($"[wrong file] {said}");
            }

            await Problems.CheckAsync();
            var rows = Problems.All();
            Log($"[wrong file] listed: {string.Join("; ", rows.Select(p => $"{p.Title}: {p.Problem} {p.Why} {p.Plan}"))}");

            if (!rows.Any(p => p.Title == Older && p.Fix == ProblemFix.None && p.Plan.Contains("/replace")))
            {
                _wrong.Add("[wrong file] not listed");
            }
        }

        // The newer show's first episode under the older one, whose third is a file of the newer one: the check does what it can.
        private async Task BothAtOnceAsync()
        {
            var theirs = (await EpisodesAsync(Older)).Single(e => (int)e["index"] == 1);
            var ours = (await EpisodesAsync(Newer)).Single(e => (int)e["index"] == 1);
            await PlexAsync(HttpMethod.Put, $"/library/metadata/{theirs["ratingKey"]}/merge?ids={ours["ratingKey"]}");
            await UntilAsync(ShownFilesAsync, s => s[Older].Count == 4, ShownWithin);
            var before = Files();
            Log($"[both at once] Plex before: {Told(await ShownFilesAsync())}");

            await Problems.CheckAsync();

            var after = await UntilAsync(ShownFilesAsync, s => s[Older].Count == 3 && s[Newer].Count == 2, ShownWithin);
            Log($"[both at once] Plex after: {Told(after)}");
            Log($"[both at once] listed: {string.Join("; ", Problems.All().Select(p => $"{p.Title}: {p.Problem} {p.Why} {p.Plan}"))}");
            Files().Should().Equal(before);

            if (after[Newer].Count != 2 || after[Newer].Exists(f => FolderOf(f) != Newer.Split(" (")[0]) || after[Older].Exists(f => FolderOf(f) != Older.Split(" (")[0]))
            {
                _wrong.Add($"[both at once] {Told(after)}");
            }
        }

        // The app no longer has the newer show, and its episodes are all under the older one.
        private async Task OneInTheLibraryAsync()
        {
            var shows = await ShownAsync(ShowLibrary);
            await PlexAsync(HttpMethod.Put, $"/library/metadata/{KeyOf(shows, Older)}/merge?ids={KeyOf(shows, Newer)}");
            await UntilAsync(ShownFilesAsync, s => s.Count == 1, ShownWithin);
            var folder = (await SonarrLive.GetPlacesAsync(SonarrInstance.Config)).Single(p => p.Title.Id == _newer).Path;
            await SendAsync(HttpMethod.Delete, $"{LiveDev.SonarrUrl}/api/v3/series/{_newer}?deleteFiles=false", null, LiveDev.SonarrKey);
            var before = Files();

            var said = await RepairAsync(_older, 1);

            Log($"[one in the library] said: {said}");
            Log($"[one in the library] Plex after: {Told(await ShownFilesAsync())}");
            Files().Should().Equal(before);
            LiveStackScript.Run(Script, "remove", folder);

            if (said.StartsWith("Nothing was wrong"))
            {
                _wrong.Add($"[one in the library] {said}");
            }
        }

        // What the member hears once it has ended.
        private async Task<string> RepairAsync(int series, int? episode)
        {
            var messages = Discord.Channels[ChannelOf(Alice)].Messages;
            var heard = messages.Count;
            var state = new RepairState(SonarrInstance.Id, series, episode == null ? null : 1, episode, RepairReason.SomethingElse, 0, 0);
            var run = await Harness.SendAsync(FakeInteraction.Button($"{RepairRoutes.Go}:{state.Id}").By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)));
            var answer = run.LastReply.Content ?? run.LastReply.Cards.Single().Text;

            // Nothing is started for a file that's another show's.
            if (!answer.StartsWith("Repairing "))
            {
                return answer;
            }

            await UntilAsync(() => Task.FromResult(messages.Count), count => count > heard, AnswerWithin);

            return messages[^1].Content.Replace($"<@{Alice}> ", string.Empty);
        }

        // Each entry there, by its name, with the files it plays.
        private async Task<Dictionary<string, List<string>>> ShownFilesAsync()
        {
            var shown = new Dictionary<string, List<string>>();

            foreach (var entry in await ShownAsync(ShowLibrary))
            {
                var name = $"{entry["title"]} ({entry["year"]})";
                var files = (await LeavesAsync((string)entry["ratingKey"])).SelectMany(PathsOf).ToList();
                shown[shown.ContainsKey(name) ? $"{name} again {entry["ratingKey"]}" : name] = files;
            }

            return shown;
        }

        // Every file that isn't under its own title, and every title there more or less than once.
        private static List<string> Differences(Dictionary<string, List<string>> shown) =>
            shown.SelectMany(s => s.Value.Where(f => FolderOf(f) != s.Key.Split(" (")[0]).Select(f => $"{s.Key} plays {f}"))
                .Concat(shown.Keys.Except(new[] { Older, Newer }).Select(name => $"{name} is there"))
                .Concat(new[] { Older, Newer }.Where(name => shown.GetValueOrDefault(name)?.Count != 2).Select(name => $"{name} has {shown.GetValueOrDefault(name)?.Count ?? 0} files"))
                .ToList();

        // The test Sonarr names a show's folder without its year.
        private static string FolderOf(string file) => file["/data/tv/".Length..].Split('/')[0];

        private static string Told(Dictionary<string, List<string>> shown) => string.Join("; ", shown.Select(s => $"{s.Key}: {string.Join(", ", s.Value.Select(f => f["/data/tv/".Length..]))}"));

        private static string KeyOf(IEnumerable<JToken> shows, string name) => (string)shows.Single(s => $"{s["title"]} ({s["year"]})" == name)["ratingKey"];

        private async Task<List<JToken>> EpisodesAsync(string name) => await LeavesAsync(KeyOf(await ShownAsync(ShowLibrary), name));

        private async Task<List<JToken>> LeavesAsync(string key) => ((await PlexAsync(HttpMethod.Get, $"/library/metadata/{key}/allLeaves"))["MediaContainer"]["Metadata"] ?? new JArray()).ToList();

        private static List<string> Files() => LiveStackScript.Run(Script, "files").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToList();
    }
}
