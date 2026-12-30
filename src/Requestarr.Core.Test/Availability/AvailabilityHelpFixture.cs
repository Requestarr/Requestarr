using System.IO;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Availability;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Help;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Availability
{
    // Help for availability, adding seasons and the feed: the help topics in Discord, the setup guide and the command
    // reference.
    [TestFixture]
    public class AvailabilityHelpFixture : FeedScenario
    {
        [Test]
        public async Task admins_get_guides_for_the_feed_and_for_slow_progress()
        {
            var channels = await Harness.SendAsync(AsAdmin(FakeInteraction.Button("help-open:admin:channels/each:0")));
            HelpWalk.Text(channels.LastReply).Should().Contain(HelpChannels.Of(Mocker.Resolve<IGuildSetupService>().GetConfig()).Feed);

            Mocker.GetMock<IAvailabilitySettingsStore>().SetupGet(s => s.PollMinutes).Returns(20);
            var slow = await Harness.SendAsync(AsAdmin(FakeInteraction.Button("help-open:admin:problems/slow:0")));
            HelpWalk.Text(slow.LastReply).Should().Contain("checks every 20 minutes");
        }

        [Test]
        public void the_setup_guide_and_the_command_reference_explain_downloads_and_the_feed()
        {
            var guide = File.ReadAllText(RepoFiles.Path("docs", "setup-guide.md"));
            var commands = File.ReadAllText(RepoFiles.Path("docs", "commands.md"));

            guide.Should().Contain("### 4.9 Downloads and availability")
                .And.Contain("webhookUrl: http://requestarr:9797")
                .And.Contain("Docker, Sonarr/Radarr in the same Compose file")
                .And.Contain("Not in Docker, all on one machine")
                .And.Contain("When it can't reach Requestarr")
                .And.Contain("`#requestarr-feed`")
                .And.Contain("`pollingOnly`");
            commands.Should().Contain("⬇️ **Downloading**").And.Contain("**Add seasons**").And.Contain("### Cards in the admin channel, and the feed").And.Contain("never deleted");
        }
    }
}
