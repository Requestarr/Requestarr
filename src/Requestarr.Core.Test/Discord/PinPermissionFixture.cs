using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.HealthCheck;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.Discord
{
    // Without Pin Messages a health warning names the permission and no flow fails. Panels are never pinned (they're
    // always the newest message); Pin Messages is for members' welcomes, and for outage notices while they last.
    [TestFixture]
    public class PinPermissionFixture : RequestScenario
    {
        private FakeDiscordGuild.FakeChannel AliceRoom => ChannelFor(Alice);
        private FakeDiscordGuild.FakeChannel AdminRoom => Discord.Channels[AdminChannel];

        private HealthCheck Health()
        {
            Mocker.GetMock<IDiscordClientHost>().SetupGet(h => h.State).Returns(DiscordBotState.Connected);
            return Mocker.Resolve<DiscordHealthCheck>().Check();
        }

        private void LosePin()
        {
            Discord.CannotPin = true;
            AliceRoom.Pinned.Clear();
            AdminRoom.Pinned.Clear();
        }

        [Test]
        public void health_is_clean_when_the_bot_can_pin()
        {
            Health().Type.Should().Be(HealthCheckResult.Ok);
        }

        [Test]
        public void health_warns_and_names_pin_messages_when_missing()
        {
            Discord.CannotPin = true;

            var check = Health();

            check.Type.Should().Be(HealthCheckResult.Warning);
            check.Reason.Should().Be(HealthCheckReason.DiscordMissingPermission);
            check.Message.Should().Be(DiscordText.MissingPinMessages).And.StartWith("The Discord bot is missing the Pin Messages permission, so welcome messages and outage notices are posted but not pinned.");
        }

        [Test]
        public async Task panels_are_posted_unpinned_and_reused()
        {
            LosePin();
            var before = AliceRoom.Messages.Count;

            await Mocker.Resolve<IPanelService>().EnsureAllAsync();
            await Mocker.Resolve<IPanelService>().EnsureAllAsync();
            await SetAccess(Alice, "tv", "off");

            AliceRoom.Pinned.Should().BeEmpty();
            AdminRoom.Pinned.Should().BeEmpty();
            AliceRoom.Messages.Count.Should().Be(before);
            AliceRoom.Messages.Single(m => m.Buttons.Any(b => b.CustomId == PanelRoutes.MyRequests)).Content.Should().NotContain("TV (");
            AdminRoom.Messages.Count(m => m.Buttons.Any(b => b.CustomId == PanelRoutes.AdminQueue)).Should().Be(1);
            UserFor(Alice).PanelMessageId.Should().NotBeNull();
            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public async Task new_users_and_flows_never_fail_without_pin()
        {
            LosePin();

            (await Harness.SendAsync(AdminCommand("user add", Moderator))).LastReply.Content.Should().StartWith("Added");
            UserFor(Moderator).PanelMessageId.Should().NotBeNull();
            UserFor(Moderator).WelcomeMessageId.Should().NotBeNull("the welcome is posted, only not pinned");
            ChannelFor(Moderator).Pinned.Should().BeEmpty();

            (await Harness.SendAsync(PanelButton(Alice, PanelRoutes.MyLimits))).LastReply.Content.Should().Contain("Movies");
            (await RequestMovie(Alice, Dune)).LastReply.Content.Should().Contain("Dune (2021) is waiting for the admin's approval.");
            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public async Task panels_pinned_by_an_older_version_are_unpinned_on_start()
        {
            await Mocker.Resolve<IPanelService>().EnsureAllAsync();
            await Discord.PinMessageAsync(AliceRoom.Id, ulong.Parse(UserFor(Alice).PanelMessageId));
            await Discord.PinMessageAsync(AdminRoom.Id, ulong.Parse(Config.AdminPanelMessageId));

            await Mocker.Resolve<IPanelService>().EnsureAllAsync();

            AliceRoom.Pinned.Should().Equal(new[] { ulong.Parse(UserFor(Alice).WelcomeMessageId) }, "only the welcome stays pinned");
            AdminRoom.Pinned.Should().BeEmpty();
            PanelIn(AliceRoom).Should().NotBeNull();
            Health().Type.Should().Be(HealthCheckResult.Ok);
        }
    }
}
