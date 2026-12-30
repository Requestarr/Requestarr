namespace Requestarr.Core.Discord.Help.Admins
{
    public static class RemovalGuides
    {
        public const string Key = "remove";

        private const string ByHand = "it waits in the queue for you to delete it by hand.";

        public static HelpIndex Topic(AdminHelpViewer viewer) => HelpIndex.Of(
            Key,
            "Remove titles",
            "Ask members first, or delete now.",
            AskFirst(viewer),
            DeleteNow(viewer),
            CallOff,
            DeletingOff);

        // What of a title goes: only where a kind has parts.
        private static string PickParts(HelpViewer members) => (members.Shows, members.Music) switch
        {
            (true, true) => "For a show or an artist, pick all of it, or some seasons or albums.",
            (true, false) => "For a show, pick all of it, or some seasons.",
            (false, true) => "For an artist, pick all of it, or some albums.",
            _ => null
        };

        private static string Enjoy(HelpViewer members) => (members.Watches, members.Music) switch
        {
            (true, false) => "watch",
            (false, true) => "listen to",
            _ => "watch or listen to"
        };

        private static HelpGuide AskFirst(AdminHelpViewer viewer) => new("ask", "Ask members first", "The usual way.")
        {
            Title = "How to remove a title",
            Steps = HelpLines.Of(
                $"Press **{DiscordText.RemoveTitleLabel}** and type its name.",
                "Pick it from the results.",
                PickParts(viewer.Members),
                $"Press **{DiscordText.StartRemovalLabel}**."),
            Next = HelpLines.Of(
                $"If someone asked for the title, they're asked first. They have {viewer.RequesterHas}, and no answer counts as yes.",
                $"Then everyone who can {Enjoy(viewer.Members)} it has {viewer.Members.Removals.VoteLasts} to press **{DiscordText.RemovalKeepLabel}**. One is enough to keep it.",
                $"If nobody keeps it, {(viewer.Members.Removals.DeletesFiles ? "it's deleted." : ByHand)}"),
            GoodToKnow = HelpLines.Of(
                "If the person who asked for it says no, it waits in the queue for you to decide.",
                $"If it's kept, its card in the queue says who pressed **{DiscordText.RemovalKeepLabel}**.",
                "If nobody asked for the title, it goes straight to the vote.")
        };

        private static HelpGuide DeleteNow(AdminHelpViewer viewer)
        {
            var isDeleted = viewer.Members.Removals.DeletesFiles;

            return new("now", "Delete it now", "Without asking anyone.")
            {
                Title = "How to delete a title right away",
                Steps = HelpLines.Of(
                    $"Press **{DiscordText.RemoveTitleLabel}** and find it.",
                    PickParts(viewer.Members),
                    $"Press **{DiscordText.ForceNowLabel}**.",
                    $"Press **{DiscordText.ConfirmDeleteLabel}**."),
                Next = HelpLines.Of(isDeleted
                    ? "Its files are deleted. For a whole title, it's also removed from the app that has it."
                    : $"Nobody is asked. Deleting is turned off on this server, so {ByHand}"),
                GoodToKnow = HelpLines.Of(
                    "This can't be undone, but the title can be asked for again.".When(isDeleted),
                    $"If a vote is already open, press **{DiscordText.ForceRemovalLabel}** on its card instead.",
                    $"For an old request whose title isn't in the library, press **{DiscordText.ForceRemovalLabel}**. It only leaves Requestarr's lists.")
            };
        }

        private static HelpGuide CallOff => new("drop", "Call off a removal", "Keep the title after all.")
        {
            Title = "How to call off a removal",
            Steps = HelpLines.Of(
                "Find the removal's card in this channel, or in the queue.",
                $"Press **{DiscordText.DropRemovalLabel}**."),
            Next = HelpLines.Of("The title stays, and everyone who was asked is told.")
        };

        private static HelpGuide DeletingOff => new("byhand", "Deleting is turned off", "You delete it by hand.")
        {
            Title = "What to do when deleting is turned off",
            Steps = HelpLines.Of(
                "Open the removal's card. It says the removal is agreed, and which app has the title.",
                "Delete the title in that app.",
                $"Press **{DiscordText.DeletedByHandLabel}** on the card."),
            Next = HelpLines.Of("Its requests are closed, and everyone who was asked is told."),
            GoodToKnow = HelpLines.Of("This only happens if your server is set not to delete files.")
        };
    }
}
