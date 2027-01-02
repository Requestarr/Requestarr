using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;

namespace Requestarr.Core.Discord
{
    // Discord IDs Requestarr created or adopted in the server. Stored as text (snowflakes).
    public class DiscordGuildConfig : ModelBase
    {
        public string GuildId { get; set; }
        public string AdminRoleId { get; set; }
        public string AdminChannelId { get; set; }
        public string AdminQueueChannelId { get; set; }
        public string AdminPanelMessageId { get; set; }

        // The cards about requests whose trouble was over, which earlier versions left in the admin channel, are gone.
        public bool OldTroubleCardsGone { get; set; }

        // Who asked for what with /repair, /replace and /upgrade: the admins read it, and only Requestarr posts there.
        public string AdminFeedChannelId { get; set; }

        // What's new in each version, for the admins; empty while Discord won't let the bot make it, and the admin channel
        // has the cards. AdminCardsMoved: none are left in the admin channel from before.
        public string AdminUpdatesChannelId { get; set; }
        public bool AdminCardsMoved { get; set; }

        // The Requestarr Admin group (the admin channel, the admins' feed and their updates), the Requestarr Info group (welcome, announcements, feed, bug
        // reports and access blocked) and the Requestarr Users groups (every member's private channel, spilling into
        // "Requestarr Users 2", "3" and on). InfoCategoryId is empty until setup has put the groups in their order.
        public string AdminCategoryId { get; set; }
        public string InfoCategoryId { get; set; }
        public List<string> RequestCategoryIds { get; set; } = new();

        // The welcome channel everyone can read, and its one message with the access request button.
        public string WelcomeChannelId { get; set; }
        public string WelcomeMessageId { get; set; }

        // Someone who keeps pressing Request access gets the blocked role: it hides the welcome channel and
        // shows the blocked channel, with its one message.
        public string BlockedRoleId { get; set; }
        public string BlockedChannelId { get; set; }
        public string BlockedMessageId { get; set; }

        // The feed every member reads: a card for each title approved since it started.
        public string MemberFeedChannelId { get; set; }
        public DateTime? MemberFeedStarted { get; set; }

        // The admin-only feed of earlier versions, with requesters' names on its cards; empty once setup has deleted it.
        public string FeedChannelId { get; set; }

        // Every onboarded member holds the shared members role, which can read (not post in) the
        // announcements channel. AnnouncedVersion: production's and staging's versions whose cards were posted (Announced).
        public string MembersRoleId { get; set; }
        public string AnnouncementsChannelId { get; set; }
        public string AnnouncedVersion { get; set; }

        // QA and dev only: the admin-only Requestarr QA group, its QA checklist channel and the checklist's summary
        // card (the items keep their own).
        public string QaCategoryId { get; set; }
        public string QaChecklistChannelId { get; set; }
        public string QaChecklistSummaryMessageId { get; set; }

        // The bug reports channel members and admins read, and its one message with Report a problem.
        public string BugReportsChannelId { get; set; }
        public string BugReportsMessageId { get; set; }
    }

    public interface IDiscordGuildConfigRepository : IBasicRepository<DiscordGuildConfig>
    {
        DiscordGuildConfig FindByGuild(string guildId);
    }

    public class DiscordGuildConfigRepository : BasicRepository<DiscordGuildConfig>, IDiscordGuildConfigRepository
    {
        public DiscordGuildConfigRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public DiscordGuildConfig FindByGuild(string guildId)
        {
            return Query(c => c.GuildId == guildId).SingleOrDefault();
        }
    }
}
