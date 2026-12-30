using System;
using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Help
{
    // Who is reading and what they can use, looked up each time a card opens.
    public record HelpViewer
    {
        // The kinds they can request.
        public IReadOnlyCollection<ContentType> Kinds { get; init; } = ContentTypes.Requestable;

        // The connected media server; null while none is.
        public MediaServerHelp Server { get; init; }

        // Their account on it is linked.
        public bool IsLinked { get; init; }

        // They have requests from the old bot that aren't in their channel yet: posting them happens once.
        public bool HasOldRequests { get; init; }

        // The kinds a card can offer another version of.
        public IReadOnlyCollection<ContentType> Versions { get; init; } = Array.Empty<ContentType>();

        // What only some servers have: a subtitle app, anime in Dub or Sub, a TMDB key.
        public bool HasSubtitles { get; init; }
        public bool HasDubOrSub { get; init; }
        public bool HasTmdb { get; init; }

        // Bug reports go to the people who build Requestarr by themselves.
        public bool FilesReports { get; init; }

        public HelpRemovals Removals { get; init; } = HelpRemovals.Default;
        public HelpChannels Channels { get; init; } = HelpChannels.ByName;

        public bool Movies => Kinds.Contains(ContentType.Movie);
        public bool Shows => Kinds.Contains(ContentType.Tv);
        public bool Music => Kinds.Contains(ContentType.Music);

        // What's watched rather than listened to.
        public bool Watches => Movies || Shows;

        public bool HasAnime => Shows && HasDubOrSub;

        // They can request something at all.
        public bool CanAsk => Kinds.Count > 0;

        public string ServerName => Server?.Name ?? DiscordText.AnyMediaServer;
    }

    // How a vote on removing a title goes on this server.
    public record HelpRemovals(string VoteLasts, bool HasReminder, bool DeletesFiles)
    {
        public static HelpRemovals Default => new(DiscordText.Plural(Core.Removals.RemovalSettings.DefaultVoteDays, "day"), HasReminder: true, DeletesFiles: true);
    }

    // The channels help sends people to: links once Requestarr has made them, their names until then.
    public record HelpChannels(string Feed, string Announcements, string BugReports)
    {
        public string Welcome { get; private init; }
        public string Admin { get; private init; }
        public string AdminFeed { get; private init; }
        public string AdminUpdates { get; private init; }

        public static HelpChannels ByName => Of(null);

        public static HelpChannels Of(DiscordGuildConfig config) => new(
            Link(config?.MemberFeedChannelId, ChannelLayout.FeedChannelName),
            Link(config?.AnnouncementsChannelId, ChannelLayout.AnnouncementsChannelName),
            Link(config?.BugReportsChannelId, Qa.QaText.BugReportsChannelName))
        {
            Welcome = Link(config?.WelcomeChannelId, ChannelLayout.WelcomeChannelName),
            Admin = Link(config?.AdminChannelId, ChannelLayout.AdminChannelName),
            AdminFeed = Link(config?.AdminFeedChannelId, ChannelLayout.AdminFeedChannelName),
            AdminUpdates = Link(config?.AdminUpdatesChannelId, ChannelLayout.AdminUpdatesChannelName)
        };

        private static string Link(string id, string name) => string.IsNullOrEmpty(id) ? $"#{name}" : $"<#{id}>";
    }
}
