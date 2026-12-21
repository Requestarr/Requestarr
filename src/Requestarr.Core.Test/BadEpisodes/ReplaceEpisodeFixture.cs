using System;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.BadEpisodes
{
    // /replace on an episode, over the fake server and the fake Sonarr: the file goes, the grab it came from is marked
    // failed, an episode search starts, and the member and the admin feed hear how it ends.
    [TestFixture]
    public class ReplaceEpisodeFixture : RequestMessageScenario
    {
        private const string Release = "Severance.S01E02.1080p.WEB-DL-GOOD";
        private const string Download = "abc123";

        private int _series;

        private BackendInstance SonarrInstance => Instance("Sonarr");

        private EpisodeFlagService Flags => (EpisodeFlagService)Mocker.Resolve<IEpisodeFlagService>();

        private IEpisodeFlagRepository FlagStore => Mocker.Resolve<IEpisodeFlagRepository>();

        private EpisodeInfo EpisodeTwo => Sonarr.Episodes[_series].Single(e => e.SeasonNumber == 1 && e.EpisodeNumber == 2);

        private FakeDiscordGuild.FakeChannel Feed => Discord.Channels[ulong.Parse(Config.FeedChannelId)];

        [SetUp]
        public void SeveranceInTheLibrary()
        {
            _series = Sonarr.AddToLibrary(Severance);
            Sonarr.Season(_series, 1, aired: 3, withFiles: 3);
        }

        private FakeInteraction Flag(ulong user, string reason = "picture", string note = null, int episode = 2)
        {
            var command = FakeInteraction.SlashCommand(ReplaceRoutes.Command).WithOption("type", "tv")
                .WithOption("title", $"{SonarrInstance.Id}:{_series}").WithOption("season", "1").WithOption("episode", episode.ToString()).WithOption("reason", reason)
                .By(user).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(user));

            return note == null ? command : command.WithOption("note", note);
        }

        // Sonarr grabbed the release and imported it as episode 2's file.
        private int GrabbedAndImported()
        {
            Sonarr.Grab(_series, 1, EpisodeTwo.Id, Release, Download);
            var grab = Sonarr.History[(_series, 1)][0].Id;
            Sonarr.Import(_series, 1, EpisodeTwo.Id, Release, Download);
            return grab;
        }

        [Test]
        public async Task a_flag_drops_the_file_blocks_the_release_it_came_from_and_searches_again()
        {
            var grab = GrabbedAndImported();
            var file = EpisodeTwo.EpisodeFileId.Value;

            var run = await Harness.SendAsync(Flag(Alice));

            Sonarr.DeletedFiles.Should().Equal(file);
            Sonarr.MarkedFailed.Should().Equal(grab);
            Sonarr.EpisodeSearches.Single().Should().Equal(EpisodeTwo.Id);
            run.Responder.Responses[0].Ephemeral.Should().BeFalse("the flag is a message in the member's own channel");
            run.LastReply.Content.Should().StartWith(DiscordText.FlagHeader(FlagState.Searching))
                .And.Contain("Replacing Severance (2022) S1E2 (Picture problem). The bad copy is removed and blocked, and a new one is on its way.")
                .And.NotContain(DiscordText.FlagBlockLine(BlockOutcome.Blocked, "Sonarr"));

            Feed.Messages[^1].Content.Should().StartWith(DiscordText.FlagFeedHeader("alice")).And.Contain($"**Blocked:** {Release}").And.Contain("on Sonarr");
            AuditTrail.Should().Contain(a => a.Action == "episode.flag" && a.Detail.Contains("Picture problem"));
            FlagStore.All().Single().MessageId.Should().Be(run.Responder.MessageId.ToString());
        }

        [Test]
        public async Task with_no_record_of_the_grab_the_file_still_goes_and_a_search_starts()
        {
            var file = EpisodeTwo.EpisodeFileId.Value;

            var run = await Harness.SendAsync(Flag(Alice, "version"));

            Sonarr.DeletedFiles.Should().Equal(file);
            Sonarr.MarkedFailed.Should().BeEmpty();
            Sonarr.EpisodeSearches.Single().Should().Equal(EpisodeTwo.Id);
            FlagStore.All().Single().Block.Should().Be(BlockOutcome.NoRecord);
            run.LastReply.Content.Should().Contain("The bad copy is removed, and a new one is on its way.")
                .And.Contain("Sonarr had no record of which release the file came from, so nothing was blocked.");
            Feed.Messages[^1].Content.Should().Contain("Sonarr had no record of which release the file came from, so nothing was blocked.");
        }

        [Test]
        public async Task a_grab_with_no_download_ID_is_found_by_its_release_name()
        {
            // A blackhole download client records no download ID, so the import has none either.
            Sonarr.Grab(_series, 1, EpisodeTwo.Id, "Severance.S01E02.1080p.WEB-DL-OTHER", null);
            Sonarr.Grab(_series, 1, EpisodeTwo.Id, Release, null);
            var grab = Sonarr.History[(_series, 1)][0].Id;
            Sonarr.Import(_series, 1, EpisodeTwo.Id, Release, null);

            await Harness.SendAsync(Flag(Alice));

            Sonarr.MarkedFailed.Should().Equal(grab);
            FlagStore.All().Single().BlockedRelease.Should().Be(Release);
        }

        [Test]
        public async Task an_import_by_hand_under_another_name_has_no_grab_to_block()
        {
            Sonarr.Grab(_series, 1, EpisodeTwo.Id, Release, null);
            Sonarr.Import(_series, 1, EpisodeTwo.Id, "Severance.S01E02.copied.by.hand", null);

            await Harness.SendAsync(Flag(Alice));

            Sonarr.MarkedFailed.Should().BeEmpty();
            FlagStore.All().Single().Block.Should().Be(BlockOutcome.NoRecord);
        }

        [Test]
        public async Task a_search_that_finds_nothing_tells_the_member_and_the_admins()
        {
            await Harness.SendAsync(Flag(Alice));
            Sonarr.Commands[Sonarr.Commands.Keys.Single()] = new CommandState(true, false);

            await Flags.CheckAsync();

            FlagStore.All().Single().State.Should().Be(FlagState.NotFound);
            Latest(Alice).Content.Should().StartWith($"<@{Alice}>\n{DiscordText.FlagHeader(FlagState.NotFound)}")
                .And.Contain("Sonarr found no other version. It stays missing, and the admins have been told.");
            Feed.Messages[^1].Content.Should().Contain(DiscordText.FlagHeader(FlagState.NotFound));
            ChannelFor(Alice).Messages.Count(m => m.Content?.Contains("Severance (2022)") == true).Should().Be(1, "the flag's message is reposted, not added to");
            AuditTrail.Should().Contain(a => a.Action == "episode.flag.result" && a.Detail.EndsWith("NotFound"));
        }

        [Test]
        public async Task a_version_that_comes_in_after_nothing_was_found_is_still_told()
        {
            await Harness.SendAsync(Flag(Alice));
            Sonarr.Commands[Sonarr.Commands.Keys.Single()] = new CommandState(true, false);
            await Flags.CheckAsync();

            Sonarr.NewFile(EpisodeTwo.Id);
            await Flags.CheckAsync();

            FlagStore.All().Single().State.Should().Be(FlagState.Replaced);
            Latest(Alice).Content.Should().Contain(DiscordText.FlagHeader(FlagState.Replaced));
        }

        [Test]
        public async Task an_episode_Sonarr_stopped_monitoring_when_its_file_went_is_monitored_again()
        {
            await Harness.SendAsync(Flag(Alice));
            Sonarr.Unmonitor(EpisodeTwo.Id);

            await Flags.CheckAsync();

            EpisodeTwo.Monitored.Should().BeTrue();
        }

        [Test]
        public async Task every_episode_in_a_shared_file_is_searched_for()
        {
            var file = EpisodeTwo.EpisodeFileId;
            Sonarr.Episodes[_series] = Sonarr.Episodes[_series].Select(e => e.EpisodeNumber == 3 ? e with { EpisodeFileId = file } : e).ToList();
            var three = Sonarr.Episodes[_series].Single(e => e.EpisodeNumber == 3).Id;

            await Harness.SendAsync(Flag(Alice));

            Sonarr.DeletedFiles.Should().Equal(file.Value);
            Sonarr.EpisodeSearches.Single().Should().Equal(EpisodeTwo.Id, three);
        }

        [Test]
        public async Task a_failed_search_tells_the_member_and_the_admins()
        {
            await Harness.SendAsync(Flag(Alice));
            Sonarr.Commands[Sonarr.Commands.Keys.Single()] = new CommandState(true, true);

            await Flags.CheckAsync();

            FlagStore.All().Single().State.Should().Be(FlagState.SearchFailed);
            Latest(Alice).Content.Should().Contain("Sonarr couldn't search for another version. It stays missing, and the admins have been told.");
            Feed.Messages[^1].Content.Should().Contain(DiscordText.FlagHeader(FlagState.SearchFailed));
        }

        [Test]
        public async Task a_search_Sonarr_refuses_is_a_failed_search_at_once()
        {
            Sonarr.FailSearches = true;

            var run = await Harness.SendAsync(Flag(Alice));

            Sonarr.DeletedFiles.Should().HaveCount(1, "the bad file still goes");
            FlagStore.All().Single().State.Should().Be(FlagState.SearchFailed);
            run.LastReply.Content.Should().StartWith(DiscordText.FlagHeader(FlagState.SearchFailed));
            Feed.Messages[^1].Content.Should().Contain(DiscordText.FlagHeader(FlagState.SearchFailed));
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public async Task a_grab_then_a_new_file_tells_the_member_the_new_version_is_in()
        {
            await Harness.SendAsync(Flag(Alice));
            Sonarr.Grab(_series, 1, EpisodeTwo.Id, "Severance.S01E02.1080p.WEB-DL-OTHER", "def456");

            await Flags.CheckAsync();
            Latest(Alice).Content.Should().Contain(DiscordText.FlagHeader(FlagState.Downloading));

            Sonarr.NewFile(EpisodeTwo.Id);
            await Flags.CheckAsync();

            FlagStore.All().Single().State.Should().Be(FlagState.Replaced);
            Latest(Alice).Content.Should().Contain(DiscordText.FlagHeader(FlagState.Replaced)).And.Contain("The new version is ready.");
            Feed.Messages[^1].Content.Should().Contain(DiscordText.FlagHeader(FlagState.Replaced));
        }

        [Test]
        public async Task a_download_that_never_comes_in_is_given_up_after_a_week()
        {
            await Harness.SendAsync(Flag(Alice));
            Sonarr.Grab(_series, 1, EpisodeTwo.Id, "Severance.S01E02.1080p.WEB-DL-STUCK", "ghi789");
            await Flags.CheckAsync();

            Flags.Clock = () => DateTime.UtcNow + EpisodeFlagService.GiveUpAfter + TimeSpan.FromMinutes(1);
            await Flags.CheckAsync();

            FlagStore.All().Single().State.Should().Be(FlagState.NotArrived);
            Latest(Alice).Content.Should().Contain("Nothing came in within 7 days. It stays missing, and the admins have been told.");
        }

        [Test]
        public async Task flagging_a_show_someone_requested_follows_it_and_Unfollow_undoes_that()
        {
            var bobs = RequestStore.Insert(new Request { OwnerUserId = UserFor(Bob).Id, ContentType = ContentType.Tv, Title = "Severance", Year = 2022, TvdbId = Severance, BackendId = SonarrInstance.Id, Status = RequestStatus.Available, Requested = DateTime.UtcNow });

            var run = await Harness.SendAsync(Flag(Alice));

            var follows = Mocker.Resolve<IRequestSubscriberRepository>();
            follows.ForRequest(bobs.Id).Select(s => s.UserId).Should().Equal(UserFor(Alice).Id);
            run.LastReply.Content.Should().EndWith(DiscordText.NowFollowing("Severance (2022)"));
            var unfollow = run.LastReply.Buttons.Single();
            unfollow.Label.Should().Be(DiscordText.UnfollowLabel);

            var press = await Harness.SendAsync(FakeInteraction.Button(unfollow.CustomId).By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)).OnMessage(run.Responder.MessageId));

            follows.ForRequest(bobs.Id).Should().BeEmpty();
            press.Responder.Responses[0].Reply.Buttons.Should().BeEmpty();
            press.Responder.Responses[0].Reply.Content.Should().NotContain("following");
            press.LastReply.Content.Should().Be(DiscordText.NoLongerFollowing("Severance (2022)"));
            press.LastReply.Ephemeral.Should().BeTrue();

            var bobPress = await Harness.SendAsync(FakeInteraction.Button(unfollow.CustomId).By(Bob).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Bob)));
            bobPress.LastReply.Content.Should().Be(DiscordText.FlagNotYours);
        }

        [Test]
        public async Task a_show_nobody_requested_is_recorded_from_the_library_and_followed()
        {
            var run = await Harness.SendAsync(Flag(Alice));

            var record = RequestStore.All().Should().ContainSingle().Subject;
            record.HasRequester.Should().BeFalse();
            record.Status.Should().Be(RequestStatus.Available);
            record.BackendId.Should().Be(SonarrInstance.Id);
            record.ExternalItemId.Should().Be(_series);
            record.TvdbId.Should().Be(Severance);
            record.Seasons.Should().Equal(1);
            Mocker.Resolve<IRequestSubscriberRepository>().ForRequest(record.Id).Select(s => s.UserId).Should().Equal(UserFor(Alice).Id);

            run.LastReply.Content.Should().EndWith(DiscordText.NowFollowing("Severance (2022)"));
            run.LastReply.Buttons.Single().Label.Should().Be(DiscordText.UnfollowLabel);
            Feed.Messages.Should().Contain(m => m.Embeds.Any(e => e.Description.Contains(DiscordText.NotRequested) && e.Description.Contains("Season 1 in the library")));
        }

        [Test]
        public async Task a_recorded_show_is_nobodys_request_and_counts_against_no_limit()
        {
            var requests = Mocker.Resolve<IRequestService>();
            var before = requests.QuotaSummary(UserFor(Alice));

            await Harness.SendAsync(Flag(Alice));

            RequestStore.OwnedBy(UserFor(Alice).Id).Should().BeEmpty();
            requests.QuotaSummary(UserFor(Alice)).Should().Be(before);
        }

        [Test]
        public async Task a_second_member_flagging_a_recorded_show_follows_the_same_record()
        {
            await Harness.SendAsync(Flag(Alice));
            await Harness.SendAsync(Flag(Bob, episode: 3));

            var record = RequestStore.All().Should().ContainSingle().Subject;
            Mocker.Resolve<IRequestSubscriberRepository>().ForRequest(record.Id).Select(s => s.UserId).Should().BeEquivalentTo(new[] { UserFor(Alice).Id, UserFor(Bob).Id });
        }

        [Test]
        public async Task only_members_who_can_request_tv_flag_and_only_in_their_own_channel()
        {
            var elsewhere = await Harness.SendAsync(Flag(Alice).InChannel(ChannelOf(Bob)));
            elsewhere.LastReply.Content.Should().Be(DiscordText.OwnChannelOnly);

            await SetAccess(Alice, "tv", "off");
            var noTv = await Harness.SendAsync(Flag(Alice));
            noTv.LastReply.Content.Should().Be(DiscordText.AccessOff(ContentType.Tv));

            Sonarr.DeletedFiles.Should().BeEmpty();
        }

        [Test]
        public async Task other_needs_a_note()
        {
            (await Harness.SendAsync(Flag(Alice, "other"))).LastReply.Content.Should().Be(DiscordText.FlagNoteNeeded);
            Sonarr.DeletedFiles.Should().BeEmpty();

            var run = await Harness.SendAsync(Flag(Alice, "other", "the subtitles are burned in"));
            run.LastReply.Content.Should().Contain("(Other: the subtitles are burned in)");
        }

        [Test]
        public async Task an_episode_without_a_file_is_refused()
        {
            Sonarr.Season(_series, 2, aired: 2, withFiles: 0);

            var run = await Harness.SendAsync(Flag(Alice).WithOption("season", "2").WithOption("episode", "1"));

            run.LastReply.Content.Should().Be(DiscordText.FlagEpisodeNotFound);
            Sonarr.DeletedFiles.Should().BeEmpty();
        }

        [Test]
        public async Task type_show_season_and_episode_are_suggested_from_the_library()
        {
            Sonarr.Season(_series, 2, aired: 2, withFiles: 0);
            var show = $"{SonarrInstance.Id}:{_series}";
            Task<InteractionRun> Suggest(string option, string typed) => Harness.SendAsync(
                FakeInteraction.Autocomplete(ReplaceRoutes.Command, option, typed).WithOption("type", option == "type" ? typed : "tv")
                    .WithOption("title", option == "title" ? typed : show).WithOption("season", "1")
                    .By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)));

            (await Suggest("type", "tv")).Responder.Suggestions.Select(c => c.Value).Should().Equal("tv");
            (await Suggest("title", "sever")).Responder.Suggestions.Should().Equal(new InteractionChoice("Severance (2022)", show));
            (await Suggest("season", string.Empty)).Responder.Suggestions.Select(c => c.Name).Should().Equal("Season 1");
            (await Suggest("episode", "chapter 3")).Responder.Suggestions.Should().Equal(new InteractionChoice("Episode 3: Chapter 3", "3"));
        }
    }
}
