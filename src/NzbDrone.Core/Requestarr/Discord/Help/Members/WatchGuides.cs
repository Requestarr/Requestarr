using System.Linq;
using Requestarr.Core.MediaServers;
using static Requestarr.Core.Discord.Help.Members.MemberHelpText;

namespace Requestarr.Core.Discord.Help.Members
{
    // Watching on the connected media server. What's about its own menus and accounts comes from the server itself.
    public static class WatchGuides
    {
        private const string Key = "watch";

        public static HelpIndex Topic(HelpViewer viewer)
        {
            if (viewer.Server is not { } server)
            {
                return null;
            }

            var pages = HelpLines.Of<HelpPage>(GetAccess(server).When(!viewer.IsLinked))
                .Concat(server.Own.Guides)
                .Append(NotShowing(server.Name).When(viewer.CanAsk))
                .Append(Downloads(server).When(server.OffersDownloads));

            return HelpIndex.Of(Key, $"Watch on {server.Name}", viewer.IsLinked ? "Set it up." : "Get access and set it up.", pages.ToArray());
        }

        private static HelpGuide GetAccess(MediaServerHelp server) => new("access", "Get access", $"Ask for the {server.Name} libraries.")
        {
            Title = $"How to get access to {server.Name}",
            Steps = HelpLines.Of(
                PanelIsLast,
                OnPanel(DiscordText.PanelLink(server.Name)),
                $"Enter your {server.Name} username, or the email you use for {server.Name}.",
                "Send it."),
            Next = HelpLines.Of(
                $"An admin approves it, and {server.Name} sends you an invite.",
                "Accept the invite to see the libraries."),
            GoodToKnow = HelpLines.Of(
                server.Own.Account,
                $"No **{DiscordText.PanelLink(server.Name)}** button? Your account is already linked.")
        };

        private static HelpGuide NotShowing(string server) => new("missing", "A title isn't showing", "It's ready, but you can't find it.")
        {
            Title = $"What to do when a title isn't in {server}",
            Steps = HelpLines.Of(
                $"Wait a few minutes. {server} needs a moment to find new files.",
                $"Refresh {server}, or close and reopen the app.",
                $"Search for the title in {server}.",
                $"Still not there? {Type(RepairRoutes.Command)}, pick the title, and choose that it's missing."),
            Next = HelpLines.Of("You're told what was fixed.")
        };

        private static HelpGuide Downloads(MediaServerHelp server) => new("download", "Download to your device", "Watch without internet.")
        {
            Title = "How to get downloads turned on",
            Steps = HelpLines.Of(
                "Ask an admin to turn on downloads for you.",
                $"When they have, close and reopen the {server.Name} app.",
                "Open the title and choose Download."),
            GoodToKnow = HelpLines.Of(server.Own.Downloads)
        };
    }
}
