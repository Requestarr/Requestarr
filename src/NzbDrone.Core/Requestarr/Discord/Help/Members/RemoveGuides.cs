namespace Requestarr.Core.Discord.Help.Members
{
    public static class RemoveGuides
    {
        private const string Key = "remove";

        public static HelpIndex Topic(HelpViewer viewer) => HelpIndex.Of(
            Key,
            "Remove a title",
            "Something you're done with, or a vote.",
            Guide(viewer.Removals, Movie).When(viewer.Movies),
            Guide(viewer.Removals, Show, $"Pick **{DiscordText.WholeShowOption}**, or the seasons to remove.").When(viewer.Shows),
            Guide(viewer.Removals, Artist, $"Pick **{DiscordText.WholeArtistOption}**, or the albums to remove.").When(viewer.Music),
            Asked(viewer).When(viewer.CanAsk),
            AdminAsks(viewer).When(viewer.CanAsk));

        private static HelpGuide Movie => new("movie", "A movie", "Remove a movie you asked for.") { Title = "How to remove a movie" };

        private static HelpGuide Show => new("show", "A show or some seasons", "All of it, or only part.") { Title = "How to remove a show or some seasons" };

        private static HelpGuide Artist => new("artist", "An artist or some albums", "All of it, or only part.") { Title = "How to remove an artist or some albums" };

        // part: the step that picks what of the title goes, for a kind that has parts.
        private static HelpGuide Guide(HelpRemovals removals, HelpGuide guide, string part = null) => guide with
        {
            Steps = HelpLines.Of(
                "In your channel, find the message for your request.",
                $"Press **{DiscordText.RemoveRequestLabel}**.",
                part,
                $"Press **{DiscordText.StartVoteLabel}**."),
            Next = HelpLines.Of(
                "Everyone else who can watch or listen to it is asked if they still want it.",
                removals.DeletesFiles
                    ? $"If nobody presses **{DiscordText.RemovalKeepLabel}**, it's removed when the vote closes."
                    : $"If nobody presses **{DiscordText.RemovalKeepLabel}**, an admin removes it by hand after the vote closes.",
                "You're told how it ended."),
            GoodToKnow = HelpLines.Of(
                $"The vote is open for {removals.VoteLasts}. Nothing is deleted before it closes, unless an admin decides otherwise.",
                "The button is there once something has been downloaded.",
                "It only works on titles you asked for.")
        };

        // Someone with music only is never asked about watching.
        private static HelpGuide Asked(HelpViewer viewer)
        {
            var isWatched = viewer.Watches;

            return new("asked", isWatched ? "You're asked if you're still watching" : "You're asked if you're still listening", "Keep a title, or let it go.")
            {
                Title = $"How to answer a {(isWatched ? DiscordText.StillWatching : DiscordText.StillListening)} message",
                Steps = HelpLines.Of(
                    "Check which title it's about, and the date the vote closes.",
                    $"To keep it, press **{DiscordText.RemovalKeepLabel}**.",
                    "If you don't mind losing it, do nothing."),
                Next = HelpLines.Of(
                    $"If one person presses **{DiscordText.RemovalKeepLabel}**, the title stays unless an admin decides otherwise.",
                    "You're told how it ended."),
                GoodToKnow = HelpLines.Of(
                    "Other members can't see that you pressed it, but the admins can.",
                    $"You can press **{DiscordText.RemovalTakeBackLabel}** while the vote is open.",
                    $"For music, the message says {DiscordText.StillListening}".When(isWatched && viewer.Music))
            };
        }

        private static HelpGuide AdminAsks(HelpViewer viewer) => new("admin", "An admin wants to remove yours", "You're asked first.")
        {
            Title = "How to answer when an admin wants to remove your title",
            Steps = HelpLines.Of(
                $"Read which {(viewer.Shows ? "title or seasons" : "title")} it's about, and the date shown.",
                $"Press **{DiscordText.RemovalYesLabel}** or **{DiscordText.RemovalNoLabel}**."),
            Next = HelpLines.Of("If you say yes, everyone else is asked if they still want it."),
            GoodToKnow = HelpLines.Of(
                "You get a reminder before the date.".When(viewer.Removals.HasReminder),
                "If you don't answer by then, it counts as a yes.")
        };
    }
}
