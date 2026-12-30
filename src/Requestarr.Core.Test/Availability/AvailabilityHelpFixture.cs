using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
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
        public async Task admins_get_the_feed_and_downloads_topics()
        {
            var feed = await Harness.SendAsync(AsAdmin(FakeInteraction.SelectMenu("help:admin", "cards")));
            feed.LastReply.Content.Should().StartWith("**Request cards and the feed**").And.Contain(ChannelLayout.FeedChannelName).And.Contain("never deleted");

            var downloads = await Harness.SendAsync(AsAdmin(FakeInteraction.SelectMenu("help:admin", "downloads")));
            downloads.LastReply.Content.Should().Contain("availability.webhookUrl").And.Contain(Requestarr.Core.Backends.ArrApiBase.WebhookName).And.Contain("pollingOnly");

            HelpCatalog.AdminTopics.Select(t => t.Key).Should().Contain(new[] { "cards", "downloads" });
            HelpCatalog.AdminTopics.Should().OnlyContain(t => t.Intro(new HelpViewer()).Length < DiscordLimits.MessageLength - 200);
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
