using static Requestarr.Core.Discord.Help.Members.MemberHelpText;

namespace Requestarr.Core.Discord.Help.Members
{
    public static class FollowGuides
    {
        public const string OldRequests = Key + "/old";

        private const string Key = "follow";

        public static HelpIndex Topic(HelpViewer viewer) => HelpIndex.Of(
            Key,
            "Follow a title",
            viewer.CanAsk ? "Get news about it, and see your requests." : "See your requests.",
            SomeoneElses.When(viewer.CanAsk),
            Feed(viewer).When(viewer.CanAsk),
            YourRequests,
            Messages(viewer).When(viewer.CanAsk),
            Old.When(viewer.HasOldRequests));

        private static HelpGuide SomeoneElses => new("others", "Someone else asked for it", "Get the same news they do.")
        {
            Title = "How to follow someone else's request",
            Steps = HelpLines.Of(
                $"{Type("request")} and find the title.",
                "Open its card.",
                $"Press **{DiscordText.FollowLabel}**."),
            Next = HelpLines.Of("You're told when it's ready, the same as they are."),
            GoodToKnow = HelpLines.Of("Following doesn't count toward your limit.")
        };

        private static HelpGuide Feed(HelpViewer viewer) => new("feed", "From the feed", "See what's being added, and follow it.")
        {
            Title = "How to follow a title from the feed",
            Steps = HelpLines.Of(
                $"Open {viewer.Channels.Feed}.",
                "Find the title's card. It shows how far along it is.",
                $"Press **{DiscordText.FeedFollowLabel}**."),
            Next = HelpLines.Of("Its news comes to your own channel."),
            GoodToKnow = HelpLines.Of(
                $"Press **{DiscordText.FeedFollowLabel}** again to stop.",
                "The feed never says who asked or who follows.")
        };

        private static HelpGuide YourRequests => new("yours", "See your requests", "What you asked for and what you follow.")
        {
            Title = "How to see your requests",
            Steps = HelpLines.Of(PanelIsLast, OnPanel(DiscordText.PanelMyRequests)),
            Next = HelpLines.Of("Your list opens. Only you can see it.")
        };

        // The first line of a request's message, by what it says.
        private static HelpGuide Messages(HelpViewer viewer) => new("messages", "What the messages mean", "Downloading, stuck, available and more.")
        {
            Title = "What the messages mean",
            Meanings = HelpLines.Of(
                Meaning(DiscordText.FinalSent, "It was added, and a search has started."),
                Meaning(DiscordText.FinalPending, "An admin has to say yes first."),
                Meaning(DiscordText.FinalDownloading, "It's on its way."),
                Meaning(DiscordText.FinalStalled, "The admins have been told. You don't need to do anything."),
                Meaning(DiscordText.FinalDownloadFailed, "No other copy has come yet. The admins have been told."),
                Parts(viewer) is { } parts ? Meaning(DiscordText.FinalPartlyAvailable, $"Some {parts} are ready. It says which.") : null,
                Meaning(DiscordText.FinalReady, "It's ready." + (viewer.Shows ? " For a season, every episode that has aired is there." : string.Empty)))
        };

        // What a request can be partly there of; null when they only ask for movies.
        private static string Parts(HelpViewer viewer)
        {
            var parts = HelpLines.Of("seasons".When(viewer.Shows), "albums".When(viewer.Music));

            return parts.Count == 0 ? null : DiscordText.Listed(parts, "or");
        }

        // A status as its message has it ("✅ **Request sent**"), without its marks.
        private static HelpMeaning Meaning(string status, string text) => new(status.Split("**")[1], text);

        private static HelpGuide Old => new("old", "Requests from the old bot", "Bring yours into your channel.")
        {
            Title = "How to bring over your old requests",
            Steps = HelpLines.Of($"{Type("history")} and send it."),
            Next = HelpLines.Of("Each one is posted as a card, oldest first."),
            GoodToKnow = HelpLines.Of(
                "This works once, and only if an admin brought the old requests over.",
                "It doesn't ping anyone.")
        };
    }
}
