using static Requestarr.Core.Discord.Help.Members.MemberHelpText;

namespace Requestarr.Core.Discord.Help.Members
{
    public static class LimitGuides
    {
        private const string Key = "limits";

        public static HelpIndex Topic(HelpViewer viewer) => HelpIndex.Of(
            Key,
            "Limits and approvals",
            "What you can ask for, and how much.",
            YourLimits(viewer),
            Waiting.When(viewer.CanAsk),
            Cancel.When(viewer.CanAsk));

        private static HelpGuide YourLimits(HelpViewer viewer) => new("yours", "See your limits", "How many requests you have left.")
        {
            Title = "How to see your limits",
            Steps = HelpLines.Of(PanelIsLast, OnPanel(DiscordText.PanelMyLimits)),
            Next = HelpLines.Of("It shows what you can ask for, your limit for each kind, and how much you've used."),
            GoodToKnow = HelpLines.Of(
                viewer.Shows ? "Following a title and adding seasons don't count." : "Following a title doesn't count.",
                "Ask an admin if you need more.")
        };

        private static HelpGuide Waiting => new("waiting", "Waiting for approval", "What happens, and what to do.")
        {
            Title = "What happens when a request needs approval",
            Steps = HelpLines.Of(
                "Send your request as usual. Its message says **Waiting for approval**.",
                "Wait for an admin to answer. You don't need to do anything."),
            Next = HelpLines.Of(
                "If it's approved, the search starts.",
                "If it's denied, you're told, with the reason if they gave one."),
            GoodToKnow = HelpLines.Of("You can ask again for something that was denied.")
        };

        private static HelpGuide Cancel => new("cancel", "Cancel a request", "Before it's approved.")
        {
            Title = "How to cancel a request",
            Steps = HelpLines.Of(
                "In your channel, find the request's message.",
                $"Press **{DiscordText.CancelLabel}**."),
            Next = HelpLines.Of("The request is closed, and the message says so."),
            GoodToKnow = HelpLines.Of(
                "The button is there while it's waiting for approval.",
                "Once it's downloaded, remove the title instead.")
        };
    }
}
