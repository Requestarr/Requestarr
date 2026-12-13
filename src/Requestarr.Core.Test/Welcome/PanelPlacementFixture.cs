using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Welcome
{
    // Every panel is the newest message in its channel. When the bot posts something else there, the panel is posted
    // again below it (quietly: no ping, no notification) and the old one removed. Panels aren't pinned.
    [TestFixture]
    public class PanelPlacementFixture : WelcomeScenario
    {
        private IPanelService Panels => Mocker.Resolve<IPanelService>();

        [Test]
        public async Task the_admin_panel_moves_below_a_new_post()
        {
            var before = ulong.Parse(Config.AdminPanelMessageId);
            var alert = await Discord.SendMessageAsync(AdminChannel, new InteractionReply { Content = "an approval card" });

            await Panels.KeepLastAsync(AdminChannel);

            AdminRoom.MessageIds.Should().NotContain(before, "the old panel is removed");
            AdminRoom.MessageIds.Last().ToString().Should().Be(Config.AdminPanelMessageId);
            AdminRoom.MessageIds.Should().Contain(alert);
            PanelsIn(AdminRoom, PanelRoutes.AdminQueue).Should().Be(1);
            AdminRoom.Messages.Last().Quiet.Should().BeTrue("a moved panel pings and notifies nobody");
            AdminRoom.Pinned.Should().BeEmpty();
        }

        [Test]
        public async Task a_members_panel_moves_below_a_request_message()
        {
            await AddUser(Alice);
            await Discord.SendMessageAsync(ChannelOf(Alice), new InteractionReply { Content = "Dune (2021) is ready to watch" });

            await Panels.KeepLastAsync(ChannelOf(Alice));

            ChannelFor(Alice).MessageIds.Last().ToString().Should().Be(UserFor(Alice).PanelMessageId);
            ChannelFor(Alice).Messages[1].Content.Should().Be("Dune (2021) is ready to watch");
            ChannelFor(Alice).MessageIds[0].ToString().Should().Be(UserFor(Alice).WelcomeMessageId, "the welcome stays first");
            PanelsIn(ChannelFor(Alice), PanelRoutes.MyRequests).Should().Be(1);
        }

        [Test]
        public async Task the_welcome_and_blocked_messages_stay_last_too()
        {
            await Discord.SendMessageAsync(WelcomeChannel, new InteractionReply { Content = "something" });
            await Discord.SendMessageAsync(BlockedChannel, new InteractionReply { Content = "something" });

            await Panels.KeepLastAsync(WelcomeChannel);
            await Panels.KeepLastAsync(BlockedChannel);

            Discord.Channels[WelcomeChannel].MessageIds.Last().ToString().Should().Be(Config.WelcomeMessageId);
            Discord.Channels[BlockedChannel].MessageIds.Last().ToString().Should().Be(Config.BlockedMessageId);
        }

        [Test]
        public async Task moving_a_panel_edits_nothing_and_a_panel_already_last_stays_put()
        {
            await Discord.SendMessageAsync(AdminChannel, new InteractionReply { Content = "an approval card" });
            AdminRoom.Edited.Clear();

            await Panels.KeepLastAsync(AdminChannel);
            var moved = AdminRoom.MessageIds.ToList();

            // The notice of the bot's own new panel: it's already last, so it's left alone.
            await Panels.KeepLastAsync(AdminChannel);

            AdminRoom.MessageIds.Should().Equal(moved, "a panel already last stays put");
            AdminRoom.Edited.Should().BeEmpty("no message is marked edited");
            AdminRoom.MessageIds.Last().ToString().Should().Be(Config.AdminPanelMessageId);
        }

        [Test]
        public async Task moving_a_panel_never_undoes_a_change_made_meanwhile()
        {
            await AddUser(Alice);
            await Discord.SendMessageAsync(ChannelOf(Alice), new InteractionReply { Content = "a request message" });
            var stale = UserFor(Alice);

            await Harness.SendAsync(AdminCommand("user suspend", Alice));
            await Panels.KeepLastAsync(ulong.Parse(stale.PrivateChannelId));

            UserFor(Alice).Status.Should().Be(UserStatus.Suspended);
        }

        [Test]
        public async Task a_start_leaves_a_panel_showing_the_right_thing_alone_and_brings_an_outdated_one_up_to_date()
        {
            var welcome = Discord.Channels[WelcomeChannel];
            welcome.Edited.Clear();
            AdminRoom.Edited.Clear();

            // The welcome message as an older version wrote it: same buttons, other words.
            var index = welcome.MessageIds.IndexOf(ulong.Parse(Config.WelcomeMessageId));
            var current = welcome.Messages[index];
            welcome.Messages[index] = new InteractionReply { Cards = { new InteractionCard { Text = "Older welcome words", Buttons = current.Cards[0].Buttons } } };

            await Panels.EnsureAllAsync();

            AdminRoom.Edited.Should().BeEmpty("the admin panel already shows what it should");
            welcome.Edited.Should().Equal(ulong.Parse(Config.WelcomeMessageId));
            welcome.Messages[index].Cards[0].Text.Should().Be(current.Cards[0].Text);
        }

        [Test]
        public async Task starting_up_puts_every_panel_last()
        {
            await AddUser(Alice);
            await Discord.SendMessageAsync(AdminChannel, new InteractionReply { Content = "posted while Requestarr was down" });
            await Discord.SendMessageAsync(ChannelOf(Alice), new InteractionReply { Content = "an older request message" });

            await Panels.EnsureAllAsync();

            AdminRoom.MessageIds.Last().ToString().Should().Be(Config.AdminPanelMessageId);
            ChannelFor(Alice).MessageIds.Last().ToString().Should().Be(UserFor(Alice).PanelMessageId);
        }

        [Test]
        public async Task the_bots_posts_move_the_panel_shortly_after_and_its_own_panel_doesnt()
        {
            var post = await Discord.SendMessageAsync(AdminChannel, new InteractionReply { Content = "an alert" });

            Panels.NoticeBotMessage(AdminChannel, ulong.Parse(Config.AdminPanelMessageId));
            await Task.Delay(PanelService.MoveDelay + System.TimeSpan.FromSeconds(1));
            AdminRoom.MessageIds.Last().Should().Be(post, "the panel's own post moves nothing");

            Panels.NoticeBotMessage(AdminChannel, post);
            await Task.Delay(PanelService.MoveDelay + System.TimeSpan.FromSeconds(1));
            AdminRoom.MessageIds.Last().ToString().Should().Be(Config.AdminPanelMessageId);
        }

        [Test]
        public void channels_without_a_panel_are_left_alone()
        {
            var feed = Discord.ChannelNamed(ChannelLayout.FeedChannelName).Id;

            Panels.NoticeBotMessage(feed, 1);
            Panels.KeepLastAsync(feed).GetAwaiter().GetResult();

            Discord.Channels[feed].Messages.Should().BeEmpty();
        }
    }
}
