using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using Requestarr.Core.Audit;
using Requestarr.Core.Discord.Gateway;

namespace Requestarr.Core.Discord
{
    public interface IGuildSetupService
    {
        Task<DiscordGuildConfig> EnsureAsync();
        DiscordGuildConfig GetConfig();
        Task<ulong> GetCategoryWithRoomAsync();

        // How many more members' channels fit in the server (Discord's channel limit, less a little headroom).
        Task<int> MembersThatFitAsync();

        // The resolved admin role (provisioned ID, existing role by name, or the one Requestarr created).
        ulong? AdminRoleId { get; }

        // The shared role every onboarded member holds; it can read the announcements channel.
        ulong? MembersRoleId { get; }
        ulong? AnnouncementsChannelId { get; }
        ulong? BlockedRoleId { get; }

        // Discord wouldn't let the bot make the admins' updates channel.
        bool IsUpdatesChannelRefused { get; }

        // A live check on dev tries the QA checklist out in a channel of its own, then removes it with what's in it.
        Task EnsureQaChecklistAsync();
        Task RemoveQaChecklistAsync();
    }

    // Makes sure the three channel groups exist with what belongs in them: Requestarr Admin (the admin channel),
    // Requestarr Info (the welcome, announcements, feed, bug reports and blocked channels) and Requestarr Users (every
    // member's private channel), plus the members and blocked roles. Existing ones are reused (by stored ID, provisioned
    // ID, then name), moved into their group if they're elsewhere (messages kept), and only missing ones are created.
    public class GuildSetupService : IGuildSetupService
    {
        private readonly IDiscordGuildGateway _gateway;
        private readonly IDiscordSettingsStore _settings;
        private readonly IDiscordGuildConfigRepository _repository;
        private readonly Users.IRequestarrUserRepository _users;
        private readonly IAuditService _audit;
        private readonly Announcements.IReleaseEnvironment _environment;
        private readonly Logger _logger;

        public GuildSetupService(IDiscordGuildGateway gateway, IDiscordSettingsStore settings, IDiscordGuildConfigRepository repository, Users.IRequestarrUserRepository users, IAuditService audit, Announcements.IReleaseEnvironment environment, Logger logger)
        {
            _environment = environment;
            _gateway = gateway;
            _settings = settings;
            _repository = repository;
            _users = users;
            _audit = audit;
            _logger = logger;
        }

        // Picks a new users group's name; tests set their own to know which.
        public Random NameRandom { get; set; } = Random.Shared;

        public ulong? AdminRoleId => ulong.TryParse(GetConfig()?.AdminRoleId, out var id) ? id : _settings.Current.AdminRoleId;

        public ulong? MembersRoleId => Parse(GetConfig()?.MembersRoleId);

        public ulong? AnnouncementsChannelId => Parse(GetConfig()?.AnnouncementsChannelId);

        public ulong? BlockedRoleId => Parse(GetConfig()?.BlockedRoleId);

        public bool IsUpdatesChannelRefused { get; private set; }

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        public DiscordGuildConfig GetConfig()
        {
            return _repository.FindByGuild(_gateway.GuildId.ToString());
        }

        public async Task<DiscordGuildConfig> EnsureAsync()
        {
            var settings = _settings.Current;
            var config = GetConfig() ?? new DiscordGuildConfig { GuildId = _gateway.GuildId.ToString() };

            var adminRoleId = await EnsureAdminRoleAsync(settings, config);
            config.AdminRoleId = adminRoleId.ToString();
            var group = ChannelLayout.Group(_gateway.GuildId, _gateway.BotUserId, adminRoleId);

            await EnsureAdminGroupAsync(config, settings, group);
            await EnsureAdminFeedAsync(config, adminRoleId);
            await EnsureAdminUpdatesAsync(config, adminRoleId);

            // QA only: the QA checklist, admin-only, in a Requestarr QA group of its own, so testing stays apart from
            // running the server. The dev server had one until November 20, 2026: it goes.
            if (Qa.QaChecklist.HasChecklist(_environment))
            {
                await EnsureQaGroupAsync(config, group);
            }
            else if (_environment.VersionPosts == Announcements.VersionPostMode.CurrentOnly)
            {
                await RemoveQaGroupAsync(config);
            }

            // One shared role for every member (it costs one of the server's 250 roles, not one each) reads the
            // announcements channel; only admins and the bot post there. Another hides the welcome channel from
            // someone blocked for spamming its buttons.
            var membersRole = await EnsureRoleAsync(config.MembersRoleId, ChannelLayout.MembersRoleName, "discord.members-role.create");
            config.MembersRoleId = membersRole.ToString();
            var blockedRole = await EnsureRoleAsync(config.BlockedRoleId, ChannelLayout.BlockedRoleName, "discord.blocked-role.create");
            config.BlockedRoleId = blockedRole.ToString();

            // The Requestarr Users groups: the request groups from before, renamed in place.
            config.RequestCategoryIds = await EnsureUsersGroupsAsync(config, settings, adminRoleId);
            _repository.Upsert(config);

            await EnsureInfoGroupAsync(config, group, adminRoleId, membersRole, blockedRole);
            _repository.Upsert(config);
            await RetireAdminFeedAsync(config);

            config = await ReturnMemberChannelsAsync(config);
            await RemoveOldRequestGroupAsync(config);

            return config;
        }

        // The Requestarr Info group: what isn't one member's. Each channel has permissions of its own, so moving one here
        // from the group it was in before never shows it to anyone else.
        private async Task EnsureInfoGroupAsync(DiscordGuildConfig config, IReadOnlyList<PermissionOverwrite> group, ulong adminRoleId, ulong membersRole, ulong blockedRole)
        {
            var infoGroup = await EnsureGroupAsync(config.InfoCategoryId, ChannelLayout.InfoCategoryName, group);
            var welcome = ChannelLayout.Welcome(_gateway.GuildId, _gateway.BotUserId, adminRoleId, blockedRole);
            var members = ChannelLayout.Announcements(_gateway.GuildId, _gateway.BotUserId, adminRoleId, membersRole);
            var blocked = ChannelLayout.Blocked(_gateway.GuildId, _gateway.BotUserId, adminRoleId, blockedRole);
            var before = InfoChannels(config);

            config.WelcomeChannelId = (await EnsureChannelAsync(infoGroup, config.WelcomeChannelId, new NewChannel(ChannelLayout.WelcomeChannelName, DiscordText.WelcomeChannelTopic, "discord.welcome-channel.create"), welcome)).ToString();
            config.AnnouncementsChannelId = (await EnsureChannelAsync(infoGroup, config.AnnouncementsChannelId, new NewChannel(ChannelLayout.AnnouncementsChannelName, DiscordText.AnnouncementsChannelTopic, "discord.announcements-channel.create"), members)).ToString();
            await EnsureMemberFeedAsync(config, infoGroup, members, membersRole);

            // Bug reports: members and admins read it and press Report a problem; nobody types in it.
            config.BugReportsChannelId = (await EnsureChannelAsync(infoGroup, config.BugReportsChannelId, new NewChannel(Qa.QaText.BugReportsChannelName, Qa.QaText.BugReportsChannelTopic, "discord.bug-reports-channel.create"), members)).ToString();
            config.BlockedChannelId = (await EnsureChannelAsync(infoGroup, config.BlockedChannelId, new NewChannel(ChannelLayout.BlockedChannelName, DiscordText.BlockedChannelTopic, "discord.blocked-channel.create"), blocked)).ToString();

            var hasNew = config.InfoCategoryId != infoGroup.ToString() || !before.SequenceEqual(InfoChannels(config));

            // Put in order only when something new came, so an order the admin chose later stays.
            if (hasNew && await TryOrderAsync(config, infoGroup))
            {
                config.InfoCategoryId = infoGroup.ToString();
            }
        }

        // In the order they're listed in.
        private static IReadOnlyList<string> InfoChannels(DiscordGuildConfig config) =>
            new[] { config.WelcomeChannelId, config.AnnouncementsChannelId, config.MemberFeedChannelId, config.BugReportsChannelId, config.BlockedChannelId };

        // False when Discord refused: everything works out of order too.
        private async Task<bool> TryOrderAsync(DiscordGuildConfig config, ulong infoGroup)
        {
            try
            {
                await _gateway.OrderChannelsAsync(new[] { ulong.Parse(config.AdminCategoryId), infoGroup }.Concat(config.RequestCategoryIds.Select(ulong.Parse)).ToList());
                await _gateway.OrderChannelsAsync(InfoChannels(config).Select(ulong.Parse).ToList());
                return true;
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Requestarr's channel groups could not be put in order");
                return false;
            }
        }

        // The feed members read. The admin feed of earlier versions had the same name and has requesters' names in it, so
        // only a feed members can read already is ever taken over; otherwise a new one is made.
        private async Task EnsureMemberFeedAsync(DiscordGuildConfig config, ulong infoGroup, IReadOnlyList<PermissionOverwrite> layout, ulong membersRole)
        {
            var feed = await ExistingOrNull(Parse(config.MemberFeedChannelId)) ?? await FindMemberFeedAsync(config, membersRole);
            feed = await EnsureChannelAsync(infoGroup, feed, new NewChannel(ChannelLayout.FeedChannelName, DiscordText.FeedChannelTopic, "discord.feed-channel.create"), layout);

            if (config.MemberFeedChannelId != feed.ToString())
            {
                config.MemberFeedChannelId = feed.ToString();
                config.MemberFeedStarted = Clock();
            }
        }

        private async Task<ulong?> FindMemberFeedAsync(DiscordGuildConfig config, ulong membersRole)
        {
            foreach (var channel in await FeedsAsync())
            {
                if (channel.Id.ToString() != config.FeedChannelId && await _gateway.ChannelExistsAsync(channel.Id) && await CanReadAsync(membersRole, channel.Id))
                {
                    return channel.Id;
                }
            }

            return null;
        }

        private async Task<IEnumerable<GuildTextChannel>> FeedsAsync() =>
            (await _gateway.GetTextChannelsAsync()).Where(c => string.Equals(c.Name, ChannelLayout.FeedChannelName, StringComparison.OrdinalIgnoreCase));

        private async Task<bool> CanReadAsync(ulong role, ulong channelId) =>
            (await _gateway.GetChannelOverwritesAsync(channelId)).Any(o => o.TargetId == role && o.Allow.HasFlag(ChannelPermissions.ViewChannel));

        // The admin feed of earlier versions goes, now that the members' feed is there: by its stored ID, or by name in the
        // admin group when Requestarr was set up again. One Discord won't delete stays the admins' and is tried again.
        private async Task RetireAdminFeedAsync(DiscordGuildConfig config)
        {
            var old = await ExistingOrNull(Parse(config.FeedChannelId)) ??
                      (await FeedsAsync()).FirstOrDefault(c => c.CategoryId?.ToString() == config.AdminCategoryId && c.Id.ToString() != config.MemberFeedChannelId)?.Id;

            try
            {
                if (old != null && await _gateway.ChannelExistsAsync(old.Value))
                {
                    await _gateway.DeleteChannelAsync(old.Value);
                    _logger.Info("Removed the admin feed: what needs an admin is in the admin channel");
                    _audit.Record(Actor.System, "discord.admin-feed.delete", "channel", old.ToString());
                }

                config.FeedChannelId = null;
                _repository.Upsert(config);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "The old admin feed could not be removed; the next start tries again");
            }
        }

        // The Requestarr Admin group: its permissions are set once, and the admin channel follows them.
        private async Task EnsureAdminGroupAsync(DiscordGuildConfig config, DiscordSettings settings, IReadOnlyList<PermissionOverwrite> group)
        {
            var adminGroup = await EnsureGroupAsync(config.AdminCategoryId, ChannelLayout.AdminCategoryName, group);
            config.AdminCategoryId = adminGroup.ToString();

            var adminChannel = await ExistingOrNull(Parse(config.AdminChannelId)) ??
                               await ExistingOrNull(settings.AdminChannelId) ??
                               await _gateway.FindTextChannelAsync(ChannelLayout.AdminChannelName);

            if (adminChannel == null)
            {
                adminChannel = await _gateway.CreateTextChannelAsync(ChannelLayout.AdminChannelName, adminGroup, "Requestarr admin commands and approvals", group);
                _logger.Info("Created Discord admin channel {0}", adminChannel);
                _audit.Record(Actor.System, "discord.admin-channel.create", "channel", adminChannel.ToString());
            }

            await PlaceAsync(adminChannel.Value, adminGroup, group);
            config.AdminChannelId = adminChannel.ToString();
            config.AdminQueueChannelId = adminChannel.ToString();
        }

        // The admins' feed, below the admin channel. A channel of an earlier version has another name, and is never taken for it.
        private async Task EnsureAdminFeedAsync(DiscordGuildConfig config, ulong adminRoleId)
        {
            var layout = ChannelLayout.AdminsRead(_gateway.GuildId, _gateway.BotUserId, adminRoleId);
            var wanted = new NewChannel(ChannelLayout.AdminFeedChannelName, DiscordText.AdminFeedChannelTopic, "discord.admin-feed-channel.create");

            config.AdminFeedChannelId = (await EnsureChannelAsync(ulong.Parse(config.AdminCategoryId), config.AdminFeedChannelId, wanted, layout)).ToString();
        }

        // What's new in each version, below the feed. The admin channel keeps the cards while Discord refuses this one, so
        // nothing else stops for it.
        private async Task EnsureAdminUpdatesAsync(DiscordGuildConfig config, ulong adminRoleId)
        {
            var layout = ChannelLayout.AdminsRead(_gateway.GuildId, _gateway.BotUserId, adminRoleId);
            var wanted = new NewChannel(ChannelLayout.AdminUpdatesChannelName, DiscordText.AdminUpdatesChannelTopic, "discord.admin-updates-channel.create");
            var before = config.AdminUpdatesChannelId;

            try
            {
                config.AdminUpdatesChannelId = (await EnsureChannelAsync(ulong.Parse(config.AdminCategoryId), before, wanted, layout)).ToString();
                IsUpdatesChannelRefused = false;
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "The admins' updates channel could not be set up; the next start tries again");
                config.AdminUpdatesChannelId = (await ExistingOrNull(Parse(before)))?.ToString();
                IsUpdatesChannelRefused = config.AdminUpdatesChannelId == null;
            }

            // Put in order only when it's new, so an order the admin chose later stays.
            if (config.AdminUpdatesChannelId != null && config.AdminUpdatesChannelId != before)
            {
                await OrderAdminChannelsAsync(new[] { config.AdminChannelId, config.AdminFeedChannelId, config.AdminUpdatesChannelId });
            }
        }

        private async Task OrderAdminChannelsAsync(IEnumerable<string> channels)
        {
            try
            {
                await _gateway.OrderChannelsAsync(channels.Select(ulong.Parse).ToList());
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "The admins' channels could not be put in order");
            }
        }

        // The Requestarr QA group and its checklist channel. An existing checklist channel moves there with its cards,
        // and a new (or different) one is posted again.
        private async Task EnsureQaGroupAsync(DiscordGuildConfig config, IReadOnlyList<PermissionOverwrite> group)
        {
            var qaGroup = await EnsureGroupAsync(config.QaCategoryId, ChannelLayout.QaCategoryName, group);
            config.QaCategoryId = qaGroup.ToString();

            var checklist = await ExistingOrNull(Parse(config.QaChecklistChannelId)) ?? await _gateway.FindTextChannelAsync(Qa.QaText.ChecklistChannelName);

            if (checklist == null)
            {
                checklist = await _gateway.CreateTextChannelAsync(Qa.QaText.ChecklistChannelName, qaGroup, Qa.QaText.ChecklistChannelTopic, group);
                _logger.Info("Created Discord QA checklist channel {0}", checklist);
                _audit.Record(Actor.System, "discord.qa-checklist-channel.create", "channel", checklist.ToString());
            }

            await PlaceAsync(checklist.Value, qaGroup, group);

            if (config.QaChecklistChannelId != checklist.ToString())
            {
                config.QaChecklistChannelId = checklist.ToString();
                config.QaChecklistSummaryMessageId = null;
            }
        }

        public async Task EnsureQaChecklistAsync()
        {
            var config = GetConfig();
            await EnsureQaGroupAsync(config, ChannelLayout.Group(_gateway.GuildId, _gateway.BotUserId, ulong.Parse(config.AdminRoleId)));
            _repository.Upsert(config);
        }

        public async Task RemoveQaChecklistAsync()
        {
            var config = GetConfig();
            await RemoveQaGroupAsync(config);
            _repository.Upsert(config);
        }

        // The checklist channel with its cards, then the Requestarr QA group once nothing else is in it.
        private async Task RemoveQaGroupAsync(DiscordGuildConfig config)
        {
            var checklist = await ExistingOrNull(Parse(config.QaChecklistChannelId)) ?? await _gateway.FindTextChannelAsync(Qa.QaText.ChecklistChannelName);

            if (checklist != null)
            {
                await _gateway.DeleteChannelAsync(checklist.Value);
                _logger.Info("Removed the QA checklist channel: only the QA server has one");
                _audit.Record(Actor.System, "discord.qa-checklist-channel.delete", "channel", checklist.ToString());
            }

            var qaGroup = await ExistingOrNull(Parse(config.QaCategoryId)) ?? await _gateway.FindCategoryAsync(ChannelLayout.QaCategoryName);

            if (qaGroup != null && await _gateway.IsCategoryEmptyAsync(qaGroup.Value))
            {
                await _gateway.DeleteChannelAsync(qaGroup.Value);
                _logger.Info("Removed the empty '{0}' group", ChannelLayout.QaCategoryName);
                _audit.Record(Actor.System, "discord.category.delete", "channel", qaGroup.ToString(), ChannelLayout.QaCategoryName);
            }

            config.QaChecklistChannelId = null;
            config.QaChecklistSummaryMessageId = null;
            config.QaCategoryId = null;
        }

        // A group found again (stored ID, then name) or created, with exactly these permissions.
        private async Task<ulong> EnsureGroupAsync(string storedId, string name, IReadOnlyList<PermissionOverwrite> group)
        {
            var groupId = await ExistingOrNull(Parse(storedId)) ?? await _gateway.FindCategoryAsync(name);

            if (groupId == null)
            {
                groupId = await _gateway.CreateCategoryAsync(name, group);
                _logger.Info("Created Discord group '{0}' ({1})", name, groupId);
                _audit.Record(Actor.System, "discord.category.create", "channel", groupId.ToString(), name);
            }

            await SyncOverwrites(groupId.Value, group);
            return groupId.Value;
        }

        // Members' channels left outside the users groups (a group was deleted, so Discord put them at the top level)
        // go back in: the ones Requestarr knows, and any loose one with a request channel's name, live or archived,
        // even when the database doesn't know it (a reset, a new install with the channels kept). Returns the
        // configuration as the moves left it.
        private async Task<DiscordGuildConfig> ReturnMemberChannelsAsync(DiscordGuildConfig config)
        {
            var known = _users.All().Where(u => u.PrivateChannelId != null).Select(u => u.PrivateChannelId).ToHashSet();
            var textChannels = await _gateway.GetTextChannelsAsync();

            foreach (var channel in textChannels)
            {
                var memberChannel = known.Contains(channel.Id.ToString()) ||
                                    channel.Name.StartsWith(ChannelLayout.UserChannelPrefix) ||
                                    channel.Name.StartsWith(ChannelLayout.ArchivedPrefix + ChannelLayout.UserChannelPrefix);
                var loose = channel.CategoryId == null || !await _gateway.ChannelExistsAsync(channel.CategoryId.Value);

                if (memberChannel && (loose || (known.Contains(channel.Id.ToString()) && !config.RequestCategoryIds.Contains(channel.CategoryId?.ToString()))))
                {
                    await _gateway.MoveChannelAsync(channel.Id, await GetCategoryWithRoomAsync());
                    config = GetConfig();
                    _logger.Info("Moved #{0} back into the {1} group", channel.Name, ChannelLayout.UsersCategoryName);
                }
            }

            return config;
        }

        // The old request group, if one is left over and empty, goes.
        private async Task RemoveOldRequestGroupAsync(DiscordGuildConfig config)
        {
            if (await _gateway.FindCategoryAsync(ChannelLayout.OldRequestCategoryName) is { } old && !config.RequestCategoryIds.Contains(old.ToString()) &&
                await _gateway.IsCategoryEmptyAsync(old))
            {
                await _gateway.DeleteChannelAsync(old);
                _logger.Info("Removed the empty '{0}' group", ChannelLayout.OldRequestCategoryName);
                _audit.Record(Actor.System, "discord.category.delete", "channel", old.ToString(), ChannelLayout.OldRequestCategoryName);
            }
        }

        // The users groups in order, each named for its place and admin-only; the first is created if there's none.
        private async Task<List<string>> EnsureUsersGroupsAsync(DiscordGuildConfig config, DiscordSettings settings, ulong adminRoleId)
        {
            var groups = new List<string>();

            foreach (var id in config.RequestCategoryIds ?? new List<string>())
            {
                if (await ExistingOrNull(Parse(id)) is { } existing)
                {
                    groups.Add(existing.ToString());
                }
            }

            if (!groups.Any())
            {
                var found = await ExistingOrNull(settings.RequestCategoryId) ??
                            await _gateway.FindCategoryAsync(ChannelLayout.UsersCategoryName) ??
                            await _gateway.FindCategoryAsync(ChannelLayout.OldRequestCategoryName) ??
                            await CreateCategoryAsync(1);

                groups.Add(found.ToString());
            }

            // Only the first group's name is Requestarr's to keep: later ones keep the name they were made with (a numbered one
            // from before, or one from CategoryNames). Discord allows only a couple of renames per channel every ten minutes:
            // rename only when needed.
            var first = ulong.Parse(groups[0]);

            if (await _gateway.FindCategoryAsync(ChannelLayout.UsersCategoryName) != first)
            {
                await _gateway.RenameChannelAsync(first, ChannelLayout.UsersCategoryName);
                _logger.Info("Renamed group {0} to '{1}'", first, ChannelLayout.UsersCategoryName);
            }

            foreach (var id in groups)
            {
                await SyncOverwrites(ulong.Parse(id), ChannelLayout.Group(_gateway.GuildId, _gateway.BotUserId, adminRoleId));
            }

            return groups;
        }

        private record NewChannel(string Name, string Topic, string AuditAction);

        // A channel with permissions of its own, found again by its stored ID, then by name.
        private async Task<ulong> EnsureChannelAsync(ulong groupId, string storedId, NewChannel wanted, IReadOnlyList<PermissionOverwrite> layout) =>
            await EnsureChannelAsync(groupId, await ExistingOrNull(Parse(storedId)) ?? await _gateway.FindTextChannelAsync(wanted.Name), wanted, layout);

        // Created when there's none, moved into the group if it isn't there, with its own permissions.
        private async Task<ulong> EnsureChannelAsync(ulong groupId, ulong? channel, NewChannel wanted, IReadOnlyList<PermissionOverwrite> layout)
        {
            var (name, topic, auditAction) = wanted;

            if (channel == null)
            {
                channel = await _gateway.CreateTextChannelAsync(name, groupId, topic, layout);
                _logger.Info("Created Discord channel {0} ({1})", name, channel);
                _audit.Record(Actor.System, auditAction, "channel", channel.ToString());
                return channel.Value;
            }

            if (await _gateway.GetChannelCategoryAsync(channel.Value) != groupId)
            {
                await _gateway.MoveChannelAsync(channel.Value, groupId);
                _logger.Info("Moved {0} into its group", name);
            }

            // A topic Requestarr has reworded since the channel was made.
            await _gateway.SetChannelTopicAsync(channel.Value, topic);
            await SyncOverwrites(channel.Value, layout);
            return channel.Value;
        }

        // Puts a channel in its group with exactly the group's permissions.
        private async Task PlaceAsync(ulong channelId, ulong groupId, IReadOnlyList<PermissionOverwrite> group)
        {
            if (await _gateway.GetChannelCategoryAsync(channelId) != groupId)
            {
                await _gateway.MoveChannelAsync(channelId, groupId);
            }

            await SyncOverwrites(channelId, group);
        }

        // Request channels spill into a new category once one holds Discord's 50-channel maximum.
        public async Task<ulong> GetCategoryWithRoomAsync()
        {
            var config = GetConfig() ?? await EnsureAsync();

            foreach (var id in config.RequestCategoryIds)
            {
                var categoryId = ulong.Parse(id);

                if (await _gateway.ChannelExistsAsync(categoryId) && await _gateway.GetChannelCountInCategoryAsync(categoryId) < DiscordLimits.ChannelsPerCategory)
                {
                    return categoryId;
                }
            }

            var created = await CreateCategoryAsync(config.RequestCategoryIds.Count + 1);
            config.RequestCategoryIds.Add(created.ToString());
            _repository.Upsert(config);

            return created;
        }

        public async Task<int> MembersThatFitAsync()
        {
            var config = GetConfig() ?? await EnsureAsync();
            var room = 0;

            foreach (var id in config.RequestCategoryIds.Select(ulong.Parse))
            {
                if (await _gateway.ChannelExistsAsync(id))
                {
                    room += DiscordLimits.ChannelsPerCategory - await _gateway.GetChannelCountInCategoryAsync(id);
                }
            }

            var free = DiscordLimits.ChannelsPerServer - DiscordLimits.ChannelHeadroom - await _gateway.GetChannelCountAsync();
            return DiscordLimits.MembersThatFit(free, room);
        }

        private async Task<ulong> CreateCategoryAsync(int index)
        {
            var name = index <= 1 ? ChannelLayout.UsersCategoryName : await NewGroupNameAsync(index);
            var id = await _gateway.CreateCategoryAsync(name, ChannelLayout.AdminOnly(_gateway.GuildId, _gateway.BotUserId, AdminRoleId));

            _logger.Info("Created Discord category '{0}' ({1})", name, id);
            _audit.Record(Actor.System, "discord.category.create", "channel", id.ToString(), name);

            return id;
        }

        // A name from CategoryNames the server doesn't have yet; numbered once every one is taken.
        private async Task<string> NewGroupNameAsync(int index)
        {
            var prefix = ChannelLayout.NamedCategoryPrefix;
            var taken = (await _gateway.GetCategoryNamesAsync())
                .Where(n => n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Select(n => n.Substring(prefix.Length))
                .ToList();

            return CategoryNames.Pick(taken, NameRandom) is { } picked ? ChannelLayout.NamedCategory(picked) : ChannelLayout.CategoryName(index);
        }

        // Provisioned role ID if it exists, else a role with the configured name, else create it.
        // New roles are created at the bottom of the role list, below the bot's own role.
        private async Task<ulong> EnsureAdminRoleAsync(DiscordSettings settings, DiscordGuildConfig config)
        {
            if (settings.AdminRoleId.HasValue && await _gateway.RoleExistsAsync(settings.AdminRoleId.Value))
            {
                return settings.AdminRoleId.Value;
            }

            if (ulong.TryParse(config.AdminRoleId, out var stored) && await _gateway.RoleExistsAsync(stored))
            {
                return stored;
            }

            var name = string.IsNullOrWhiteSpace(settings.AdminRoleName) ? DiscordSettings.DefaultAdminRoleName : settings.AdminRoleName;
            var existing = await _gateway.FindRoleAsync(name);

            if (existing.HasValue)
            {
                return existing.Value;
            }

            var created = await _gateway.CreateRoleAsync(name);
            _logger.Info("Created Discord admin role '{0}' ({1})", name, created);
            _audit.Record(Actor.System, "discord.admin-role.create", "role", created.ToString(), name);

            return created;
        }

        private async Task<ulong> EnsureRoleAsync(string storedId, string name, string auditAction)
        {
            if (ulong.TryParse(storedId, out var stored) && await _gateway.RoleExistsAsync(stored))
            {
                return stored;
            }

            var existing = await _gateway.FindRoleAsync(name);

            if (existing.HasValue)
            {
                return existing.Value;
            }

            var created = await _gateway.CreateRoleAsync(name);
            _logger.Info("Created Discord role '{0}' ({1})", name, created);
            _audit.Record(Actor.System, auditAction, "role", created.ToString(), name);

            return created;
        }

        // Makes a channel's permissions exactly these (a channel that follows its group, or one Requestarr owns).
        private async Task SyncOverwrites(ulong channelId, IReadOnlyList<PermissionOverwrite> wanted)
        {
            var overwrites = await _gateway.GetChannelOverwritesAsync(channelId);

            if (overwrites.Count != wanted.Count || wanted.Any(w => !overwrites.Contains(w)))
            {
                await _gateway.SetChannelOverwritesAsync(channelId, wanted);
            }
        }

        private async Task<ulong?> ExistingOrNull(ulong? channelId)
        {
            return channelId.HasValue && await _gateway.ChannelExistsAsync(channelId.Value) ? channelId : null;
        }

        private static ulong? Parse(string id) => ulong.TryParse(id, out var value) ? value : null;
    }
}
