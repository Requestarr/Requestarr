using System.Linq;
using Requestarr.Core.Availability;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord.Help.Members;
using Requestarr.Core.Qa;
using Requestarr.Core.Requests;
using static Requestarr.Core.Discord.Help.Admins.AdminHelpText;

namespace Requestarr.Core.Discord.Help.Admins
{
    public static class ProblemGuides
    {
        private const string Key = "problems";
        private const string ReportsStayHere = $"To tell the people who build Requestarr, press **{QaText.OpenOnGitHub}** on the report.";

        public static HelpIndex Topic(AdminHelpViewer viewer) => HelpIndex.Of(
            Key,
            "Solve problems",
            viewer.Members.HasAnime ? "Stuck downloads, apps that are down, anime." : "Stuck downloads and apps that are down.",
            Stuck,
            Down(viewer),
            Slow(viewer),
            Anime.When(viewer.Members.HasAnime),
            Update(viewer),
            Report(viewer));

        private static HelpGuide Update(AdminHelpViewer viewer) => new("update", "Update Requestarr", "When a new version is out.")
        {
            Title = "How to update Requestarr",
            Steps = HelpLines.Of(
                $"Look in {viewer.Channels.Admin} for the message that a new version is out. If it says **Before you upgrade**, do that first.",
                "Where Requestarr runs, download its newest image.",
                "Make the container again from it, with the same settings."),
            Next = HelpLines.Of(
                "Requestarr backs up its data before it changes anything.",
                $"{viewer.Channels.AdminUpdates} gets a card with what's new."),
            GoodToKnow = HelpLines.Of(
                $"[The setup guide]({viewer.UpdateGuide}) has the commands.",
                $"Requestarr looks for a new version once a day, and never installs one. To stop the messages, turn off **{WebTellNewVersions}** in the web app, under {WebSettings}, {WebGeneral}.")
        };

        private static HelpGuide Stuck => new("stuck", "A download is stuck or failed", "Find another copy.")
        {
            Title = "How to deal with a stuck or failed download",
            Steps = HelpLines.Of(
                $"{OpenQueue} The request's card says what went wrong.",
                $"Press **{DiscordText.SearchAgainLabel}** to look for another copy.",
                $"If the title couldn't be added to the app, press **{DiscordText.RetrySendLabel}**.",
                $"If you don't want it anymore, press **{DiscordText.CancelLabel}**."),
            Next = HelpLines.Of("Its card in this channel changes as things move, until it's over."),
            GoodToKnow = HelpLines.Of($"It counts as stuck when the app refused the download, or it hasn't moved for {DiscordText.Duration(DownloadJudge.StallAfter)}, and nothing else came for {DiscordText.Duration(DownloadJudge.ReplaceWithin)}.")
        };

        private static HelpGuide Down(AdminHelpViewer viewer) => new("down", "An app is down", AppsHint(viewer))
        {
            Title = "What to do when an app is down",
            Steps = HelpLines.Of(
                $"Read the alert in this channel. It's posted after {DiscordText.Duration(ConnectionMonitor.DefaultAlertAfter)}.",
                "Check that the app is running, and start it if it isn't.",
                $"After {DiscordText.Duration(ConnectionMonitor.DefaultAnnounceAfter)}, the alert has **{DiscordText.AnnounceLabel}**. Press it to tell members that requests are paused."),
            Next = HelpLines.Of(
                "When the app is back, the alert goes away and you're told.",
                "If you announced it, members are told too."),
            GoodToKnow = HelpLines.Of("If you don't announce it, only members who try to ask for something are told that requests are paused.")
        };

        // "Sonarr, Radarr or another.", from what's connected.
        private static string AppsHint(AdminHelpViewer viewer) =>
            viewer.Apps.Count == 0 ? "One that downloads titles." : $"{DiscordText.Listed(viewer.Apps.Append("another").ToList(), "or")}.";

        private static HelpGuide Slow(AdminHelpViewer viewer) => new("slow", "Progress is slow to show", "Check the app can reach Requestarr.")
        {
            Title = "How to check why progress is slow",
            Steps = HelpLines.Of(
                $"In the web app, open {WebSystem}, then {WebStatus}.",
                "Look for a message that an app can't reach Requestarr.",
                "Check that the app can open the address in the message."),
            GoodToKnow = HelpLines.Of($"Requestarr also checks every {DiscordText.Plural(viewer.PollMinutes, "minute")} by itself, so nothing is lost.")
        };

        private static HelpGuide Anime => new("anime", "Switch anime to Dub or Sub", "When a member asks, or by yourself.")
        {
            Title = "How to switch an anime's language",
            Steps = HelpLines.Of(
                $"When a member asked, find their ask in the queue and press **{DiscordText.ApproveLabel}** or **{DiscordText.DenyLabel}**.",
                $"To do it yourself, open the request's card and press **{DiscordText.SwitchLabel(AnimeLanguage.Dub)}** or **{DiscordText.SwitchLabel(AnimeLanguage.Sub)}**."),
            Next = HelpLines.Of("New and missing episodes come in the new language, and everyone on the request is told."),
            GoodToKnow = HelpLines.Of("Episodes already downloaded stay as they are.")
        };

        // Members' own guide, without what's only for them.
        private static HelpGuide Report(AdminHelpViewer viewer) => NewsGuides.Report(viewer.Members) with { GoodToKnow = HelpLines.Of(viewer.Members.FilesReports ? NewsGuides.ReportsArePublic : ReportsStayHere) };
    }
}
