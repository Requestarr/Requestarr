using Requestarr.Core.BadEpisodes;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Qa;

namespace Requestarr.Core.Discord.Help.Members
{
    public static class NewsGuides
    {
        public const string ReportsArePublic = "Reports are public on GitHub, with your Discord name. Don't include anything private.";

        private const string Key = "news";

        public static HelpIndex Topic(HelpViewer viewer) => HelpIndex.Of(Key, "News and problems", "What's new, and how to report a problem.", News(viewer), Report(viewer));

        private static HelpGuide News(HelpViewer viewer) => new("new", "See what's new", "After each update.")
        {
            Title = "How to see what's new",
            Steps = HelpLines.Of(
                $"Open {viewer.Channels.Announcements}.",
                "Find the newest version.",
                $"Press **{DiscordText.ReadChangesLabel}**."),
            Next = HelpLines.Of("The full list opens. Only you can see it."),
            GoodToKnow = HelpLines.Of("When something is down and requests are paused, an admin can post that there too.")
        };

        public static HelpGuide Report(HelpViewer viewer) => new("report", "Report a problem", "Something in Requestarr isn't working.")
        {
            Title = "How to report a problem",
            Steps = HelpLines.Of(
                $"Open {viewer.Channels.BugReports}.",
                $"Press **{QaText.ReportLabel}**.",
                "Pick the part of Requestarr it's about.",
                "Say what happened, and what you expected instead.",
                "Send it."),
            Next = HelpLines.Of(viewer.FilesReports ? "It goes to the people who build Requestarr." : $"It's posted in {viewer.Channels.BugReports}, for this server's admins."),
            GoodToKnow = HelpLines.Of(
                viewer.FilesReports ? ReportsArePublic : null,
                NotForTitles(viewer))
        };

        // A bad copy, or a title that's wrong on the media server, has its own command.
        private static string NotForTitles(HelpViewer viewer)
        {
            if (!viewer.CanAsk)
            {
                return null;
            }

            var replace = CommandMentions.Of(ReplaceRoutes.Command);

            return viewer.Server is { } server
                ? $"For a bad copy or a title that's wrong in {server.Name}, use {replace} or {CommandMentions.Of(RepairRoutes.Command)} instead."
                : $"For a bad copy, use {replace} instead.";
        }
    }
}
