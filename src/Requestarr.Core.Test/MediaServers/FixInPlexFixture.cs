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
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Library;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Portal;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.MediaServers
{
    // /repair and Fix in Plex: the file is there, and Plex is made to show it, with the title's own information.
    [TestFixture]
    public class FixInPlexFixture : RequestMessageScenario
    {
        private const string First = $"{FakePlexServer.Tv}/Severance (2022)/Season 1/e1.mkv";
        private const string Second = $"{FakePlexServer.Tv}/Severance (2022)/Season 1/e2.mkv";
        private const string OurId = "tvdb://371980";
        private const string ArtistId = "a74b1b7f-71a5-4011-9441-d0b5e4122711";

        private int _series;
        private DateTime _now;
        private FakePlexServer _plex;

        private MediaServerFixes Fixes => (MediaServerFixes)Mocker.Resolve<IMediaServerFixes>();

        private string Told => Discord.Channels[ChannelOf(Alice)].Messages[^1].Content;

        private string Result => AdminFeed.Messages[^1].Content.Split("\nResult: ")[1];

        // What waits for an admin because somebody asked.
        private List<MediaServerProblem> Asked => Mocker.Resolve<IMediaServerProblems>().All().Where(p => p.Askers.Count > 0).ToList();

        private List<string> AdminNotices => Discord.Channels[AdminChannel].Messages.Select(m => m.Content).Where(c => c?.StartsWith("⚠️ **Plex:**") == true).ToList();

        [SetUp]
        public void SeveranceInTheLibraryAndPlexConnected()
        {
            _now = DateTime.UtcNow;
            _series = Sonarr.AddToLibrary(Severance);
            Sonarr.Catalog.Single(c => c.TvdbId == Severance).Path = "/data/tv/Severance (2022)";
            Sonarr.Season(_series, 1, aired: 2, withFiles: 2);
            Sonarr.FilesOf[_series] = Sonarr.Episodes[_series].Where(e => e.SeasonNumber == 1)
                .Select(e => new LibraryFile(e.EpisodeFileId.Value, new JObject()) { Path = $"/data/tv/Severance (2022)/Season 1/e{e.EpisodeNumber}.mkv" }).ToList();

            _plex = new FakePlexServer();
            _plex.Disk[First] = true;
            _plex.Disk[Second] = true;
            _plex.Items.Add(new PlexItem("5", "Severance", 2022, new[] { OurId }));
            _plex.Under[First] = "5";
            _plex.Under[Second] = "5";
            _plex.Known["tvdb-371980"] = _plex.Items[0];
            Connect(new MediaServerDefinition { Id = 3, Name = "Plex", Implementation = "Plex", Enable = true, Settings = new PlexSettings { AuthToken = "token", Url = "http://plex" } });

            Fixes.Clock = () => _now;
            Fixes.Pause = time =>
            {
                _now += time;
                return Task.CompletedTask;
            };
        }

        private void Connect(params MediaServerDefinition[] servers)
        {
            var factory = Mocker.GetMock<IMediaServerFactory>();
            factory.Setup(f => f.All()).Returns(servers.ToList());
            factory.Setup(f => f.GetInstance(It.IsAny<MediaServerDefinition>()))
                .Returns((MediaServerDefinition d) => new Plex(Mocker.GetMock<IPlexTv>().Object, _plex, TestLogger) { Definition = d });
        }

        private async Task<InteractionReply> Send(FakeInteraction interaction) =>
            (await Harness.SendAsync(interaction.By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)))).LastReply;

        // /repair on episode 1, picked as missing.
        private Task<InteractionReply> Fix() => Repair(RepairReason.Missing, 1, 1);

        private Task<InteractionReply> Repair(RepairReason reason, int? season = null, int? episode = null) =>
            Send(FakeInteraction.Button($"{RepairRoutes.Go}:{new RepairState(Instance("Sonarr").Id, _series, season, episode, reason, 0, 0).Id}"));

        // Fix in Plex on a request's page.
        // The app's titles are read beforehand, as on a server that has been running.
        private async Task<MediaServerFix> FixEverythingAsync(ContentType type, int backend, int item)
        {
            await Mocker.Resolve<ILibraryTitles>().KnownAsync(Mocker.Resolve<IBackendService>().All());
            (await Fixes.AskAsync(Actor.Web("owner"), type, backend, item)).Success.Should().BeTrue();

            return Fixes.LatestFor(backend, item);
        }

        // An artist whose folder Plex was already asked to scan.
        private static MediaServerFixOrder ScannedArtist(params string[] files) =>
            new MediaServerFixOrder(new MediaServerTitle(ContentType.Music, "Radiohead", null, new[] { $"mbid://{ArtistId}" }), "/data/music/Radiohead", files, MediaServerFixActions.Scanned);

        private MediaServerFixStep LookAtArtist(MediaServerFixOrder order) =>
            new PlexFix(_plex, "http://plex", "token", order, "mbid://").Step(_plex.Sections(null, null).Where(l => l.Kind == "artist").ToList());

        [Test]
        public async Task the_card_asks_which_episodes_and_whats_wrong()
        {
            var title = $"{Instance("Sonarr").Id}:{_series}";
            var card = await Send(FakeInteraction.SlashCommand(RepairRoutes.Command).WithOption("title", title));
            card.Ephemeral.Should().BeTrue();
            card.Content.Should().StartWith("**Repair Severance (2022)");
            card.SelectMenu.Options.Select(o => o.Label).Should().Equal("All episodes", "Season 1");
            card.MoreMenus.Single().Placeholder.Should().Be("What's wrong in Plex?");
            card.MoreMenus.Single().Options.Select(o => o.Label).Should().Equal("It's missing", "It shows as something else", "Wrong picture or description", "It's there twice");
            card.Buttons.Select(b => b.Label).Should().Equal("Repair", "Cancel");

            (await Send(FakeInteraction.Button(card.Buttons[0].CustomId))).Content.Should().Be(DiscordText.ReplacePickFirst);

            var season = await Send(FakeInteraction.SelectMenu(card.SelectMenu.CustomId, "1"));
            season.MoreMenus[0].Options.Should().HaveCount(3).And.Contain(o => o.Label == "All episodes" && o.Default);

            var replace = await Send(FakeInteraction.SlashCommand(ReplaceRoutes.Command).WithOption("title", title));
            replace.Content.Should().EndWith("Wrong in Plex? Use `/repair`.");
            replace.MoreMenus[^1].Options.Should().HaveCount(4);
        }

        [Test]
        public async Task without_a_media_server_there_is_nothing_to_repair_in()
        {
            Connect();
            var title = $"{Instance("Sonarr").Id}:{_series}";

            (await Send(FakeInteraction.SlashCommand(RepairRoutes.Command).WithOption("title", title))).Content.Should().Be(MediaServerFixText.NotConnected);
            (await Send(FakeInteraction.SlashCommand(ReplaceRoutes.Command).WithOption("title", title))).Content.Should().NotContain("/repair");
        }

        [Test]
        public async Task a_missing_episode_is_scanned_in_and_refreshed_without_touching_the_file()
        {
            _plex.Under.Remove(First);

            (await Fix()).Content.Should().Be("Repairing **Severance (2022) S1E1**. You'll hear back here.");

            Told.Should().Be($"<@{Alice}> Repaired **Severance (2022) S1E1**: it was missing. It's in Plex now.");
            AdminFeed.Messages[^1].Content.Should().Be("**alice** asked to repair **Severance (2022) S1E1**\nWhy: it's missing\nResult: it was missing, it's in Plex now");
            _plex.Did.Should().Equal($"scan {FakePlexServer.Tv}/Severance (2022)", "refresh 5", "refresh 5-e1.mkv");
            Sonarr.DeletedFiles.Should().BeEmpty();
            Sonarr.EpisodeSearches.Should().BeEmpty();
            AdminNotices.Should().BeEmpty();
        }

        [TestCase("tvdb://462015")]
        [TestCase(null)]
        public async Task another_titles_information_or_none_is_matched_by_the_shows_own_id(string shown)
        {
            _plex.Items[0] = new PlexItem("5", "Something Else", 2001, shown == null ? Array.Empty<string>() : new[] { shown }) { IsUnmatched = shown == null };

            await Fix();

            Told.Should().Contain("It's back");
            _plex.Did.Should().Contain("match 5 tvdb-371980").And.NotContain("split 5");
        }

        [Test]
        public async Task another_titles_files_under_the_same_entry_are_split_off_first()
        {
            _plex.Under.Remove(Second);
            _plex.Items[0] = new PlexItem("5", "Something Else", 2001, new[] { "tvdb://462015" });
            _plex.Under[$"{FakePlexServer.Tv}/Something Else/Season 1/e1.mkv"] = "5";
            _plex.Disk[$"{FakePlexServer.Tv}/Something Else/Season 1/e1.mkv"] = true;

            await Fix();

            Told.Should().Contain("It's back");
            _plex.Did.Should().ContainInOrder("split 5", "match 5 tvdb-371980");
        }

        [Test]
        public async Task a_file_plex_cannot_play_needs_a_new_copy_and_the_admins_hear_why()
        {
            _plex.Disk[First] = false;

            await Fix();

            Told.Should().Contain("Plex can't show **Severance (2022) S1E1**: the file looks bad. Use /replace to get a new copy.").And.NotContain("e1.mkv");
            Asked.Should().BeEmpty();
            Result.Should().Be("Plex can't play the file \"e1.mkv\". It looks damaged.");
        }

        [Test]
        public async Task a_file_gone_from_the_disk_or_not_taken_needs_a_new_copy()
        {
            _plex.Disk.Remove(First);
            await Fix();
            Told.Should().Contain("the file looks bad");
            Result.Should().Contain("doesn't have the file \"e1.mkv\"");

            _plex.Under.Should().ContainKey(First, "its disk may only be away");
            _plex.Did.Should().NotContain(d => d.StartsWith("scan"));

            _plex.Under.Remove(First);
            _plex.Disk[First] = true;
            _plex.TakesNothing = true;
            await Fix();
            Result.Should().Contain("sees the file \"e1.mkv\" but doesn't add it");
        }

        [Test]
        public async Task a_library_that_names_no_ids_is_left_as_it_is()
        {
            _plex.Items[0] = new PlexItem("5", "Severance", 2022, Array.Empty<string>());
            _plex.Under[$"{FakePlexServer.Tv}/Something Else/Season 1/e1.mkv"] = "5";

            await Fix();

            Told.Should().Contain("Nothing was wrong with **Severance (2022) S1E1** in Plex. If the copy itself is bad, use `/replace`.");
            Result.Should().Be("nothing was wrong");
            _plex.Did.Should().NotContain(d => d.StartsWith("match") || d.StartsWith("split"));
        }

        [Test]
        public async Task another_shows_folder_of_the_same_name_is_never_touched()
        {
            const string OursAsPlexSeesIt = "/disk/tv/Severance (2022)/Season 1/e1.mkv";
            _plex.TvFolders.Add("/disk/tv");
            _plex.Items.Add(new PlexItem("6", "Something Else", 2001, new[] { "tvdb://462015" }));
            _plex.Items[0] = new PlexItem("5", "Another Severance", 1999, new[] { "tvdb://1" });
            _plex.Disk[OursAsPlexSeesIt] = true;
            _plex.Under[OursAsPlexSeesIt] = "6";

            await Fix();

            Told.Should().Contain("It's back");
            _plex.Did.Should().Contain("match 6 tvdb-371980").And.NotContain(d => d.Contains(" 5"));
        }

        // The episode is gone from the show's own folder, or the folder is gone, and another show has one named the same.
        [TestCase(true)]
        [TestCase(false)]
        public async Task another_show_is_never_given_this_ones_information_when_its_own_file_is_gone(bool hasItsFolder)
        {
            const string Ours = "/disk/tv/Severance (2022)/Season 1/e2.mkv";
            _plex.TvFolders.Add("/disk/tv");
            _plex.Items[0] = new PlexItem("5", "Another Severance", 1999, new[] { "tvdb://1" });
            _plex.Disk[hasItsFolder ? Ours : "/disk/tv/Something Else/e1.mkv"] = true;

            await Fix();

            Told.Should().Contain("Couldn't repair **Severance (2022) S1E1** by itself. The admins have been told.");
            Result.Should().Contain("can't tell if it's this title's folder");
            _plex.Did.Should().NotContain(d => d.StartsWith("match") || d.StartsWith("split") || d.StartsWith("refresh"));
        }

        [Test]
        public async Task a_whole_shows_missing_file_is_not_looked_for_in_another_shows_folder()
        {
            _plex.TvFolders.Add("/disk/tv");
            _plex.Items[0] = new PlexItem("5", "Another Severance", 1999, new[] { "tvdb://1" });
            _plex.Items.Add(new PlexItem("6", "Severance", 2022, new[] { OurId }));
            _plex.Disk["/disk/tv/Severance (2022)/Season 1/e2.mkv"] = true;
            _plex.Under["/disk/tv/Severance (2022)/Season 1/e2.mkv"] = "6";

            (await FixEverythingAsync(ContentType.Tv, Instance("Sonarr").Id, _series)).Message.Should().Contain("except for files that look bad");

            _plex.Did.Should().Contain("refresh 6").And.NotContain(d => d.Contains(" 5"));
        }

        [Test]
        public async Task a_stray_copy_in_another_folder_does_not_hold_up_the_rest()
        {
            _plex.TvFolders.Add("/plex/more");
            _plex.Disk["/plex/more/Severance (2022)/Season 1/e1.mkv"] = true;

            (await FixEverythingAsync(ContentType.Tv, Instance("Sonarr").Id, _series)).Succeeded.Should().BeTrue();

            _plex.Did.Should().Equal($"scan {FakePlexServer.Tv}/Severance (2022)", "refresh 5");
        }

        [Test]
        public async Task two_folders_nothing_tells_apart_are_told_to_the_admins()
        {
            _plex.TvFolders.Add("/plex/more");
            _plex.Disk["/plex/more/Severance (2022)/Season 1/e1.mkv"] = true;

            await Fix();

            Told.Should().Contain("Couldn't repair **Severance (2022) S1E1** by itself. The admins have been told.");
            Asked.Single().Askers.Should().Equal(new RepairAsker(Asked[0].Askers[0].UserId, "alice", RepairReason.Missing, Asked[0].Askers[0].FeedCardId));
            Result.Should().Contain("in more than one folder named \"Severance (2022)\"");
            _plex.Did.Should().BeEmpty();
        }

        [Test]
        public async Task one_bad_file_does_not_keep_the_others_wrong()
        {
            _plex.Items[0] = new PlexItem("5", "Something Else", 2001, new[] { "tvdb://462015" });
            _plex.Disk.Remove(Second);

            var fix = await FixEverythingAsync(ContentType.Tv, Instance("Sonarr").Id, _series);

            fix.Message.Should().Be("Plex shows **Severance (2022)** now, except for files that look bad. Use /replace to get new copies.");
            _plex.Did.Should().ContainInOrder("match 5 tvdb-371980", "refresh 5");
            AdminNotices.Single().Should().Contain("e2.mkv");
        }

        [Test]
        public async Task a_movie_missing_or_wrong_is_put_right_and_one_whose_folder_is_gone_needs_a_new_copy()
        {
            const int Movie = 77;
            var dune = Radarr.Catalog.Single(c => c.TmdbId == Dune);
            dune.LibraryId = Movie;
            dune.HasFile = true;
            dune.Path = "/data/films/Dune (2021)";
            Radarr.FilesOf[Movie] = new List<LibraryFile> { new(1, new JObject()) { Path = "/data/films/Dune (2021)/Dune.mkv" } };
            const string File = $"{FakePlexServer.Movies}/Dune (2021)/Dune.mkv";
            _plex.Disk[File] = true;
            _plex.Items.Add(new PlexItem("8", "Dune", 1984, new[] { "tmdb://841" }));
            _plex.Under[File] = "8";
            _plex.Known[$"tmdb-{Dune}"] = new PlexItem("8", "Dune", 2021, new[] { $"tmdb://{Dune}" });

            (await FixEverythingAsync(ContentType.Movie, Instance("Radarr").Id, Movie)).Succeeded.Should().BeTrue();
            _plex.Did.Should().Contain($"match 8 tmdb-{Dune}");

            _plex.Disk.Remove(File);
            _plex.Disk[$"{FakePlexServer.Movies}/Other (2020)/Other.mkv"] = true;
            var gone = await FixEverythingAsync(ContentType.Movie, Instance("Radarr").Id, Movie);

            gone.Message.Should().Contain("the file looks bad");
            _plex.Under.Should().ContainKey(File, "its disk may only be away");
        }

        // The show is there, and one episode is under another show with nothing else, or with episodes of its own.
        [TestCase(false, "It's back, and the wrong entry is gone.")]
        [TestCase(true, "It's back.")]
        public async Task an_episode_under_another_show_joins_the_rest_and_the_answer_says_what_was_cleared(bool holdsOthers, string ending)
        {
            const string Theirs = $"{FakePlexServer.Tv}/Severance at Home (2020)/Season 1/e1.mkv";
            ShowTwice();

            if (holdsOthers)
            {
                _plex.Disk[Theirs] = true;
                _plex.Under.Remove(First);
                _plex.Under[Theirs] = "6";
                _plex.Under[First] = "6";
            }

            await Fix();

            Told.Should().EndWith($"Repaired **Severance (2022) S1E1**: it was under Severance at Home (2020). {ending}");
            _plex.Under[First].Should().Be("5");
            _plex.Items.Should().HaveCount(holdsOthers ? 2 : 1);
            AuditTrail.Last(a => a.Action == MediaServerFixes.ResultAction).Detail.Should().EndWith("moved back from Severance at Home (2020)");
            holdsOthers.Should().Be(_plex.Under.GetValueOrDefault(Theirs) == "6");
            _plex.Disk.Should().ContainKey(First).And.ContainKey(Second);
        }

        // Another show's entry that had an episode from this folder, gone since: matched to the show, Plex joins the two.
        [Test]
        public async Task an_entry_whose_file_is_gone_joins_the_show_too()
        {
            const string Old = $"{FakePlexServer.Tv}/Severance (2022)/Season 1/old.mkv";
            ShowTwice();
            _plex.Under[First] = "5";
            _plex.Under[Old] = "6";
            _plex.Trash.Add(Old);
            _plex.KeepsTrash = true;

            await Fix();

            Told.Should().Contain("the wrong entry, Severance at Home (2020), is gone.");
            _plex.Items.Should().ContainSingle(i => i.Key == "5");
        }

        [Test]
        public async Task the_show_there_twice_is_put_together()
        {
            ShowTwice();
            _plex.Items[1] = _plex.Items[0] with { Key = "6" };

            await Fix();

            Told.Should().Contain("it was there twice. It's one entry now.");
            _plex.Items.Should().ContainSingle();
            _plex.Did.Should().ContainSingle(d => d.StartsWith("merge"));
        }

        // Its disk is away: Plex sees none of the files, or not all of them.
        [Test]
        public async Task nothing_is_scanned_that_could_take_an_entry_out_while_files_cannot_be_seen()
        {
            const string Elsewhere = $"{FakePlexServer.Tv}/Severance (2022)/Season 2/e1.mkv";
            Sonarr.FilesOf[_series].Add(new LibraryFile(99, new JObject()) { Path = "/data/tv/Severance (2022)/Season 2/e1.mkv" });
            _plex.Under[Elsewhere] = "5";

            (await FixEverythingAsync(ContentType.Tv, Instance("Sonarr").Id, _series)).Succeeded.Should().BeFalse();

            _plex.Did.Where(d => d.StartsWith("scan")).Should().Equal($"scan {FakePlexServer.Tv}/Severance (2022)/Season 1");
            _plex.Under.Should().ContainKey(Elsewhere);

            _plex.Disk.Clear();
            await FixEverythingAsync(ContentType.Tv, Instance("Sonarr").Id, _series);
            _plex.Did.Count(d => d.StartsWith("scan")).Should().Be(1);
            _plex.Under.Should().HaveCount(3);
        }

        // One episode is picked, and another season's disk is away: whether the app still says it's there or not.
        [TestCase(true)]
        [TestCase(false)]
        public async Task a_season_that_cannot_be_seen_stays_in_plex_when_one_episode_is_put_right(bool isKnown)
        {
            const string Elsewhere = $"{FakePlexServer.Tv}/Severance (2022)/Season 2/e1.mkv";
            _plex.Under[Elsewhere] = "5";

            if (isKnown)
            {
                Sonarr.FilesOf[_series].Add(new LibraryFile(99, new JObject()) { Path = "/data/tv/Severance (2022)/Season 2/e1.mkv" });
            }

            await Fix();

            _plex.Did.Should().Contain($"scan {FakePlexServer.Tv}/Severance (2022)/Season 1");
            _plex.Under.Should().ContainKey(Elsewhere);
        }

        // The other show had two folders of its own under the entry: the split takes those apart too.
        [Test]
        public async Task what_a_split_took_apart_of_another_show_is_put_together_again()
        {
            var theirs = new[] { "One", "Two" }.Select(f => $"{FakePlexServer.Tv}/Severance at Home {f}/Season 1/e1.mkv").ToList();
            ShowTwice();
            theirs.ForEach(f => _plex.Disk[f] = true);
            theirs.ForEach(f => _plex.Under[f] = "6");

            await Fix();

            _plex.Under[First].Should().Be("5");
            _plex.Items.Should().HaveCount(2);
            _plex.Under[theirs[0]].Should().Be(_plex.Under[theirs[1]]);
        }

        // Another show the app has is wrongly shown as this one, in its own folder.
        [Test]
        public async Task another_titles_file_shown_as_this_one_is_not_merged_into_it()
        {
            var other = Sonarr.AddToLibrary(LongShow);
            Sonarr.Catalog.Single(c => c.TvdbId == LongShow).Path = "/data/tv/The Severance";
            Sonarr.FilesOf[other] = new List<LibraryFile> { new(98, new JObject()) { Path = "/data/tv/The Severance/Season 1/e1.mkv" } };
            const string Theirs = $"{FakePlexServer.Tv}/The Severance/Season 1/e1.mkv";
            ShowTwice();
            _plex.Items[1] = _plex.Items[0] with { Key = "6" };
            _plex.Under[First] = "5";
            _plex.Under[Theirs] = "6";
            _plex.Disk[Theirs] = true;

            await Fix();

            _plex.Did.Should().NotContain(d => d.StartsWith("merge"));
            _plex.Under[Theirs].Should().Be("6");
        }

        // Plex shows the first episode as another show, and the rest as the show itself.
        private void ShowTwice()
        {
            _plex.Items[0] = _plex.Items[0] with { Guid = "plex://show/severance" };
            _plex.Known["tvdb-371980"] = _plex.Items[0];
            _plex.Items.Add(new PlexItem("6", "Severance at Home", 2020, new[] { "tvdb://462015" }) { Guid = "plex://show/home" });
            _plex.Under[First] = "6";
        }

        [TestCase(false, true)]
        [TestCase(true, false)]
        public void an_artist_is_matched_by_its_id_but_one_holding_other_folders_is_left_whole(bool holdsOthers, bool isPutRight)
        {
            const string Track = $"{FakePlexServer.Music}/Radiohead/OK Computer/01.flac";
            _plex.Disk[Track] = true;
            _plex.Items.Add(new PlexItem("9", "Somebody", null, new[] { "mbid://other" }));
            _plex.Under[Track] = "9";
            _plex.Known[$"mbid-{ArtistId}"] = new PlexItem("9", "Radiohead", null, new[] { $"mbid://{ArtistId}" });

            if (holdsOthers)
            {
                _plex.Under[$"{FakePlexServer.Music}/Somebody/Album/01.flac"] = "9";
            }

            var step = LookAtArtist(ScannedArtist("Radiohead/OK Computer/01.flac"));

            step.Did.Should().Be(isPutRight ? MediaServerFixActions.Matched : MediaServerFixActions.None);
            _plex.Did.Should().NotContain("split 9");
        }

        [Test]
        public void an_artists_own_entry_is_put_right_beside_one_that_holds_other_folders()
        {
            var files = new[] { "Radiohead/OK Computer/01.flac", "Radiohead/Kid A/01.flac" };
            _plex.Items.Add(new PlexItem("9", "Radiohead", null, Array.Empty<string>()) { IsUnmatched = true });
            _plex.Items.Add(new PlexItem("10", "Somebody", null, new[] { "mbid://other" }));
            _plex.Known[$"mbid-{ArtistId}"] = new PlexItem("9", "Radiohead", null, new[] { $"mbid://{ArtistId}" });
            _plex.Disk[$"{FakePlexServer.Music}/{files[0]}"] = true;
            _plex.Disk[$"{FakePlexServer.Music}/{files[1]}"] = true;
            _plex.Under[$"{FakePlexServer.Music}/{files[0]}"] = "9";
            _plex.Under[$"{FakePlexServer.Music}/{files[1]}"] = "10";
            _plex.Under[$"{FakePlexServer.Music}/Somebody/Album/01.flac"] = "10";
            var order = ScannedArtist(files);

            LookAtArtist(order).Did.Should().Be(MediaServerFixActions.Matched);
            order = order with { Done = order.Done | MediaServerFixActions.Matched | MediaServerFixActions.Refreshed };

            LookAtArtist(order).Should().BeEquivalentTo(new { State = MediaServerFixState.NotShown, Problem = MediaServerText.StillAnother("Somebody") });
            _plex.Did.Should().Equal($"match 9 mbid-{ArtistId}");
        }

        [Test]
        public async Task a_folder_plex_does_not_have_is_told_to_the_admins()
        {
            _plex.Disk.Clear();

            await Fix();

            Told.Should().Contain("Couldn't repair **Severance (2022) S1E1** by itself. The admins have been told.");
            Result.Should().Contain("none of Plex's libraries has the folder \"Severance (2022)\"");
        }

        [Test]
        public async Task an_id_plex_does_not_know_is_told_to_the_admins()
        {
            _plex.Items[0] = new PlexItem("5", "Something Else", 2001, new[] { "tvdb://462015" });
            _plex.Known.Clear();

            await Fix();

            Told.Should().Contain("Couldn't repair **Severance (2022) S1E1** by itself. The admins have been told.");
            Result.Should().Contain("tvdb://371980");
        }

        [Test]
        public async Task an_unreachable_server_changes_nothing()
        {
            _plex.IsDown = true;

            var said = await Fix();

            said.Content.Should().Contain("Plex can't be reached, so nothing changed.");
            Result.Should().Be("nothing changed: Plex can't be reached");
        }

        [Test]
        public async Task a_slow_server_is_said_once_and_the_answer_still_comes_after_a_restart()
        {
            _plex.Under.Remove(First);
            _plex.TakesNothing = true;
            _plex.Busy = true;

            await Fix();

            Told.Should().Contain("Plex is still working on **Severance (2022) S1E1**. You'll hear here when it's done.");
            var said = Discord.Channels[ChannelOf(Alice)].Messages.Count;
            await Fixes.CheckAsync();
            Discord.Channels[ChannelOf(Alice)].Messages.Should().HaveCount(said);

            _plex.Under[First] = "5";
            _plex.Busy = false;
            await Fixes.CheckAsync();
            await Fixes.CheckAsync();

            Told.Should().Contain("it was missing. It's in Plex now.");
        }

        [Test]
        public async Task an_admin_starts_it_on_a_requests_page_and_reads_the_answer_there()
        {
            var requests = Mocker.Resolve<IRequestRepository>();
            var request = requests.Insert(new Request
            {
                ContentType = ContentType.Tv, Title = "Severance", Year = 2022, TvdbId = Severance, BackendId = Instance("Sonarr").Id, ExternalItemId = _series, Status = RequestStatus.Available
            });
            var web = Mocker.Resolve<PortalMediaServerFix>();
            web.StateOf(request.Id).Should().Be(new PortalMediaServerFixState("Plex", false, false, null));
            _plex.Under.Remove(Second);
            var said = Discord.Channels[ChannelOf(Alice)].Messages.Count;

            (await web.StartAsync(request.Id, Actor.Web("owner"))).Message.Should().Be("Fixing **Severance (2022)** in Plex. You'll hear back here.");

            web.StateOf(request.Id).Should().Be(new PortalMediaServerFixState("Plex", false, true, "**Severance (2022)** is showing correctly in Plex now."));
            _plex.Under.Should().ContainKey(Second);
            Discord.Channels[ChannelOf(Alice)].Messages.Should().HaveCount(said);

            Connect();
            web.StateOf(request.Id).Server.Should().BeNull("nothing's connected to fix it in");
        }

        [Test]
        public async Task a_new_copy_after_replace_is_scanned_in_without_anyone_asking_or_hearing()
        {
            _plex.Under.Remove(First);
            var said = Discord.Channels[ChannelOf(Alice)].Messages.Count;

            Fixes.Follow(new ReplacePick(ContentType.Tv, Instance("Sonarr").Id, _series, 1, 1));
            _plex.Under.Should().ContainKey(First, "the scan is right away");
            await Fixes.CheckAsync();
            await Fixes.CheckAsync();

            Mocker.Resolve<IMediaServerFixRepository>().All().Single().Succeeded.Should().BeTrue();
            Discord.Channels[ChannelOf(Alice)].Messages.Should().HaveCount(said);
            AdminNotices.Should().BeEmpty();
        }

        // /replace repairs nothing, and reports nothing of a repair.
        [Test]
        public async Task a_new_copy_the_server_sees_late_is_scanned_for_again_and_nobody_hears_of_one_that_never_shows()
        {
            _plex.Under.Remove(First);
            _plex.TakesNothing = true;

            Fixes.Follow(new ReplacePick(ContentType.Tv, Instance("Sonarr").Id, _series, 1, 1));
            await Fixes.CheckAsync();
            await Fixes.CheckAsync();
            _plex.Did.Count(d => d.StartsWith("scan")).Should().Be(2);

            _now += MediaServerFixes.NewCopySettledAfter;
            await Fixes.CheckAsync();
            Mocker.Resolve<IMediaServerFixRepository>().All().Single().IsOpen.Should().BeFalse();
            AdminNotices.Should().BeEmpty();
            AuditTrail.Should().NotContain(a => a.Action == MediaServerFixes.ResultAction);
        }

        [Test]
        public async Task a_new_copy_under_another_title_is_only_scanned_for()
        {
            _plex.Items[0] = new PlexItem("5", "Something Else", 2001, new[] { "tvdb://462015" });

            Fixes.Follow(new ReplacePick(ContentType.Tv, Instance("Sonarr").Id, _series, 1, 1));
            await Fixes.CheckAsync();
            await Fixes.CheckAsync();

            _plex.Did.Should().OnlyContain(d => d.StartsWith("scan"));
            Mocker.Resolve<IMediaServerFixRepository>().All().Single().IsOpen.Should().BeFalse();
        }

        [Test]
        public async Task a_copy_replaced_again_is_no_longer_waited_for()
        {
            _plex.TakesNothing = true;
            _plex.Under.Remove(First);
            var pick = new ReplacePick(ContentType.Tv, Instance("Sonarr").Id, _series, 1, 1);
            Fixes.Follow(pick);
            var second = First.Replace("e1.mkv", "e1-again.mkv");
            _plex.Disk.Remove(First);
            _plex.Disk[second] = true;
            _plex.TakesNothing = false;
            Sonarr.FilesOf[_series][0] = Sonarr.FilesOf[_series][0] with { Path = "/data/tv/Severance (2022)/Season 1/e1-again.mkv" };

            Fixes.Follow(pick);
            _now += MediaServerFixes.NewCopySettledAfter;
            await Fixes.CheckAsync();
            await Fixes.CheckAsync();

            Mocker.Resolve<IMediaServerFixRepository>().All().Single().Succeeded.Should().BeTrue();
            AdminNotices.Should().BeEmpty();
        }

        [Test]
        public async Task the_server_taken_away_meanwhile_ends_it_without_saying_it_worked()
        {
            _plex.Under.Remove(First);
            _plex.TakesNothing = true;
            _plex.Busy = true;
            await Fix();
            Connect();

            await Fixes.CheckAsync();

            var ended = Mocker.Resolve<IMediaServerFixRepository>().All().Single();
            ended.IsOpen.Should().BeFalse();
            ended.Succeeded.Should().BeFalse();
            Told.Should().Contain("No media server is connected.");
            AuditTrail.Last(a => a.Action == MediaServerFixes.ResultAction).Detail.Should().Contain("nothing changed");
        }

        [Test]
        public async Task finished_ones_are_forgotten_after_a_day()
        {
            await Fix();
            _now += TimeSpan.FromDays(1.1);

            await Fixes.CheckAsync();

            Mocker.Resolve<IMediaServerFixRepository>().All().Should().BeEmpty();
        }
    }
}
