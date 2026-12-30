using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Requestarr.Core.Discord.Gateway;

namespace Requestarr.Core.Discord
{
    // Names and permission overwrites for everything Requestarr creates in Discord.
    // @everyone's role ID equals the server ID.
    public static class ChannelLayout
    {
        // Automated checks only: a prefix on every name below, so checks running at the same time in one Discord server
        // each keep to their own channels, groups and roles. Empty in Requestarr itself. The test run sets it, and a local
        // test stack the automated run starts beside the dev stack takes it from REQUESTARR_DISCORD_NAME_PREFIX.
        public const string NamePrefixVariable = "REQUESTARR_DISCORD_NAME_PREFIX";

        public static string CheckLane { get; set; } = DevStackPrefix(Environment.GetEnvironmentVariable);

        // The prefix only a local test stack (REQUESTARR_DEV_STACK, which only docker/compose.yaml sets) may have.
        public static string DevStackPrefix(Func<string, string> variable) =>
            string.Equals(variable(Removals.DevFastVotes.DevStackVariable), "true", StringComparison.OrdinalIgnoreCase) ? variable(NamePrefixVariable) ?? string.Empty : string.Empty;

        public static string AdminChannelName => CheckLane + "requestarr-admin";
        public static string AdminFeedChannelName => CheckLane + "requestarr-admin-feed";
        public static string AdminUpdatesChannelName => CheckLane + "requestarr-admin-updates";
        public static string FeedChannelName => CheckLane + "requestarr-feed";
        public static string AnnouncementsChannelName => CheckLane + "requestarr-announcements";

        // Prefixed so it can't clash with a server's own welcome channel.
        public static string WelcomeChannelName => CheckLane + "requestarr-welcome";
        public static string BlockedChannelName => CheckLane + "requestarr-access-blocked";
        public static string MembersRoleName => CheckLane + "Requestarr Members";
        public static string BlockedRoleName => CheckLane + "Requestarr Blocked";

        // The admin channel, the admins' feed and their updates; then the channels that aren't one member's (welcome, announcements, feed, bug reports, access
        // blocked); then every member's private channel, spilling into "Requestarr Users 2", "3" and on. The users groups
        // were once the request groups: they are renamed in place, so nothing moves or loses messages.
        public static string AdminCategoryName => CheckLane + "Requestarr Admin";
        public static string InfoCategoryName => CheckLane + "Requestarr Info";
        public static string UsersCategoryName => CheckLane + "Requestarr Users";
        public static string OldRequestCategoryName => CheckLane + "Requestarr Requests";

        // QA and dev only: the QA checklist's own admin-only group.
        public static string QaCategoryName => CheckLane + "Requestarr QA";
        public static string UserChannelPrefix => CheckLane + "requests-";
        public const string ArchivedPrefix = "archived-";

        private const ChannelPermissions ReadWrite = ChannelPermissions.ViewChannel | ChannelPermissions.SendMessages | ChannelPermissions.ReadMessageHistory;
        private const ChannelPermissions ReadOnly = ChannelPermissions.ViewChannel | ChannelPermissions.ReadMessageHistory;
        private const ChannelPermissions NoPosting = ChannelPermissions.SendMessages | ChannelPermissions.Threads;
        private const ChannelPermissions Bot = ReadWrite | ChannelPermissions.EmbedLinks;

        // Every group: only the admin role and the bot see it. The admin channel follows its group and is exactly this, and
        // the other groups' channels add their own permissions on top.
        public static IReadOnlyList<PermissionOverwrite> Group(ulong guildId, ulong botUserId, ulong? adminRoleId) => AdminOnly(guildId, botUserId, adminRoleId);

        // The admins' feed and their updates: the admins read them; nobody but the bot posts.
        public static IReadOnlyList<PermissionOverwrite> AdminsRead(ulong guildId, ulong botUserId, ulong adminRoleId) => new List<PermissionOverwrite>
        {
            new(guildId, OverwriteTarget.Role, ChannelPermissions.None, ChannelPermissions.ViewChannel),
            new(botUserId, OverwriteTarget.Member, Bot, ChannelPermissions.None),
            new(adminRoleId, OverwriteTarget.Role, ReadOnly, NoPosting)
        };

        public static IReadOnlyList<PermissionOverwrite> AdminOnly(ulong guildId, ulong botUserId, ulong? adminRoleId)
        {
            var overwrites = new List<PermissionOverwrite>
            {
                new(guildId, OverwriteTarget.Role, ChannelPermissions.None, ChannelPermissions.ViewChannel),
                new(botUserId, OverwriteTarget.Member, Bot, ChannelPermissions.None)
            };

            if (adminRoleId.HasValue)
            {
                overwrites.Add(new PermissionOverwrite(adminRoleId.Value, OverwriteTarget.Role, ReadWrite, ChannelPermissions.None));
            }

            return overwrites;
        }

        // Every onboarded member (the shared members role) can read it but not post or start threads.
        // Admins and the bot post. Hidden from everyone else. The feed and the bug reports are the same.
        public static IReadOnlyList<PermissionOverwrite> Announcements(ulong guildId, ulong botUserId, ulong? adminRoleId, ulong membersRoleId)
        {
            var overwrites = AdminOnly(guildId, botUserId, adminRoleId).ToList();
            overwrites.Add(new PermissionOverwrite(membersRoleId, OverwriteTarget.Role, ChannelPermissions.ViewChannel | ChannelPermissions.ReadMessageHistory, ChannelPermissions.SendMessages | ChannelPermissions.Threads));

            return overwrites;
        }

        // Everyone in the server reads it; nobody but the bot posts or starts threads. Hidden from the blocked role.
        public static IReadOnlyList<PermissionOverwrite> Welcome(ulong guildId, ulong botUserId, ulong? adminRoleId, ulong blockedRoleId)
        {
            var overwrites = new List<PermissionOverwrite>
            {
                new(guildId, OverwriteTarget.Role, ReadOnly, NoPosting),
                new(botUserId, OverwriteTarget.Member, Bot, ChannelPermissions.None),
                new(blockedRoleId, OverwriteTarget.Role, ChannelPermissions.None, ChannelPermissions.ViewChannel)
            };

            if (adminRoleId.HasValue)
            {
                overwrites.Add(new PermissionOverwrite(adminRoleId.Value, OverwriteTarget.Role, ReadOnly, NoPosting));
            }

            return overwrites;
        }

        // Only the blocked role (and the admins) read it; nobody but the bot posts.
        public static IReadOnlyList<PermissionOverwrite> Blocked(ulong guildId, ulong botUserId, ulong? adminRoleId, ulong blockedRoleId)
        {
            var overwrites = new List<PermissionOverwrite>
            {
                new(guildId, OverwriteTarget.Role, ChannelPermissions.None, ChannelPermissions.ViewChannel),
                new(botUserId, OverwriteTarget.Member, Bot, ChannelPermissions.None),
                new(blockedRoleId, OverwriteTarget.Role, ReadOnly, NoPosting)
            };

            if (adminRoleId.HasValue)
            {
                overwrites.Add(new PermissionOverwrite(adminRoleId.Value, OverwriteTarget.Role, ReadOnly, NoPosting));
            }

            return overwrites;
        }

        // Visible only to the member (named directly, so no role of their own is needed: Discord allows only 250 roles), the
        // admin role (the server owner always sees everything), and the bot. A locked channel stays readable for the member
        // but they cannot post.
        public static IReadOnlyList<PermissionOverwrite> UserChannel(ulong guildId, ulong botUserId, ulong? adminRoleId, ulong memberId, bool locked)
        {
            var overwrites = AdminOnly(guildId, botUserId, adminRoleId).ToList();

            overwrites.Add(locked
                ? new PermissionOverwrite(memberId, OverwriteTarget.Member, ChannelPermissions.ViewChannel | ChannelPermissions.ReadMessageHistory, ChannelPermissions.SendMessages)
                : new PermissionOverwrite(memberId, OverwriteTarget.Member, ReadWrite, ChannelPermissions.None));

            return overwrites;
        }

        public static string UserChannelName(string username) => Truncate(UserChannelPrefix + Slug(username), DiscordLimits.ChannelNameLength);

        public static string UserChannelTopic(string displayName) => $"Requestarr requests for {displayName}";

        public static string ArchivedName(string channelName) => Truncate(ArchivedPrefix + channelName, DiscordLimits.ChannelNameLength);

        // The first users group's name, and the numbered names groups made before they took names from CategoryNames.
        public static string CategoryName(int index) => index <= 1 ? UsersCategoryName : $"{UsersCategoryName} {index}";

        // A later users group: "Requestarr Users · Rivendell".
        public static string NamedCategory(string name) => $"{NamedCategoryPrefix}{name}";

        public static string NamedCategoryPrefix => UsersCategoryName + " · ";

        public static string Slug(string username)
        {
            var builder = new StringBuilder();

            foreach (var c in (username ?? string.Empty).ToLowerInvariant())
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                {
                    builder.Append(c);
                }
                else if ((c == '-' || c == '_' || c == '.' || c == ' ') && builder.Length > 0 && builder[^1] != '-')
                {
                    builder.Append('-');
                }
            }

            var slug = builder.ToString().Trim('-');

            return slug.Length == 0 ? "user" : slug;
        }

        private static string Truncate(string value, int max) => value.Length <= max ? value : value.Substring(0, max).TrimEnd('-');
    }
}
