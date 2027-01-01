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
using Requestarr.Core.Backends;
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

        // A new start of Requestarr, which remembers nothing of what the last one posted.
        private void Restart() => Mocker.NewWelcome().HandleAsync(new DiscordReadyEvent());

        private ulong WelcomeIdOf(ulong member) => ulong.Parse(UserFor(member).WelcomeMessageId);

        private InteractionReply WelcomeOf(ulong member) =>
            ChannelFor(member).Messages[ChannelFor(member).MessageIds.IndexOf(WelcomeIdOf(member))];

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
                $"Welcome, <@{Alice}>! This is your private request channel. Only you and the admins can see it.\n\n" +
                "**Make your first request**\n" +
                "1. Type `/request` and pick movie or TV.\n" +
                "2. Type a title, send it, and pick it from the results.\n" +
                "3. Press **Request**, or pick the seasons you want. You're told here when it's ready.\n\n" +
                "**Fix something in the library**\n" +
                "- `/replace`\n  Bad picture, bad sound or the wrong version.\n" +
                "- `/upgrade`\n  Get a better-quality copy.\n\n" +
                "**Need help?**\n" +
                "Type `/help`. It lists every command, and has step-by-step guides for everything you can do here.\n\n" +
                "**See what's being added**\n" +
                $"Open <#{Config.MemberFeedChannelId}>, and press **Follow** on a title to hear about it.");
            WelcomeOf(Alice).Buttons.Should().BeEmpty();
            ChannelFor(Alice).MessageIds.First().ToString().Should().Be(UserFor(Alice).WelcomeMessageId);
        }

        [Test]
        public async Task commands_are_mentions_people_can_click_once_the_bot_knows_them()
        {
            _oldRequests = 3;
            CommandMentions.Learn(new[] { ("request", 11UL), ("history", 12UL), ("replace", 13UL), ("upgrade", 15UL), ("help", 14UL) });
            await Welcomes.EnsureAsync(UserFor(Alice).Id);

            WelcomeOf(Alice).Content.Should().Contain("Type </request:11> and pick").And.Contain("- </history:12>\n  Post what you asked for with the old request bot.").And.Contain("</replace:13>").And.Contain("</upgrade:15>").And.Contain("</help:14>");
        }

        [Test]
        public void the_subtitles_line_comes_and_goes_with_the_connection_in_the_same_message()
        {
            var id = UserFor(Alice).WelcomeMessageId;

            ConnectedSubtitles.IsConnected = true;
            Welcomes.HandleAsync(new DiscordCommandsChangedEvent());
            WelcomeOf(Alice).Content.Should().Contain("- `/upgrade`\n  Get a better-quality copy.\n- `/subtitles`\n  Get subtitles in any language.\n\n**Need help?**");

            ConnectedSubtitles.IsConnected = false;
            Welcomes.HandleAsync(new DiscordCommandsChangedEvent());
            WelcomeOf(Alice).Content.Should().NotContain("/subtitles");
            UserFor(Alice).WelcomeMessageId.Should().Be(id);
        }

        [Test]
        public void the_request_line_names_only_what_they_can_request()
        {
            Text(ContentType.Movie, ContentType.Tv, ContentType.Music).Should().Contain("pick movie, TV or music.\n2. Type a title or an artist's name, send it, and pick it from the results.\n3. Press **Request**, or pick the seasons or albums you want. You're told");
            Text(ContentType.Movie).Should().Contain("pick movie.\n2. Type a title, send it, and pick it from the results.\n3. Press **Request**. You're told");
            Text(ContentType.Movie, ContentType.Music).Should().Contain("pick movie or music.\n").And.Contain("or pick the albums you want.");
            Text(ContentType.Tv).Should().Contain("pick TV.\n").And.Contain("3. Pick the seasons you want. You're told");
            Text(ContentType.Music).Should().Contain("pick music.\n2. Type an artist's name, send it").And.Contain("3. Pick the albums you want. You're told");
            Text().Should().NotContain("/request").And.NotContain("Fix something").And.Contain("**Need help?**");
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
            const string plexPart = "**No Plex access yet?**\nPress **Link Plex** below and enter your Plex username or email. An admin will approve it.";

            ConnectedMediaServers.Servers.Add(MediaServerProvider.Plex);
            Welcomes.HandleAsync(new ProviderAddedEvent<IMediaServer>(null));

            WelcomeOf(Alice).Content.Should().EndWith("\n\n" + plexPart).And.Contain("- `/repair`\n  Missing or wrong in Plex.\n- `/upgrade`");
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

            WelcomeOf(Alice).Content.Should().EndWith("\n\nNew bot, same requests. This server switched to a new request bot. Your 3 requests from the old one are saved, and you can see them here as cards if you want them.\n- `/history`\n  Post what you asked for with the old request bot.");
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
            Restart();

            ChannelFor(Alice).Edited.Should().BeEmpty("an edit would mark it edited for nothing");
        }

        [Test]
        public void a_new_members_welcome_is_pinned()
        {
            ChannelFor(Alice).Pinned.Should().Equal(WelcomeIdOf(Alice));
        }

        [Test]
        public async Task a_start_pins_an_unpinned_welcome_where_it_is_however_far_up()
        {
            var welcome = WelcomeIdOf(Alice);
            ChannelFor(Alice).Pinned.Clear();

            for (var i = 0; i < PanelService.PanelScan; i++)
            {
                await Discord.SendMessageAsync(ChannelOf(Alice), new InteractionReply { Content = $"Update {i}" });
            }

            var posts = ChannelFor(Alice).Messages.Count;

            Restart();

            ChannelFor(Alice).Pinned.Should().Equal(welcome);
            ChannelFor(Alice).Messages.Should().HaveCount(posts, "it's pinned where it is, never posted again");
        }

        [Test]
        public void a_welcome_posted_again_after_someone_deleted_it_is_pinned()
        {
            var first = WelcomeIdOf(Alice);
            Discord.DeleteMessage(ChannelOf(Alice), first);

            Restart();

            ChannelFor(Alice).Pinned.Should().Equal(WelcomeIdOf(Alice)).And.NotContain(first);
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

        // Off when it was added, so nothing says TV; it answers for the first time later.
        [Test]
        public async Task an_app_that_connects_for_the_first_time_shows_in_the_welcome_that_is_there()
        {
            var id = UserFor(Alice).WelcomeMessageId;
            var backends = Mocker.Resolve<IBackendRepository>();
            var sonarr = backends.All().First(b => b.Implementation == BackendImplementations.Sonarr);
            sonarr.FirstConnected = null;
            backends.Update(sonarr);
            Welcomes.HandleAsync(new DiscordReadyEvent());
            WelcomeOf(Alice).Content.Should().Contain("pick movie.\n");

            await Mocker.Resolve<IConnectionMonitor>().CheckAsync(sonarr);
            Welcomes.HandleAsync(new InstanceFirstConnectedEvent());

            WelcomeOf(Alice).Content.Should().Contain("pick movie or TV.\n");
            UserFor(Alice).WelcomeMessageId.Should().Be(id);
        }

        [Test]
        public void a_settings_save_that_changes_nothing_they_can_request_leaves_discord_alone()
        {
            Welcomes.HandleAsync(new DiscordReadyEvent());
            _oldRequests = 2;

            Welcomes.HandleAsync(new BackendsCheckedEvent());

            WelcomeOf(Alice).Buttons.Should().BeEmpty("the connections are checked on every save, and nobody's welcome is read again for it");
        }

        private FakeInteraction BringOver(ulong member, ulong by) =>
            FakeInteraction.Button($"{MemberWelcomeRoutes.BringOver}:{UserFor(member).Id}").By(by).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(member));

        private static string Text(params ContentType[] types) =>
            WelcomeText.Member(new MemberWelcomeParts("1", types, null, 0));
    }
}
