using System;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Admin;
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
    // failed, an episode search starts, and the member and the admins hear how it ends.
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

        [SetUp]
        public void SeveranceInTheLibrary()
        {
            _series = Sonarr.AddToLibrary(Severance);
            Sonarr.Season(_series, 1, aired: 3, withFiles: 3);
        }

        // Replace pressed on a card with the season, episode and reason picked; with a note, the form for Other sent.
        private FakeInteraction Flag(ulong user, string reason = "picture", string note = null, int episode = 2, int season = 1)
        {
            var state = new ReplaceState(SonarrInstance.Id, _series, season, episode, reason, 0, 0).Id;
            var press = note == null ? FakeInteraction.Button($"{ReplaceRoutes.Go}:{state}") : FakeInteraction.ModalSubmit($"{ReplaceRoutes.Note}:{state}").WithField(ReplaceRoutes.NoteField, note);

            return press.By(user).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(user));
        }

        // The replacement's message in the member's channel, and its ID.
        private InteractionReply Posted(ulong user) => Discord.Channels[ChannelOf(user)].Messages[^1];

        private ulong PostedId(ulong user) => Discord.Channels[ChannelOf(user)].MessageIds[^1];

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
            run.Responder.OriginalDeleted.Should().BeTrue("the card goes once the replacement starts");
            Posted(Alice).Ephemeral.Should().BeFalse("the flag is a message in the member's own channel");
            Posted(Alice).Content.Should().StartWith(DiscordText.FlagHeader(FlagState.Searching))
                .And.Contain("Replacing Severance (2022) S1E2 (Picture problem). The bad copy is removed and blocked, and a new one is on its way.")
                .And.NotContain(DiscordText.FlagBlockLine(BlockOutcome.Blocked, "Sonarr"));

            AdminFeed.Messages[^1].Content.Should().Be("**alice** asked to replace **Severance (2022) S1E2**\nWhy: picture problem\nResult: searching");
            AdminFeed.Messages[^1].Quiet.Should().BeTrue();
            AuditTrail.Should().Contain(a => a.Action == "episode.flag" && a.Detail.Contains("picture problem"));
            FlagStore.All().Single().MessageId.Should().Be(PostedId(Alice).ToString());
        }

        [Test]
        public async Task with_no_record_of_the_grab_the_file_still_goes_and_a_search_starts()
        {
            var file = EpisodeTwo.EpisodeFileId.Value;

            await Harness.SendAsync(Flag(Alice, "version"));

            Sonarr.DeletedFiles.Should().Equal(file);
            Sonarr.MarkedFailed.Should().BeEmpty();
            Sonarr.EpisodeSearches.Single().Should().Equal(EpisodeTwo.Id);
            FlagStore.All().Single().Block.Should().Be(BlockOutcome.NoRecord);
            Posted(Alice).Content.Should().Contain("The bad copy is removed, and a new one is on its way.")
                .And.Contain("Sonarr had no record of which release the file came from, so nothing was blocked.");
            AdminFeed.Messages[^1].Content.Should().EndWith("Result: searching. Not blocked: Sonarr has no record of the bad copy's release");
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
            AdminFeed.Messages.Should().ContainSingle().Which.Content.Should().Contain("Result: Sonarr found no other copy");
            ChannelFor(Alice).Messages.Count(m => m.Content?.Contains("Severance (2022)") == true).Should().Be(1, "the flag's message is reposted, not added to");
            AuditTrail.Should().Contain(a => a.Action == "episode.flag.result" && a.Detail.Contains(": Sonarr found no other copy"));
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
            AdminFeed.Messages.Should().ContainSingle().Which.Content.Should().Contain("Result: Sonarr couldn't search");
        }

        [Test]
        public async Task a_search_Sonarr_refuses_is_a_failed_search_at_once()
        {
            Sonarr.FailSearches = true;

            await Harness.SendAsync(Flag(Alice));

            Sonarr.DeletedFiles.Should().HaveCount(1, "the bad file still goes");
            FlagStore.All().Single().State.Should().Be(FlagState.SearchFailed);
            Posted(Alice).Content.Should().StartWith(DiscordText.FlagHeader(FlagState.SearchFailed));
            AdminFeed.Messages.Should().ContainSingle().Which.Content.Should().Contain("Result: Sonarr couldn't search");
            ExceptionVerification.ExpectedWarns(1);
        }

        [TestCase(true, "Severance (2022)")]
        [TestCase(false, "Severance (2022) S1E2")]
        public async Task one_that_changed_nothing_is_in_the_feed_too(bool isAway, string title)
        {
            await Mocker.Resolve<Requestarr.Core.Library.ILibraryTitles>().LatestAsync(new[] { SonarrInstance });
            Sonarr.Unreachable = isAway;

            if (!isAway)
            {
                Sonarr.StuckFiles.Add(EpisodeTwo.EpisodeFileId.Value);
            }

            await Harness.SendAsync(Flag(Alice));

            FlagStore.All().Should().BeEmpty();
            AdminFeed.Messages.Single().Content.Should().Be($"**alice** asked to replace **{title}**\nWhy: picture problem\nResult: nothing changed: Sonarr couldn't be reached, or wouldn't delete the file");
            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public async Task a_removed_connection_ends_what_it_was_getting()
        {
            await Harness.SendAsync(Flag(Alice));

            await Flags.EndAllAsync(SonarrInstance);

            FlagStore.All().Single().IsOpen.Should().BeFalse();
            AdminFeed.Messages.Single().Content.Should().EndWith("Result: stopped: Sonarr was removed from Requestarr");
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
            AdminFeed.Messages.Should().ContainSingle().Which.Content.Should().Contain("Result: a new copy is in");
        }

        [Test]
        public async Task whoever_follows_the_show_from_the_feed_hears_a_new_copy_is_in_and_not_who_asked_or_why()
        {
            var request = RequestStore.Insert(new Request { Title = "Severance", Year = 2022, TvdbId = Severance, ContentType = ContentType.Tv, Status = RequestStatus.Available, BackendId = SonarrInstance.Id, ExternalItemId = _series, Seasons = new() { 1 } });
            var followers = Mocker.Resolve<IRequestSubscriberRepository>();
            followers.Insert(new RequestSubscriber { RequestId = request.Id, UserId = UserFor(Alice).Id, FromFeed = true });
            followers.Insert(new RequestSubscriber { RequestId = request.Id, UserId = UserFor(Bob).Id, FromFeed = true });
            await Harness.SendAsync(Flag(Alice, note: "the sound drops out"));
            var bobs = ChannelFor(Bob).Messages.Count;

            Sonarr.NewFile(EpisodeTwo.Id);
            await Flags.CheckAsync();
            await Flags.CheckAsync();

            ChannelFor(Bob).Messages.Count.Should().Be(bobs + 1);
            Latest(Bob).Content.Should().StartWith($"<@{Bob}> {DiscordText.FlagHeader(FlagState.Replaced)}").And.Contain("Severance").And.EndWith("The new version is ready.")
                .And.NotContain("alice").And.NotContain("sound");
            ChannelFor(Alice).Messages.Count(m => m.Content?.Contains(DiscordText.FlagHeader(FlagState.Replaced)) == true).Should().Be(1, "they asked for it, so their own message says it");
        }

        // Another indexer's post of the release that was just blocked, its name written with spaces.
        [Test]
        public async Task the_blocked_release_picked_again_from_another_post_is_taken_out_and_the_search_goes_on()
        {
            GrabbedAndImported();
            await Harness.SendAsync(Flag(Alice));
            Sonarr.Grab(_series, 1, EpisodeTwo.Id, Release.Replace('.', ' '), "again");

            await Flags.CheckAsync();

            Sonarr.MarkedFailed.Should().HaveCount(1, "Sonarr doesn't list the download yet: it would still come in");
            FlagStore.All().Single().State.Should().Be(FlagState.Searching);

            Sonarr.InQueue.Add("again");
            await Flags.CheckAsync();

            Sonarr.BlockedDownloads.Should().Equal("again");
            Sonarr.EpisodeSearches.Should().HaveCount(2).And.OnlyContain(ids => ids.Single() == EpisodeTwo.Id);
            FlagStore.All().Single().State.Should().Be(FlagState.Searching);
            Latest(Alice).Content.Should().NotContain(DiscordText.FlagHeader(FlagState.Downloading), "the same bad copy isn't news");

            Sonarr.Commands[FlagStore.All().Single().SearchCommandId.Value] = new CommandState(true, false);
            await Flags.CheckAsync();

            FlagStore.All().Single().State.Should().Be(FlagState.NotFound, "the post that was taken out counts for nothing");
        }

        [Test]
        public async Task the_blocked_release_already_in_again_is_dropped_like_the_first()
        {
            GrabbedAndImported();
            await Harness.SendAsync(Flag(Alice));
            Sonarr.Grab(_series, 1, EpisodeTwo.Id, Release, "again");
            var grab = Sonarr.History[(_series, 1)][0].Id;
            Sonarr.NewFile(EpisodeTwo.Id);
            var file = EpisodeTwo.EpisodeFileId.Value;

            await Flags.CheckAsync();

            Sonarr.DeletedFiles.Should().HaveCount(2).And.EndWith(file);
            Sonarr.MarkedFailed.Should().HaveCount(2).And.EndWith(grab);
            FlagStore.All().Single().State.Should().Be(FlagState.Searching);

            Sonarr.Grab(_series, 1, EpisodeTwo.Id, "Severance.S01E02.1080p.WEB-DL-OTHER", "def456");
            Sonarr.NewFile(EpisodeTwo.Id);
            await Flags.CheckAsync();

            FlagStore.All().Single().State.Should().Be(FlagState.Replaced);
        }

        // Just imported, the download is still in the queue for a moment; and then the app can't search.
        [Test]
        public async Task the_blocked_release_in_and_still_in_the_queue_loses_its_file_too()
        {
            GrabbedAndImported();
            await Harness.SendAsync(Flag(Alice));
            Sonarr.Grab(_series, 1, EpisodeTwo.Id, Release, "again");
            Sonarr.InQueue.Add("again");
            Sonarr.NewFile(EpisodeTwo.Id);
            var file = EpisodeTwo.EpisodeFileId.Value;
            Sonarr.FailSearches = true;

            await Flags.CheckAsync();

            Sonarr.BlockedDownloads.Should().Equal("again");
            Sonarr.DeletedFiles.Should().HaveCount(2).And.EndWith(file);
            FlagStore.All().Single().State.Should().Be(FlagState.SearchFailed);
            ExceptionVerification.ExpectedWarns(1);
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

            await Harness.SendAsync(Flag(Alice));

            var follows = Mocker.Resolve<IRequestSubscriberRepository>();
            follows.ForRequest(bobs.Id).Select(s => s.UserId).Should().Equal(UserFor(Alice).Id);
            Posted(Alice).Content.Should().EndWith(DiscordText.NowFollowing("Severance (2022)"));
            var unfollow = Posted(Alice).Buttons.Single();
            unfollow.Label.Should().Be(DiscordText.UnfollowLabel);

            var press = await Harness.SendAsync(FakeInteraction.Button(unfollow.CustomId).By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)).OnMessage(PostedId(Alice)));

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
            await Harness.SendAsync(Flag(Alice));

            var record = RequestStore.All().Should().ContainSingle().Subject;
            record.HasRequester.Should().BeFalse();
            record.Status.Should().Be(RequestStatus.Available);
            record.BackendId.Should().Be(SonarrInstance.Id);
            record.ExternalItemId.Should().Be(_series);
            record.TvdbId.Should().Be(Severance);
            record.Seasons.Should().Equal(1);
            Mocker.Resolve<IRequestSubscriberRepository>().ForRequest(record.Id).Select(s => s.UserId).Should().Equal(UserFor(Alice).Id);

            Posted(Alice).Content.Should().EndWith(DiscordText.NowFollowing("Severance (2022)"));
            Posted(Alice).Buttons.Single().Label.Should().Be(DiscordText.UnfollowLabel);
            Mocker.Resolve<IAdminCards>().CardFor(record).Embeds.Single().Description.Should().Contain(DiscordText.NotRequested).And.Contain("Season 1 in the library");
            Feed.Messages.Should().BeEmpty("nobody asked for it");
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
        public async Task other_asks_what_is_wrong_before_replacing()
        {
            var form = (await Harness.SendAsync(Flag(Alice, "other"))).Responder.LastModal;
            form.Title.Should().Be(DiscordText.ReplaceNoteTitle);
            form.Fields.Single().CustomId.Should().Be(ReplaceRoutes.NoteField);
            Sonarr.DeletedFiles.Should().BeEmpty();

            (await Harness.SendAsync(Flag(Alice, "other", "   "))).LastReply.Content.Should().Be(DiscordText.ReplaceNoteNeeded, "a form can't answer a form");
            Sonarr.DeletedFiles.Should().BeEmpty();

            await Harness.SendAsync(Flag(Alice, "other", "the subtitles are burned in"));
            Posted(Alice).Content.Should().Contain("(Other: the subtitles are burned in)");
        }

        [Test]
        public async Task a_reason_the_menu_never_had_replaces_nothing()
        {
            (await Harness.SendAsync(Flag(Alice, "bogus"))).LastReply.Content.Should().Be(DiscordText.ReplacePickFirst);
            Sonarr.DeletedFiles.Should().BeEmpty();
        }

        [Test]
        public async Task an_episode_without_a_file_is_refused()
        {
            Sonarr.Season(_series, 2, aired: 2, withFiles: 0);

            var run = await Harness.SendAsync(Flag(Alice, episode: 1, season: 2));

            run.LastReply.Content.Should().Be(DiscordText.FlagEpisodeNotFound);
            Sonarr.DeletedFiles.Should().BeEmpty();
        }

        [Test]
        public async Task the_title_is_suggested_and_the_card_asks_the_season_then_the_episode_then_the_reason()
        {
            Sonarr.Season(_series, 2, aired: 2, withFiles: 0);
            var show = $"{SonarrInstance.Id}:{_series}";
            FakeInteraction Mine(FakeInteraction interaction) => interaction.By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice));

            var suggested = await Harness.SendAsync(Mine(FakeInteraction.Autocomplete(ReplaceRoutes.Command, "title", "sever")));
            suggested.Responder.Suggestions.Should().Equal(new InteractionChoice("Severance (2022) · show", show));

            var card = (await Harness.SendAsync(Mine(FakeInteraction.SlashCommand(ReplaceRoutes.Command).WithOption("title", show)))).LastReply;
            card.Ephemeral.Should().BeTrue("only the member sees the card");
            card.Content.Should().Be(DiscordText.ReplaceCardText("Severance (2022) · show"));
            card.SelectMenu.Options.Select(o => o.Label).Should().Equal("Season 1");
            card.MoreMenus.Single().Options.Select(o => o.Label).Should().Equal(Reasons);
            card.Buttons.Select(b => b.Label).Should().Equal(DiscordText.ReplaceLabel, DiscordText.CancelLabel);

            var season = (await Harness.SendAsync(Mine(FakeInteraction.SelectMenu(card.SelectMenu.CustomId, "1")))).LastReply;
            season.MoreMenus[0].Options.Select(o => o.Label).Should().Equal("Episode 1: Chapter 1", "Episode 2: Chapter 2", "Episode 3: Chapter 3");

            var tooSoon = await Harness.SendAsync(Mine(FakeInteraction.Button(season.Buttons[0].CustomId)));
            tooSoon.LastReply.Content.Should().Be(DiscordText.ReplacePickFirst);

            var episode = (await Harness.SendAsync(Mine(FakeInteraction.SelectMenu(season.MoreMenus[0].CustomId, "2")))).LastReply;
            var reason = (await Harness.SendAsync(Mine(FakeInteraction.SelectMenu(episode.MoreMenus[1].CustomId, "picture")))).LastReply;
            await Harness.SendAsync(Mine(FakeInteraction.Button(reason.Buttons[0].CustomId)));

            Sonarr.EpisodeSearches.Single().Should().Equal(EpisodeTwo.Id);
            Posted(Alice).Content.Should().Contain("Replacing Severance (2022) S1E2 (Picture problem).");
        }

        [Test]
        public async Task cancel_closes_the_card()
        {
            var run = await Harness.SendAsync(FakeInteraction.Button(ReplaceRoutes.Cancel).By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)));

            run.Responder.OriginalDeleted.Should().BeTrue();
            Sonarr.DeletedFiles.Should().BeEmpty();
        }

        private static readonly string[] Reasons = { DiscordText.ReasonWrongVersionChoice, DiscordText.ReasonPictureChoice, DiscordText.ReasonAudioChoice, DiscordText.ReasonOtherChoice };
    }
}
