using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Test.Discord.Harness;

namespace Requestarr.Core.Test.Welcome
{
    // The panel in a member's private channel: below their welcome, showing their real access and buttons, with no how-to
    // text (the welcome above it has that).
    [TestFixture]
    public class MemberPanelFixture : RequestCardScenario
    {
        private string Panel => PanelIn(ChannelFor(Alice)).Content;

        [Test]
        public void the_channel_holds_the_welcome_then_the_one_panel()
        {
            ChannelFor(Alice).MessageIds.Select(id => id.ToString()).Should().Equal(UserFor(Alice).WelcomeMessageId, UserFor(Alice).PanelMessageId);
            Panel.Should().Contain("You can request: Movies (needs approval), TV (needs approval).");
        }

        [Test]
        public async Task the_access_list_follows_real_access_and_never_lists_music_yet()
        {
            await SetAccess(Alice, "music", "auto");
            Panel.Should().NotContain("Music");

            await SetAccess(Alice, "tv", "off");
            Panel.Should().Contain("You can request: Movies (needs approval).");

            await SetAccess(Alice, "movie", "auto");
            Panel.Should().Contain("You can request: Movies (auto-approve).");

            await SetAccess(Alice, "movie", "off");
            Panel.Should().Contain(DiscordText.NothingToRequest);
            ChannelFor(Alice).Messages.Should().HaveCount(2, "the welcome and the panel, each edited in place");
        }

        [Test]
        public async Task the_panel_holds_no_how_to_instructions()
        {
            await Mocker.Resolve<IPanelService>().EnsureAllAsync();

            Panel.Should().NotContain("/request").And.NotContain("tmdb:").And.NotContain("tvdb:");
            PanelIn(Discord.Channels[AdminChannel]).Content.Should().NotContain("/admin");
        }

        [Test]
        public async Task both_panels_have_a_help_button()
        {
            await Mocker.Resolve<IPanelService>().EnsureAllAsync();

            PanelIn(ChannelFor(Alice)).Buttons.Select(b => b.CustomId).Should().Contain(PanelRoutes.Help);
            PanelIn(Discord.Channels[AdminChannel]).Buttons.Select(b => b.CustomId).Should().Contain(PanelRoutes.AdminHelp);
        }

        [Test]
        public async Task existing_channels_get_the_new_panel_in_place_on_start()
        {
            var id = ulong.Parse(UserFor(Alice).PanelMessageId);
            await Discord.EditMessageAsync(ChannelOf(Alice), id, new InteractionReply { Content = "old panel with Type `/request` instructions" });

            await Mocker.Resolve<IPanelService>().EnsureAllAsync();

            ChannelFor(Alice).Messages.Should().HaveCount(2, "the welcome and the panel");
            Panel.Should().NotContain("/request").And.Contain("You can request");
        }
    }
}
