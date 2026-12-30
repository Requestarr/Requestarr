using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Help;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.MediaServers
{
    // With another media server than Plex connected, what's for any server says that one's name.
    [TestFixture]
    public class AnotherMediaServerFixture : DiscordScenario
    {
        private const string Another = "Jellyfin";

        [SetUp]
        public async Task ConnectAnother()
        {
            ConnectedMediaServers.Servers.Add(MediaServerProvider.Jellyfin);
            await AddUser(Alice);
        }

        [Test]
        public async Task a_member_links_and_an_admin_answers_on_the_connected_server()
        {
            var link = PanelIn(ChannelFor(Alice)).Buttons.Single(b => b.CustomId == PanelRoutes.LinkAccount);
            link.Label.Should().Be($"Link {Another}");
            ChannelFor(Alice).Messages[0].Content.Should().Contain($"No {Another} access yet? Press Link {Another} below").And.NotContain("Plex");

            var form = (await Harness.SendAsync(PanelButton(Alice, PanelRoutes.LinkAccount))).Responder.LastModal;
            form.Title.Should().Be($"Link your {Another} account");
            form.Fields.Single().Label.Should().Be($"Your {Another} username or email");

            await Harness.SendAsync(FakeInteraction.ModalSubmit(PanelRoutes.LinkAccountForm).WithField(PanelRoutes.UsernameField, "alice").By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ulong.Parse(UserFor(Alice).PrivateChannelId)));
            Discord.Channels[AdminChannel].Messages.Last().Content.Should().Contain(Another).And.NotContain("Plex");

            var card = (await Harness.SendAsync(AsAdmin(FakeInteraction.SlashCommand("admin requests")))).LastReply;
            card.Buttons.Select(b => b.Label).Should().Contain($"Approve {Another} link").And.Contain($"Deny {Another} link");
        }

        [Test]
        public void help_and_the_checks_messages_name_no_other_server()
        {
            var viewer = new HelpViewer(ContentTypes.Requestable, false, MediaServer: Another);
            var linking = HelpCatalog.UserTopics.Concat(HelpCatalog.AdminTopics).Where(t => t.Key is "plex" or "mediaserver").Select(t => HelpCatalog.Body(t, viewer)).ToList();

            linking.Should().HaveCount(2).And.OnlyContain(b => b.Contains($"Link {Another}") && !b.Contains("Plex"));
            MediaServerProblemText.Summary(1, 2).Content.Should().Be("**Library repair:** fixed 1 title. 2 more need a look.");
            MediaServerText.AlreadyConnected(Another).Should().StartWith($"{Another} is already connected");
        }
    }
}
