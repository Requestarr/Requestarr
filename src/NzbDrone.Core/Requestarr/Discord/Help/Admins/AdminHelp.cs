using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Discord.Help.Members;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Help.Admins
{
    // Admins' help: what works in the admin channel on the first page, a guide for everything an admin does, and members'
    // help as they read it. The wording is the owner's (2026-12-29).
    public static class AdminHelp
    {
        private const string MembersKey = "users";

        public static HelpBook Book(AdminHelpViewer viewer) => new(HelpTree.Admin, "Requestarr admin help", "These work in this channel. What they open is only visible to you.", Entries, Topics(viewer))
        {
            CreditsTmdb = viewer.Members.HasTmdb
        };

        // Members' help with everything in it. Back on its first page returns to where admins' help has it.
        public static HelpBook MembersBook(AdminHelpViewer viewer) => MemberHelp.Book(viewer.Members, HelpTree.AdminUser) with { OpenedFrom = HelpTree.Admin };

        private static IReadOnlyList<HelpEntry> Entries => HelpLines.Of(
            new HelpEntry(AdminHelpText.Queue, "Go through everything that needs you.", AnswerGuides.Key),
            new HelpEntry($"{CommandMentions.Of("admin user")} or {DiscordText.PanelMembers}", "Open one person's card.", ManageGuides.Key),
            new HelpEntry(DiscordText.PanelUsers, "See everyone, with their status, channel and access.", ManageGuides.Key),
            new HelpEntry(CommandMentions.Of("admin history"), "Post requests brought over from the old bot.", ManageGuides.OldRequests),
            new HelpEntry(DiscordText.RemoveTitleLabel, "Remove something from the library.", RemovalGuides.Key));

        private static IReadOnlyList<HelpPage> Topics(AdminHelpViewer viewer) => HelpLines.Of<HelpPage>(
            AnswerGuides.Topic(viewer),
            ManageGuides.Topic(viewer),
            AccountGuides.Topic(viewer),
            RemovalGuides.Topic(viewer),
            ProblemGuides.Topic(viewer),
            ChannelGuides.Topic(viewer),
            new HelpLink(MembersKey, "What members see", "The members' guide, as they read it.", MembersBook(viewer)));
    }

    // Steps and names more than one guide has.
    public static class AdminHelpText
    {
        // The web app's own names for its pages, buttons and settings (its translations; a test compares them).
        public const string WebMembers = "Members";
        public const string WebRequests = "Requests";
        public const string WebSettings = "Settings";
        public const string WebConnections = "Connections";
        public const string WebSystem = "System";
        public const string WebStatus = "Status";
        public const string WebGeneral = "General";
        public const string WebTellNewVersions = "Tell me about new versions";
        public const string WebDownloads = "Downloads";
        public const string WebIgnore = "Ignore";
        public const string WebAllowDownloads = "Allow downloads";

        public static readonly string InConnections = $"in the web app, under {WebSettings}, {WebConnections}";

        public static string Queue => $"{CommandMentions.Of("admin requests")} or {DiscordText.PanelPendingQueue}";

        public static string OpenQueue => $"Press **{DiscordText.PanelPendingQueue}**, or type {CommandMentions.Of("admin requests")}.";

        public static string OpenMember => $"In the admin channel, press **{DiscordText.PanelMembers}** and pick them, or use {CommandMentions.Of("admin user")}.";

        // "movies, TV or music": what an admin sets for a member.
        public static string KindNames(AdminHelpViewer viewer, string word) =>
            DiscordText.Listed(viewer.Kinds.Select(k => k == ContentType.Tv ? DiscordText.Label(k) : DiscordText.Label(k).ToLowerInvariant()).ToList(), word);
    }
}
