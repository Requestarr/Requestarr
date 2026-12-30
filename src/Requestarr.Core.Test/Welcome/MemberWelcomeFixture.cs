using System;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Events;
using NzbDrone.Core.ThingiProvider.Events;
using Requestarr.Core.Announcements;
using Requestarr.Core.Audit;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Imports;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Welcome
{
    // The welcome at the top of a member's channel: the approved wording, each line only when they can use it, kept
    // current in place, and the old requests they can bring over as cards, once.
    [TestFixture]
    public class MemberWelcomeFixture : RequestCardScenario
    {
        private int _oldRequests;

        private MemberWelcome Welcomes => (MemberWelcome)Mocker.Resolve<IMemberWelcome>();

        private InteractionReply WelcomeOf(ulong member) =>
            ChannelFor(member).Messages[ChannelFor(member).MessageIds.IndexOf(ulong.Parse(UserFor(member).WelcomeMessageId))];

        [SetUp]
        public void OldRequests()
        {
            _oldRequests = 0;
            var history = Mocker.GetMock<IHistoryPosting>();
            history.Setup(h => h.NotInChannel(It.IsAny<int>())).Returns((int userId) => userId == UserFor(Alice).Id ? _oldRequests : 0);
            history.Setup(h => h.PostMember(It.IsAny<int>(), It.IsAny<Actor>())).Returns(() =>
            {
                _oldRequests = 0;
                return ServiceResult.Ok(DiscordText.HistoryQueued(3, false));
            });
        }

        [TearDown]
        public void ForgetCommands() => CommandMentions.Learn(Array.Empty<(string, ulong)>());

        [Test]
        public void a_new_members_channel_opens_with_the_approved_welcome()
        {
            WelcomeOf(Alice).Content.Should().Be(
                $"Welcome, <@{Alice}>! This is your private request channel.\n\n" +
                "`/request` ask for a movie or show\n" +
                "`/replace` swap out a broken episode, movie or song\n" +
                "`/upgrade` get a better-quality copy\n" +
                "`/help` everything else\n\n" +
                $"See what's being added in <#{Config.MemberFeedChannelId}>, and press **Follow** to hear when it's ready.");
            WelcomeOf(Alice).Buttons.Should().BeEmpty();
            ChannelFor(Alice).MessageIds.First().ToString().Should().Be(UserFor(Alice).WelcomeMessageId);
        }

        [Test]
        public async Task commands_are_mentions_people_can_click_once_the_bot_knows_them()
        {
            _oldRequests = 3;
            CommandMentions.Learn(new[] { ("request", 11UL), ("history", 12UL), ("replace", 13UL), ("upgrade", 15UL), ("help", 14UL) });
            await Welcomes.EnsureAsync(UserFor(Alice).Id);

            WelcomeOf(Alice).Content.Should().Contain("</request:11> ask for").And.Contain("</history:12> post what you asked for with the old request bot").And.Contain("</replace:13>").And.Contain("</upgrade:15>").And.Contain("</help:14>");
        }

        [Test]
        public void the_subtitles_line_comes_and_goes_with_the_connection_in_the_same_message()
        {
            var id = UserFor(Alice).WelcomeMessageId;

            ConnectedSubtitles.IsConnected = true;
            Welcomes.HandleAsync(new DiscordCommandsChangedEvent());
            WelcomeOf(Alice).Content.Should().Contain("`/upgrade` get a better-quality copy\n`/subtitles` get subtitles in any language\n`/help`");

            ConnectedSubtitles.IsConnected = false;
            Welcomes.HandleAsync(new DiscordCommandsChangedEvent());
            WelcomeOf(Alice).Content.Should().NotContain("/subtitles");
            UserFor(Alice).WelcomeMessageId.Should().Be(id);
        }

        [Test]
        public void the_request_line_names_only_what_they_can_request()
        {
            Text(ContentType.Movie, ContentType.Tv, ContentType.Music).Should().Contain(" ask for a movie, show or music\n");
            Text(ContentType.Movie, ContentType.Music).Should().Contain(" ask for a movie or music\n");
            Text(ContentType.Tv).Should().Contain(" ask for a show\n");
            Text(ContentType.Music).Should().Contain(" ask for music\n");
            Text().Should().NotContain("/request");
        }

        [Test]
        public async Task without_any_access_there_are_no_replace_or_upgrade_lines_and_the_same_message_changes()
        {
            var id = UserFor(Alice).WelcomeMessageId;
            await SetAccess(Alice, "tv", "off");
            await SetAccess(Alice, "movie", "off");
            Welcomes.HandleAsync(new ModelEvent<UserMediaAccess>(new UserMediaAccess { UserId = UserFor(Alice).Id }, ModelAction.Updated));

            WelcomeOf(Alice).Content.Should().NotContain("/replace").And.NotContain("/upgrade");
            UserFor(Alice).WelcomeMessageId.Should().Be(id);
            ChannelFor(Alice).Messages.Should().HaveCount(2);
        }

        [Test]
        public void the_plex_part_comes_with_a_connected_server_and_goes_once_they_are_linked()
        {
            var id = UserFor(Alice).WelcomeMessageId;
            const string plexPart = "No Plex access yet? Press Link Plex below and enter your Plex username or email. An admin will approve it.";

            ConnectedMediaServers.Servers.Add(MediaServerProvider.Plex);
            Welcomes.HandleAsync(new ProviderAddedEvent<IMediaServer>(null));

            WelcomeOf(Alice).Content.Should().EndWith("\n\n" + plexPart).And.Contain("`/repair` fix a title that's missing or wrong in Plex");
            PanelIn(ChannelFor(Alice)).Buttons.Select(b => b.Label).Should().Contain(DiscordText.PanelLink("Plex"), "the panel follows a server connected too");

            Mocker.Resolve<IMediaServerAccountRepository>().Insert(new MediaServerAccount { UserId = UserFor(Alice).Id, Provider = MediaServerProvider.Plex, Username = "alice", Added = DateTime.UtcNow });
            Welcomes.HandleAsync(new MediaServerLinkedEvent(UserFor(Alice).Id));

            WelcomeOf(Alice).Content.Should().NotContain("Plex access");
            UserFor(Alice).WelcomeMessageId.Should().Be(id, "edited in place, never posted again");
        }

        [Test]
        public void with_no_media_server_connected_there_is_no_plex_part()
        {
            ConnectedMediaServers.Servers.Add(MediaServerProvider.Plex);
            Welcomes.HandleAsync(new ProviderAddedEvent<IMediaServer>(null));
            ConnectedMediaServers.Servers.Clear();
            Welcomes.HandleAsync(new ProviderDeletedEvent<IMediaServer>(1));

            WelcomeOf(Alice).Content.Should().NotContain("Plex");
            PanelIn(ChannelFor(Alice)).Buttons.Select(b => b.Label).Should().NotContain(DiscordText.PanelLink("Plex"));
        }

        [Test]
        public async Task old_requests_bring_a_note_and_a_button_that_posts_them_once_then_both_go()
        {
            _oldRequests = 3;
            await Welcomes.EnsureAsync(UserFor(Alice).Id);

            WelcomeOf(Alice).Content.Should().EndWith("\n\nNew bot, same requests. This server switched to a new request bot. Your 3 requests from the old one are saved, and you can see them here as cards if you want them.");
            WelcomeOf(Alice).Buttons.Should().ContainSingle().Which.Label.Should().Be("Bring over my old requests (3)");

            var run = await Harness.SendAsync(BringOver(Alice, by: Alice));

            run.LastReply.Content.Should().Be(DiscordText.HistoryQueued(3, false));
            Mocker.GetMock<IHistoryPosting>().Verify(h => h.PostMember(UserFor(Alice).Id, It.IsAny<Actor>()), Times.Once());
            WelcomeOf(Alice).Content.Should().NotContain("New bot");
            WelcomeOf(Alice).Buttons.Should().BeEmpty();
        }

        [Test]
        public async Task only_the_member_or_an_admin_can_bring_them_over()
        {
            _oldRequests = 3;
            await Welcomes.EnsureAsync(UserFor(Alice).Id);

            (await Harness.SendAsync(BringOver(Alice, by: Bob))).LastReply.Content.Should().Be(DiscordText.NotYourOldRequests);
            Mocker.GetMock<IHistoryPosting>().Verify(h => h.PostMember(It.IsAny<int>(), It.IsAny<Actor>()), Times.Never());

            await Harness.SendAsync(BringOver(Alice, by: FakeDiscordGuild.Owner));
            Mocker.GetMock<IHistoryPosting>().Verify(h => h.PostMember(UserFor(Alice).Id, It.IsAny<Actor>()), Times.Once());
        }

        [Test]
        public void a_member_whose_old_requests_are_all_in_their_channel_sees_neither()
        {
            WelcomeOf(Alice).Content.Should().NotContain("New bot");
            WelcomeOf(Alice).Buttons.Should().BeEmpty();
        }

        [Test]
        public void existing_channels_get_one_welcome_at_the_next_start_quietly_and_never_a_second()
        {
            var user = UserFor(Alice);
            Discord.DeleteMessageAsync(ChannelOf(Alice), ulong.Parse(user.WelcomeMessageId)).GetAwaiter().GetResult();
            user.WelcomeMessageId = null;
            Mocker.Resolve<IRequestarrUserRepository>().SetFields(user, u => u.WelcomeMessageId);

            Welcomes.HandleAsync(new DiscordReadyEvent());
            Welcomes.HandleAsync(new DiscordReadyEvent());

            ChannelFor(Alice).Messages.Count(m => m.Content.StartsWith("Welcome, ")).Should().Be(1);
            WelcomeOf(Alice).Quiet.Should().BeTrue("nobody is pinged for a welcome added to a channel they've had for a while");
        }

        [Test]
        public void a_welcome_whose_saved_id_is_lost_is_found_again_and_never_posted_twice()
        {
            var user = UserFor(Alice);
            var first = user.WelcomeMessageId;
            user.WelcomeMessageId = null;
            Mocker.Resolve<IRequestarrUserRepository>().SetFields(user, u => u.WelcomeMessageId);

            Welcomes.HandleAsync(new DiscordReadyEvent());

            ChannelFor(Alice).Messages.Count(m => m.Content.StartsWith("Welcome, ")).Should().Be(1);
            UserFor(Alice).WelcomeMessageId.Should().Be(first);
        }

        [Test]
        public void a_start_with_nothing_changed_leaves_every_welcome_unedited()
        {
            var fresh = Mocker.Resolve<MemberWelcome>();

            fresh.HandleAsync(new DiscordReadyEvent());

            ChannelFor(Alice).Edited.Should().BeEmpty("an edit would mark it edited for nothing");
        }

        [Test]
        public void a_change_before_the_welcome_is_posted_posts_none()
        {
            var user = UserFor(Alice);
            Discord.DeleteMessageAsync(ChannelOf(Alice), ulong.Parse(user.WelcomeMessageId)).GetAwaiter().GetResult();

            Welcomes.HandleAsync(new ModelEvent<UserMediaAccess>(new UserMediaAccess { UserId = user.Id }, ModelAction.Updated));
            Welcomes.HandleAsync(new MediaServerLinkedEvent(user.Id));

            ChannelFor(Alice).Messages.Should().NotContain(m => m.Content.StartsWith("Welcome, "), "only onboarding, which pings them, and the start post one");
        }

        [Test]
        public void old_requests_queued_or_cancelled_another_way_update_the_note()
        {
            _oldRequests = 2;
            Welcomes.HandleAsync(new ImportedHistoryChangedEvent(new[] { ChannelOf(Alice).ToString() }));
            WelcomeOf(Alice).Buttons.Should().ContainSingle().Which.Label.Should().Be("Bring over my old requests (2)");

            _oldRequests = 0;
            Welcomes.HandleAsync(new ImportedHistoryChangedEvent(null));
            WelcomeOf(Alice).Content.Should().NotContain("New bot");
            WelcomeOf(Alice).Buttons.Should().BeEmpty();
        }

        private FakeInteraction BringOver(ulong member, ulong by) =>
            FakeInteraction.Button($"{MemberWelcomeRoutes.BringOver}:{UserFor(member).Id}").By(by).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(member));

        private static string Text(params ContentType[] types) =>
            DiscordText.MemberWelcome(new DiscordText.MemberWelcomeParts("1", types, null, 0));
    }
}
