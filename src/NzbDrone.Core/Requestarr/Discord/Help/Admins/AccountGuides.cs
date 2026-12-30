using Requestarr.Core.BadEpisodes;
using Requestarr.Core.MediaServers;
using static Requestarr.Core.Discord.Help.Admins.AdminHelpText;

namespace Requestarr.Core.Discord.Help.Admins
{
    // Members' accounts on the connected media server; nothing while none is.
    public static class AccountGuides
    {
        private const string Key = "accounts";

        public static HelpIndex Topic(AdminHelpViewer viewer) => viewer.Members.Server is { } server
            ? HelpIndex.Of(
                Key,
                $"{server.Name} accounts",
                Hint(server),
                Approve(server.Name),
                Link(server.Name),
                Change(server.Name),
                Downloads(server.Name).When(server.OffersDownloads),
                Repair(server.Name))
            : null;

        private static string Hint(MediaServerHelp server) => $"{(server.OffersDownloads ? "Access, downloads and mistakes" : "Access and mistakes")} in {server.Name}.";

        private static HelpGuide Approve(string server) => new("approve", $"Approve a {server} request", $"A member pressed {DiscordText.PanelLink(server)}.")
        {
            Title = $"How to approve a request for {server}",
            Steps = HelpLines.Of(
                "Find the card in this channel, or in the queue.",
                $"Check the {server} username or email.",
                $"Press **{DiscordText.ApproveLabel}**, or **{DiscordText.DenyLabel}** to refuse. In the queue they're **{DiscordText.ApproveLinkLabel(server)}** and **{DiscordText.DenyLinkLabel(server)}**."),
            Next = HelpLines.Of($"{server} sends them an invite to the libraries that match what they can ask for."),
            GoodToKnow = HelpLines.Of("Someone who's shared the libraries already gets no new invite.")
        };

        private static HelpGuide Link(string server) => new("link", "Link an account yourself", $"Someone who has {server} already, or not.")
        {
            Title = $"How to link a {server} account",
            Steps = HelpLines.Of(
                OpenMember,
                $"Press **{DiscordText.MediaAccountLabel(server, isLinked: false)}**.",
                $"Pick their account from the list, or **{DiscordText.InviteAccountChoice}** and type their username or email."),
            Next = HelpLines.Of($"The account is linked. Someone new gets an invite from {server}.")
        };

        private static HelpGuide Change(string server) => new("change", "Change or unlink", "The wrong account, or no longer needed.")
        {
            Title = $"How to change or unlink a {server} account",
            Steps = HelpLines.Of(
                OpenMember,
                $"Press **{DiscordText.MediaAccountLabel(server, isLinked: true)}**.",
                $"Pick another account, or press **{DiscordText.UnlinkLabel}**.",
                "If you're unlinking, read what they'll lose, then confirm."),
            Next = HelpLines.Of("The change shows on their card.")
        };

        private static HelpGuide Downloads(string server) => new("downloads", "Turn downloads on or off", "For one person, or for new people.")
        {
            Title = "How to turn downloads on or off",
            Steps = HelpLines.Of(
                $"In the web app, open {WebMembers}, then {server} users.",
                "Find the person.",
                $"Turn **{WebDownloads}** on or off."),
            Next = HelpLines.Of($"It changes in {server} right away."),
            GoodToKnow = HelpLines.Of($"New people start with downloads off, unless **{WebAllowDownloads}** is on for the {server} connection, {InConnections}.")
        };

        private static HelpGuide Repair(string server) => new("repair", "Fix titles that are wrong", $"With {MediaServerProblemText.Name}.")
        {
            Title = $"How to fix titles in {server}",
            Steps = HelpLines.Of(
                $"In the web app, open {WebRequests}, then {MediaServerProblemText.Name}.",
                $"Press a row to see what's wrong, and what your app and {server} each say.",
                $"Read what {MediaServerProblemText.FixLabel} will do.",
                $"Press **{MediaServerProblemText.FixLabel}**, or **{WebIgnore}** if it's fine as it is."),
            Next = HelpLines.Of($"{server} is corrected, and the row goes away."),
            GoodToKnow = HelpLines.Of(
                $"{MediaServerProblemText.FixLabel} never deletes your files.",
                $"If the file itself is another title's, there's no button. Use {CommandMentions.Of(ReplaceRoutes.Command)} to get the right one.",
                $"If the button is **{MediaServerProblemText.ChangeLabel(server)}**, Requestarr isn't sure which side is right, so it asks you first.",
                "Without a button, the row says what you can do.")
        };
    }
}
