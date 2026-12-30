using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Library;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Remakes;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.MediaServers
{
    // Two shows whose names begin the same, both downloaded: the media server plays one's episode under the other, or the
    // file itself is the other's.
    [TestFixture]
    public class OtherTitlesFilesFixture : PlexProblemScenario
    {
        private const int AtHomeId = 383099;
        private const int NewId = 433637;
        private const string AtHome = "Harry Potter at Home (2020)";
        private const string New = "Harry Potter (2026)";
        private const string AtHomeRelease = "Harry.Potter.at.Home.S01E0{0}.1080p.WEB-DL-GRP";
        private const string NewRelease = "Harry.Potter.2026.S01E0{0}.1080p.WEB-DL-GRP";

        private int _atHome;
        private int _new;

        [SetUp]
        public void BothShowsAreDownloaded()
        {
            _atHome = Add(AtHomeId, "Harry Potter at Home", 2020);
            _new = Add(NewId, "Harry Potter", 2026);
            Files(_atHome, AtHome, AtHomeRelease, AtHomeRelease);
            Files(_new, New, NewRelease, NewRelease);
            Plex.Items.Add(EntryOf("5", AtHomeId, "Harry Potter at Home", 2020));
            Plex.Items.Add(EntryOf("6", NewId, "Harry Potter", 2026));
            Plex.Known[$"tvdb-{AtHomeId}"] = Plex.Items[0];
            Plex.Known[$"tvdb-{NewId}"] = Plex.Items[1];
            EachUnderItsOwn();
        }

        private static PlexItem EntryOf(string key, int tvdbId, string title, int year) => new(key, title, year, new[] { $"tvdb://{tvdbId}" }) { Guid = $"plex://show/{tvdbId}" };

        private int Add(int tvdbId, string title, int year)
        {
            Sonarr.Catalog.Add(new MediaLookupResult { Title = title, Year = year, TvdbId = tvdbId, Seasons = new() { 1 }, Path = $"/data/tv/{title} ({year})" });
            KnownTitles.Known.Add(new TitleFacts(title, year) { Ids = new[] { $"tvdb://{tvdbId}" } });
            var series = Sonarr.AddToLibrary(tvdbId);
            Sonarr.Season(series, 1, 2, 2);

            return series;
        }

        // Each episode's file, by the release it came as.
        private void Files(int series, string folder, params string[] releases) => Sonarr.FilesOf[series] = releases.Select((release, i) =>
        {
            Plex.Disk[OnPlex(folder, i + 1)] = true;
            Plex.Sizes[OnPlex(folder, i + 1)] = 10;

            return new LibraryFile(Sonarr.Episodes[series].Single(e => e.EpisodeNumber == i + 1).EpisodeFileId.Value, new JObject())
            {
                Path = $"/data/tv/{folder}/Season 1/e{i + 1}.mkv", Size = 10, SeasonNumber = 1, OriginalName = string.Format(release, i + 1)
            };
        }).ToList();

        private static string OnPlex(string folder, int episode) => $"{FakePlexServer.Tv}/{folder}/Season 1/e{episode}.mkv";

        private void EachUnderItsOwn()
        {
            foreach (var episode in new[] { 1, 2 })
            {
                Plex.Under[OnPlex(AtHome, episode)] = "5";
                Plex.Under[OnPlex(New, episode)] = "6";
            }
        }

        private async Task<string> Repair(int series, RepairReason reason = RepairReason.SomethingElse, int? season = null, int? episode = null)
        {
            var state = new RepairState(Instance("Sonarr").Id, series, season, episode, reason, 0, 0);
            var run = await Harness.SendAsync(FakeInteraction.Button($"{RepairRoutes.Go}:{state.Id}").By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)));
            var answer = run.LastReply.Content ?? run.LastReply.Cards.Single().Text;

            return answer.StartsWith("Repairing ") ? Discord.Channels[ChannelOf(Alice)].Messages[^1].Content.Replace($"<@{Alice}> ", string.Empty) : answer;
        }

        // Each entry of Plex, by its name, with the files it plays.
        private void EachPlaysOnlyItsOwn()
        {
            foreach (var (name, id) in new[] { (AtHome, AtHomeId), (New, NewId) })
            {
                var entry = Plex.Items.Where(i => i.Ids.Contains($"tvdb://{id}")).Should().ContainSingle().Subject;
                entry.Name.Should().Be(name);
                Plex.Under.Where(u => u.Value == entry.Key).Select(u => u.Key).Should().BeEquivalentTo(OnPlex(name, 1), OnPlex(name, 2));
            }

            Sonarr.DeletedFiles.Should().BeEmpty();
        }

        [Test]
        public async Task the_older_show_playing_the_newer_ones_episode_is_repaired_from_the_older([Values] bool hasEntryOfItsOwn)
        {
            Plex.Under[OnPlex(New, 1)] = "5";

            if (!hasEntryOfItsOwn)
            {
                Plex.Under[OnPlex(New, 2)] = "5";
                Plex.Items.RemoveAt(1);
            }

            (await Repair(_atHome)).Should().StartWith($"Repaired **{AtHome}**: ").And.Contain($"of {New}");

            EachPlaysOnlyItsOwn();
        }

        [Test]
        public async Task the_older_show_playing_the_newer_ones_episode_is_repaired_from_the_newer()
        {
            Plex.Under[OnPlex(New, 1)] = "5";

            (await Repair(_new)).Should().Be($"Repaired **{New}**: episode 1 was under {AtHome}. It's back.");

            EachPlaysOnlyItsOwn();
        }

        [Test]
        public async Task a_file_that_is_the_other_shows_ends_the_repair_with_what_to_do([Values(RepairReason.SomethingElse, RepairReason.Missing)] RepairReason reason)
        {
            Files(_atHome, AtHome, NewRelease, AtHomeRelease);

            (await Repair(_atHome, reason, season: 1, episode: 1)).Should().Be($"Plex has the right show, but the file is an episode of **{New}**. Use `/replace` to get the right one.");

            NothingWasTouched();
            var row = Problems.All().Should().ContainSingle().Subject;
            row.Should().BeEquivalentTo(new { Title = AtHome, Problem = "1 episode is another show's.", Why = $"S1E1 is from {New}.", Plan = "Use /replace to get the right one.", Fix = ProblemFix.None });
            row.Files.Should().Equal($"{AtHome}/Season 1/e1.mkv");
            AuditTrail.Should().Contain(a => a.Action == MediaServerFixes.ResultAction && a.Detail.EndsWith($"nothing changed: 1 file is from {New}"));

            // It stays until the file is its own.
            await Problems.CheckAsync();
            Problems.All().Should().ContainSingle();
            Files(_atHome, AtHome, AtHomeRelease, AtHomeRelease);
            await Problems.CheckAsync();
            Problems.All().Should().BeEmpty();
        }

        [Test]
        public async Task both_at_once_are_repaired_as_far_as_plex_goes()
        {
            Files(_atHome, AtHome, AtHomeRelease, NewRelease);
            Plex.Under[OnPlex(New, 1)] = "5";

            (await Repair(_atHome)).Should().Be($"Repaired **{AtHome}**: 1 episode of {New} was under it. It's back under its own title. But 1 of its files is an episode of **{New}**. Use `/replace` to get the right one.");

            EachPlaysOnlyItsOwn();
            Problems.All().Should().ContainSingle().Which.Why.Should().Be($"S1E2 is from {New}.");
        }

        // The other's files are in Plex, and no app has the show any more.
        [Test]
        public async Task files_of_a_show_no_app_has_go_to_the_admins()
        {
            Plex.Under[OnPlex(New, 1)] = "5";
            Sonarr.Catalog.Single(c => c.TvdbId == NewId).LibraryId = null;

            (await Repair(_atHome)).Should().Be($"Couldn't repair **{AtHome}** by itself. The admins have been told.");

            NothingWasTouched();
            Problems.All().Should().ContainSingle().Which.Problem.Should().Be($"Plex has files of {New} under it too, and Requestarr can't tell for sure that they belong there.");
        }

        // Its folder has no year, so only the files' own names tell. The check lists it without anyone asking.
        [Test]
        public async Task files_named_as_a_show_no_app_has_are_never_called_right([Values] bool isAsked)
        {
            const string file = $"{FakePlexServer.Tv}/Harry Potter/Season 1/Harry.Potter.2026.S01E01.1080p.WEB-DL-GRP.mkv";
            Sonarr.Catalog.Single(c => c.TvdbId == NewId).LibraryId = null;
            Plex.Items.RemoveAll(i => i.Key == "6");
            Plex.Under.Where(u => u.Value == "6").Select(u => u.Key).ToList().ForEach(f => Plex.Under.Remove(f));
            Plex.Disk[file] = true;
            Plex.Under[file] = "5";

            if (isAsked)
            {
                (await Repair(_atHome)).Should().Be($"Couldn't repair **{AtHome}** by itself. The admins have been told.");
            }

            await Problems.CheckAsync();

            NothingWasTouched();
            Problems.All().Should().ContainSingle().Which.Should().BeEquivalentTo(new { Title = AtHome, Problem = $"Plex has files of {New} under it too, and Requestarr can't tell for sure that they belong there.", Fix = ProblemFix.None });
        }

        // A folder the app doesn't have, with the show's own files by a name the app knows it by.
        [TestCase("Season 1 (2008)")]
        [TestCase("Season 1")]
        public async Task files_by_a_name_the_show_goes_by_are_its_own(string season)
        {
            var file = $"{FakePlexServer.Tv}/HP/{season}/Harry.Potter.S01E01.1080p.WEB-DL-GRP.mkv";
            Sonarr.Catalog.Single(c => c.TvdbId == AtHomeId).OtherTitles.Add("Harry Potter");
            Plex.Disk[file] = true;
            Plex.Under[file] = "5";

            (await Repair(_atHome)).Should().StartWith("Nothing was wrong");
            await Problems.CheckAsync();

            NothingWasTouched();
            Problems.All().Should().BeEmpty();
        }

        // The app took it in by a name it knows both shows by.
        [Test]
        public async Task the_check_asks_about_a_file_named_as_the_other_show_too()
        {
            Sonarr.Catalog.Single(c => c.TvdbId == AtHomeId).OtherTitles.Add("Harry Potter");
            Files(_atHome, AtHome, AtHomeRelease, "Harry.Potter.S01E0{0}.The.Vanishing.Glass.1080p.WEB-DL-GRP");
            KnownTitles.Known.RemoveAll(k => k.Ids.Contains($"tvdb://{NewId}"));
            KnownTitles.Known.Add(new TitleFacts("Harry Potter", 2026) { Ids = new[] { $"tvdb://{NewId}" }, Episodes = new[] { new ListedEpisode(1, 2, "The Vanishing Glass") } });

            await Problems.CheckAsync();

            Problems.All().Should().ContainSingle().Which.Why.Should().Be($"S1E2 is from {New}.");
            NothingWasTouched();
        }

        [Test]
        public void files_go_nowhere_while_the_app_is_away()
        {
            var checks = new Mock<IRemakeCheck>();
            checks.Setup(c => c.CheckAsync(It.IsAny<BackendInstance>(), It.IsAny<ContentType>(), It.IsAny<int>(), It.IsAny<MediaServerTitle>(), It.IsAny<IReadOnlyCollection<string>>())).ThrowsAsync(new BackendException("away"));
            var owners = new FileOwners(Mocker.Resolve<IBackendService>(), checks.Object, NLog.LogManager.GetCurrentClassLogger());
            var order = owners.Knowing(new MediaServerFixOrder(new MediaServerTitle(ContentType.Tv, "Harry Potter at Home", 2020, new[] { $"tvdb://{AtHomeId}" }), $"/data/tv/{AtHome}", Array.Empty<string>(), default));

            order.MayGiveBack(order.OwnerOf(OnPlex(New, 1)), new[] { OnPlex(New, 1) }).Should().BeFalse();
        }

        [Test]
        public async Task two_shows_with_nothing_wrong_say_what_was_checked()
        {
            (await Repair(_atHome)).Should().Be($"Nothing was wrong: Plex has it as **{AtHome}**, with only its own files. If the copy itself is bad, use `/replace`.");
            (await Repair(_new)).Should().Be($"Nothing was wrong: Plex has it as **{New}**, with only its own files. If the copy itself is bad, use `/replace`.");
            (await Repair(_new, RepairReason.Missing)).Should().Be($"Nothing was wrong with **{New}** in Plex. If the copy itself is bad, use `/replace`.");

            EachPlaysOnlyItsOwn();
            Problems.All().Should().BeEmpty();
        }

        // Whatever was said to be wrong with it.
        [Test]
        public async Task a_file_nothing_tells_of_goes_to_the_admins_and_is_never_called_right([Values(RepairReason.SomethingElse, RepairReason.Missing, RepairReason.Twice)] RepairReason reason)
        {
            Files(_atHome, AtHome, "e1", AtHomeRelease);

            (await Repair(_atHome, reason, season: 1, episode: 1)).Should().Be($"Plex has it as **{AtHome}**, but Requestarr can't tell if the file is the right one. The admins have been told.");

            Problems.All().Should().ContainSingle().Which.Should().BeEquivalentTo(new { Title = AtHome, Problem = RepairText.UnsureFiles, Plan = RepairText.UnsurePlan, Fix = ProblemFix.None });
            await Problems.CheckAsync();
            Problems.All().Should().ContainSingle("Plex being right doesn't answer it");
            NothingWasTouched();

            Files(_atHome, AtHome, AtHomeRelease, AtHomeRelease);
            await Problems.CheckAsync();
            Problems.All().Should().BeEmpty();
            Discord.Channels[ChannelOf(Alice)].Messages[^1].Content.Should().Contain($"**{AtHome}** is right in Plex now.");
        }

        [Test]
        public async Task the_check_finds_both_by_itself_and_only_changes_what_the_files_agree_with()
        {
            Files(_atHome, AtHome, AtHomeRelease, NewRelease);
            Plex.Under[OnPlex(New, 1)] = "5";
            Request(_new, NewId, "Harry Potter", 2026);
            Request(_atHome, AtHomeId, "Harry Potter at Home", 2020);

            await Problems.CheckAsync();

            EachPlaysOnlyItsOwn();
            Problems.All().Should().ContainSingle().Which.Should().BeEquivalentTo(new { Title = AtHome, Why = $"S1E2 is from {New}.", Fix = ProblemFix.None, State = MediaServerProblemState.Open });
            Sonarr.EpisodeSearches.Should().BeEmpty();
        }

        [Test]
        public async Task an_admins_repair_on_the_web_names_the_wrong_file_too()
        {
            Files(_atHome, AtHome, NewRelease, AtHomeRelease);

            await Mocker.Resolve<ILibraryTitles>().KnownAsync(Mocker.Resolve<IBackendService>().All());
            await Mocker.Resolve<IMediaServerFixes>().AskAsync(Actor.Web("owner"), ContentType.Tv, Instance("Sonarr").Id, _atHome);

            Mocker.Resolve<IMediaServerFixes>().LatestFor(Instance("Sonarr").Id, _atHome).Message
                .Should().Be($"**{AtHome}** is showing correctly in Plex now. But 1 of its files is an episode of **{New}**. Use `/replace` to get the right one.");
        }

        [Test]
        public async Task an_admins_repair_on_the_web_says_when_the_files_cannot_be_told()
        {
            Files(_atHome, AtHome, "e1", "e2");

            await Mocker.Resolve<ILibraryTitles>().KnownAsync(Mocker.Resolve<IBackendService>().All());
            await Mocker.Resolve<IMediaServerFixes>().AskAsync(Actor.Web("owner"), ContentType.Tv, Instance("Sonarr").Id, _atHome);

            Mocker.Resolve<IMediaServerFixes>().LatestFor(Instance("Sonarr").Id, _atHome).Message
                .Should().Be($"**{AtHome}** is showing correctly in Plex now. But Requestarr can't tell if the files are the right ones.");
        }

        [Test]
        public async Task a_movie_file_that_is_another_movie_is_named()
        {
            OlderDuneIsDownloaded("Dune.2021.1080p.BluRay-GRP");

            await Problems.CheckAsync();

            Problems.All().Should().ContainSingle(p => p.BackendId == Instance("Radarr").Id).Which.Should().BeEquivalentTo(new { Title = "Dune (1984)", Problem = "The file is another movie's.", Plan = "Use /replace to get the right one.", Fix = ProblemFix.None });
            NothingWasTouched();
        }

        [Test]
        public async Task a_movie_file_nothing_tells_of_goes_to_the_admins()
        {
            OlderDuneIsDownloaded("d");

            var asked = await Mocker.Resolve<IRepairs>().AskAsync(Users.FindByDiscordId(Alice), Actor.Discord(Alice, "alice"), new RepairPick(new LibraryKey(ContentType.Movie, Instance("Radarr").Id, 41), RepairReason.SomethingElse));

            asked.Should().NotBeNull();
            Discord.Channels[ChannelOf(Alice)].Messages[^1].Content.Should().Contain("Plex has it as **Dune (1984)**, but Requestarr can't tell if the file is the right one. The admins have been told.");
            NothingWasTouched();
        }

        // What's said has the kind of server that's connected, never what the admin named it or another one.
        [TestCase("Plex")]
        [TestCase("Jellyfin")]
        public async Task every_answer_names_the_server_that_is_connected(string kind)
        {
            Server.Implementation = kind;
            Server.Name = "Attic";
            var answers = new List<string> { await Repair(_new), await Repair(_new, RepairReason.Missing), await Repair(_new, RepairReason.Picture) };

            Files(_atHome, AtHome, NewRelease, AtHomeRelease);
            answers.Add(await Repair(_atHome, season: 1, episode: 1));
            Files(_atHome, AtHome, "e1", AtHomeRelease);
            answers.Add(await Repair(_atHome, season: 1, episode: 1));
            Files(_atHome, AtHome, AtHomeRelease, AtHomeRelease);
            Plex.Under.Remove(OnPlex(AtHome, 1));
            answers.Add(await Repair(_atHome, RepairReason.Missing));
            Plex.Disk.Remove(OnPlex(AtHome, 1));
            answers.Add(await Repair(_atHome, RepairReason.Missing));

            answers.Should().Equal(
                $"Nothing was wrong: {kind} has it as **{New}**, with only its own files. If the copy itself is bad, use `/replace`.",
                $"Nothing was wrong with **{New}** in {kind}. If the copy itself is bad, use `/replace`.",
                $"Repaired **{New}**: its picture and description are refreshed.",
                $"{kind} has the right show, but the file is an episode of **{New}**. Use `/replace` to get the right one.",
                $"{kind} has it as **{AtHome}**, but Requestarr can't tell if the file is the right one. The admins have been told.",
                $"Repaired **{AtHome}**: episode 1 was missing. It's in {kind} now.",
                $"{kind} shows **{AtHome}** now, except for files that look bad. Use /replace to get new copies.");
        }

        [Test]
        public async Task without_a_server_there_is_nothing_to_repair_and_none_is_named()
        {
            Server.Enable = false;

            (await Repair(_atHome)).Should().Be(MediaServerFixText.NotConnected);
        }

        // By the release its file came as.
        private void OlderDuneIsDownloaded(string release)
        {
            Radarr.Catalog.Add(new MediaLookupResult { Title = "Dune", Year = 1984, TmdbId = 841, Path = "/data/movies/Dune (1984)", LibraryId = 41, HasFile = true });
            Radarr.Catalog.Add(new MediaLookupResult { Title = "Dune", Year = 2021, TmdbId = 438631 });
            Radarr.FilesOf[41] = new() { new LibraryFile(9, new JObject()) { Path = "/data/movies/Dune (1984)/d.mkv", Size = 10, OriginalName = release } };
            Plex.Disk[$"{FakePlexServer.Movies}/Dune (1984)/d.mkv"] = true;
            Plex.Items.Add(new PlexItem("7", "Dune", 1984, new[] { "tmdb://841" }) { Guid = "plex://movie/841" });
            Plex.Under[$"{FakePlexServer.Movies}/Dune (1984)/d.mkv"] = "7";
        }

        private void Request(int series, int tvdbId, string title, int year) => Mocker.Resolve<IRequestRepository>().Insert(new Request
        {
            ContentType = ContentType.Tv, Title = title, Year = year, TvdbId = tvdbId, BackendId = Instance("Sonarr").Id, ExternalItemId = series, Status = RequestStatus.Available, OwnerUserId = UserFor(Alice).Id
        });

        private void NothingWasTouched()
        {
            Plex.Did.Should().NotContain(d => !d.StartsWith("scan") && !d.StartsWith("refresh"));
            Sonarr.DeletedFiles.Should().BeEmpty();
            Sonarr.EpisodeSearches.Should().BeEmpty();
        }
    }
}
