using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Access;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Help;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Welcome
{
    // Media server access from Discord. It's asked for from a member's own channel, never the welcome channel: Link Plex
    // on their panel (with its help topic) shows only while a Plex server is connected. Requests from when the welcome
    // channel took them are answered as they were.
    [TestFixture]
    public class MediaServerAccessFixture : WelcomeScenario
    {
        private InteractionReply WelcomeMessage => PanelIn(Discord.Channels[WelcomeChannel]);

        private async Task<string[]> HelpTopics(ulong member)
        {
            var run = await Harness.SendAsync(FakeInteraction.Button(PanelRoutes.Help).By(member).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(member)));
            return run.LastReply.Cards.Single().Menu.Options.Select(o => o.Value).ToArray();
        }

        [Test]
        public async Task the_welcome_message_and_its_form_never_offer_a_media_server()
        {
            ConnectedMediaServers.Servers.Add(MediaServerProvider.Plex);
            await Mocker.Resolve<IPanelService>().EnsureWelcomeAsync();

            WelcomeMessage.Cards.Single().Buttons.Select(b => b.CustomId).Should().Equal(WelcomeRoutes.Request);
            WelcomeMessage.Cards.Single().Text.Should().NotContain("Plex");
            (await Press(Carol)).LastReply.SelectMenu.Options.Select(o => o.Value).Should().Equal("movie", "tv");
        }

        [Test]
        public async Task the_earlier_media_server_button_and_form_say_where_to_ask_now()
        {
            (await Press(Carol, "welcome-media:plex")).LastReply.Content.Should().Be("You ask for that from your own channel now. New here? Press **Request access** first.");

            var form = await Harness.SendAsync(FakeInteraction.ModalSubmit("welcome-media-form:plex").WithField("username", "carol_plex").By(Carol, "carol").InGuild(FakeDiscordGuild.Guild).InChannel(WelcomeChannel));
            form.LastReply.Content.Should().Be(DiscordText.MediaAccessAfterApproval);
            Mocker.Resolve<IMediaServerAccessRequestRepository>().All().Should().BeEmpty();
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task link_plex_and_its_help_topic_show_only_while_a_plex_server_is_connected(bool connected)
        {
            if (connected)
            {
                ConnectedMediaServers.Servers.Add(MediaServerProvider.Plex);
            }

            await AddUser(Alice);

            PanelIn(ChannelFor(Alice)).Buttons.Select(b => b.CustomId).Contains(PanelRoutes.LinkAccount).Should().Be(connected);
            (await HelpTopics(Alice)).Contains("watch").Should().Be(connected);
        }

        [Test]
        public void the_admin_help_says_when_media_server_buttons_show()
        {
            var mediaserver = HelpCatalog.AdminTopics.Single(t => t.Key == "mediaserver").Intro(new HelpViewer());

            mediaserver.Should().Contain("only show for a media server you've connected").And.Contain("changes or unlinks it");
        }

        // From the button to a linked account: let in, then Link Plex in the channel they got.
        [Test]
        public async Task someone_new_asks_for_the_media_server_from_their_own_channel_once_theyre_in()
        {
            ConnectedMediaServers.Servers.Add(MediaServerProvider.Plex);
            await AskForAccess(Carol, null);
            await Approve(LastRequest.Id, ("movie", "auto"));

            ChannelFor(Carol).Messages.First(m => m.Content.StartsWith("Welcome, ")).Content.Should().Contain("No Plex access yet? Press Link Plex below");
            PanelIn(ChannelFor(Carol)).Buttons.Select(b => b.CustomId).Should().Contain(PanelRoutes.LinkAccount);

            var sent = await Harness.SendAsync(FakeInteraction.ModalSubmit(PanelRoutes.LinkAccountForm).WithField(PanelRoutes.UsernameField, "carol_plex").By(Carol, "carol").InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Carol)));

            sent.LastReply.Content.Should().Be(DiscordText.AccessRequestSent(MediaServerProvider.Plex));
            Mocker.Resolve<IMediaServerAccessRequestRepository>().GetPendingForUser(UserFor(Carol).Id).Single().Username.Should().Be("carol_plex");
        }

        // Asked for before the update, on its own: a record without a channel, and its card with the admins.
        [Test]
        public async Task a_media_server_request_already_waiting_is_answered_as_before()
        {
            ConnectedMediaServers.Servers.Add(MediaServerProvider.Plex);
            var users = Mocker.Resolve<IUserManagementService>();
            await users.RequestMediaServerAccessAsync(users.EnsureAdminUser(Carol, "carol", "carol"), Carol, MediaServerProvider.Plex, "carol_plex");

            await Harness.SendAsync(AsAdmin(FakeInteraction.Button("msreq-approve:1")));

            Mocker.Resolve<IMediaServerAccountRepository>().Find(UserFor(Carol).Id, MediaServerProvider.Plex).Username.Should().Be("carol_plex");
            UserFor(Carol).PrivateChannelId.Should().BeNull();
        }

        [Test]
        public async Task a_media_server_asked_for_with_requestarr_before_the_update_still_follows_the_approval()
        {
            ConnectedMediaServers.Servers.Add(MediaServerProvider.Plex);
            await AskForAccess(Carol, null, "movie");
            var waiting = LastRequest;
            (waiting.MediaProvider, waiting.MediaUsername) = (MediaServerProvider.Plex, "carol_plex");
            Mocker.Resolve<IAccessRequestRepository>().Update(waiting);

            await Access.ChangeAsync(waiting.Id, Carol, new[] { ContentType.Tv }, "hello");
            await Approve(waiting.Id);

            Mocker.Resolve<IMediaServerAccessRequestRepository>().GetPendingForUser(UserFor(Carol).Id).Single().Username.Should().Be("carol_plex");
        }
    }
}
