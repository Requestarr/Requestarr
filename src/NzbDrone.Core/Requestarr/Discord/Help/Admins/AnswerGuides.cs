using static Requestarr.Core.Discord.Help.Admins.AdminHelpText;

namespace Requestarr.Core.Discord.Help.Admins
{
    public static class AnswerGuides
    {
        public const string Key = "answer";

        public static HelpIndex Topic(AdminHelpViewer viewer) => HelpIndex.Of(
            Key,
            "Answer requests",
            "Titles, access and the queue.",
            Walk,
            ForTitle,
            LetIn(viewer),
            Cancel,
            Unblock,
            YourOwn(viewer));

        private static HelpGuide Walk => new("queue", "Go through the queue", "Everything that's waiting on you.")
        {
            Title = "How to go through the queue",
            Steps = HelpLines.Of(
                OpenQueue,
                "Read the card. The oldest comes first.",
                $"Press one of its buttons, or **{DiscordText.SkipLabel}** to leave it waiting.",
                "Carry on with the next card, which opens by itself."),
            Next = HelpLines.Of($"When there's nothing left, it says so. If you skipped some, **{DiscordText.StartOverLabel}** goes through them again."),
            GoodToKnow = HelpLines.Of(
                "The number on the button is how many are waiting.",
                $"**{DiscordText.BackLabel}** returns to the card before.",
                $"After you let someone new in or deny them, press **{DiscordText.SkipLabel}** for the next card.")
        };

        private static HelpGuide ForTitle => new("title", "Approve or deny a title", "A member asked for something.")
        {
            Title = "How to answer a request for a title",
            Steps = HelpLines.Of(
                "Find its card in this channel, or in the queue.",
                $"Press **{DiscordText.ApproveLabel}** to add it.",
                $"Press **{DiscordText.DenyLabel}** to refuse it, and type a reason if you want to. The member sees it.",
                $"Press **{DiscordText.AlreadyAvailableLabel}** if the title is there already."),
            Next = HelpLines.Of(
                "The member is told your answer in their channel.",
                "If you approved it, the search starts.")
        };

        private static HelpGuide LetIn(AdminHelpViewer viewer) => new("access", "Let someone new in", $"They pressed {DiscordText.RequestAccessLabel}.")
        {
            Title = "How to let someone new in",
            Steps = HelpLines.Of(
                "Find their card in this channel, or in the queue. It shows what they'd like and their note.",
                $"Press **{DiscordText.ApproveAccessLabel}**.",
                "Choose what they can ask for, for each kind.",
                $"Press **{DiscordText.AddWithAccessLabel}**."),
            Next = HelpLines.Of("They get a private message, their own channel and a panel."),
            GoodToKnow = HelpLines.Of(
                $"To refuse, press **{DiscordText.DenyLabel}**. You can add a reason. They can ask again {AskAgainWhen(viewer)}.")
        };

        private static string AskAgainWhen(AdminHelpViewer viewer) =>
            viewer.DaysToAskAgain == 0 ? "right away" : $"after {DiscordText.Plural(viewer.DaysToAskAgain, "day")}";

        private static HelpGuide Cancel => new("cancel", "Cancel a request", "Stop one that's waiting or searching.")
        {
            Title = "How to cancel a member's request",
            Steps = HelpLines.Of(
                $"Open the request's card, from the queue or from **{DiscordText.TheirRequestsLabel}** on the member's card.",
                $"Press **{DiscordText.CancelLabel}**.",
                "Type a reason if you want to. The member sees it."),
            Next = HelpLines.Of("The app stops searching for the title."),
            GoodToKnow = HelpLines.Of(
                "Nothing is deleted.",
                "The button isn't there while the title is downloading normally, or once some of it is in.")
        };

        private static HelpGuide Unblock => new("unblock", "Unblock someone", "They pressed the button too often.")
        {
            Title = "How to unblock someone",
            Steps = HelpLines.Of(
                "Find the message about them in this channel, or open their card.",
                $"Press **{DiscordText.UnblockLabel}**."),
            Next = HelpLines.Of("They can see the welcome channel and ask for access again."),
            GoodToKnow = HelpLines.Of("Requestarr pauses people who keep pressing the button, and tells you.")
        };

        private static HelpGuide YourOwn(AdminHelpViewer viewer) => new("own", "Ask for something yourself", "From your own channel.")
        {
            Title = "How to make your own requests",
            Steps = HelpLines.Of(
                $"Open {viewer.Channels.Welcome} and press **{DiscordText.RequestAccessLabel}**.",
                $"Pick the kinds you want and press **{DiscordText.SendAskLabel}**. You're let in right away.",
                $"Go to your new channel and type {CommandMentions.Of("request")}."),
            Next = HelpLines.Of("What you ask for is approved by itself."),
            GoodToKnow = HelpLines.Of("Requests can't be made in the admin channel.")
        };
    }
}
