using Requestarr.Core.MediaServers;
using Requestarr.Core.Users;
using static Requestarr.Core.Discord.Help.Admins.AdminHelpText;

namespace Requestarr.Core.Discord.Help.Admins
{
    public static class ManageGuides
    {
        public const string Key = "members";
        public const string OldRequests = Key + "/" + OldRequestsKey;

        private const string OldRequestsKey = "history";

        private const string OpenMore = $"Open **{DiscordText.MorePlaceholder}**";

        public static HelpIndex Topic(AdminHelpViewer viewer) => HelpIndex.Of(
            Key,
            "Manage members",
            "Add people, set access and limits.",
            Add,
            ChangeAccess(viewer),
            Limit,
            TheirRequests,
            Suspend(viewer.Members.Server),
            Remove(viewer.Members.Server),
            PostOldRequests);

        private static HelpGuide Add => new("add", "Add someone", "Without waiting for them to ask.")
        {
            Title = "How to add someone",
            Steps = HelpLines.Of(
                $"Press **{DiscordText.PanelMembers}** and pick them.",
                $"Press **{DiscordText.AddMemberLabel}**.",
                "Choose what they can ask for, for each kind."),
            Next = HelpLines.Of("They get their own channel and a panel."),
            GoodToKnow = HelpLines.Of($"New members start with each app's default access. Set it {InConnections}.")
        };

        private static HelpGuide ChangeAccess(AdminHelpViewer viewer) => new("access", "Change what they can ask for", $"For {KindNames(viewer, "and")}.")
        {
            Title = "How to change someone's access",
            Steps = HelpLines.Of(
                OpenMember,
                $"Open the menu for {KindNames(viewer, "or")}.",
                "Pick a level."),
            Next = HelpLines.Of(viewer.Members.Server is { } server
                ? $"It changes right away, and so do the {server.Name} libraries they're shared."
                : "It changes right away."),
            GoodToKnow = HelpLines.Of(
                Level(AccessState.Off, "they can't ask."),
                Level(AccessState.NeedsApproval, "each request waits for you."),
                Level(AccessState.AutoApprove, "each request goes straight to the app."))
        };

        private static HelpGuide Limit => new("limit", "Set a limit", "How many requests in how many days.")
        {
            Title = "How to set a limit",
            Steps = HelpLines.Of(
                OpenMember,
                $"{OpenMore}.",
                "Pick the kind to limit.",
                "Type how many requests, and in how many days.",
                "Send it."),
            Next = HelpLines.Of($"They see it under **{DiscordText.PanelMyLimits}**."),
            GoodToKnow = HelpLines.Of("Type 0 requests for no limit.")
        };

        private static HelpGuide TheirRequests => new("requests", "See their requests", "And act on them.")
        {
            Title = "How to see someone's requests",
            Steps = HelpLines.Of(
                OpenMember,
                $"{OpenMore} and pick **{DiscordText.TheirRequestsLabel}**.",
                "Pick a request to open its card."),
            Next = HelpLines.Of("The card has the buttons that apply to it now.")
        };

        private static HelpGuide Suspend(MediaServerHelp server) => new("suspend", "Suspend someone", "Pause them, and undo it later.")
        {
            Title = "How to suspend someone",
            Steps = HelpLines.Of(
                OpenMember,
                $"Press **{DiscordText.SuspendLabel}**.",
                $"To let them back in, open their card again and press **{DiscordText.UnsuspendLabel}**."),
            Next = HelpLines.Of(
                "Their channel is locked. They can read it, but can't ask for anything.",
                server == null ? null : $"They lose the {server.Name} libraries Requestarr shares with them, until you unsuspend them."),
            GoodToKnow = HelpLines.Of("Someone who leaves the Discord server is suspended by itself.")
        };

        private static HelpGuide Remove(MediaServerHelp server) => new("remove", "Remove someone", "Take away their access.")
        {
            Title = "How to remove someone",
            Steps = HelpLines.Of(
                OpenMember,
                $"Press **{DiscordText.RemoveLabel}**.",
                $"Press **{DiscordText.ConfirmRemoveLabel}**."),
            Next = HelpLines.Of(
                "They're no longer a member of Requestarr.",
                server == null ? null : $"They lose the {server.Name} libraries Requestarr shares with them."),
            GoodToKnow = HelpLines.Of("You can add them again later.")
        };

        private static HelpGuide PostOldRequests => new(OldRequestsKey, "Post old requests", "From the old request bot.")
        {
            Title = "How to post old requests",
            Steps = HelpLines.Of(
                $"Type {CommandMentions.Of("admin history")}.",
                "To do one person, pick them as the member. To do everyone, leave it out.",
                "Send it."),
            Next = HelpLines.Of("Each member's old requests are posted in their own channel, oldest first."),
            GoodToKnow = HelpLines.Of("Nobody is pinged. Running it again only posts what's new.")
        };

        private static string Level(AccessState level, string means) => $"**{DiscordText.LevelLabel(level)}:** {means}";
    }
}
