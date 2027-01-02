using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Discord.Interactions;

namespace Requestarr.Core.Discord.Gateway
{
    // JoinedAt: when they joined this server; null for someone not in it.
    // BannerUrl and AccentColor (#RRGGBB): the profile's banner and colour, which only Discord's user lookup (GetUserAsync)
    // gives; null from anything else, or when the person has none.
    public record GuildMember(ulong Id, string Username, string DisplayName, string AvatarUrl, bool IsBot, IReadOnlyList<ulong> RoleIds, DateTimeOffset? JoinedAt = null,
                              string BannerUrl = null, string AccentColor = null);

    [Flags]
    public enum ChannelPermissions
    {
        None = 0,
        ViewChannel = 1,
        SendMessages = 2,
        ReadMessageHistory = 4,
        EmbedLinks = 8,

        // Creating public or private threads and posting in them.
        Threads = 16
    }

    public enum OverwriteTarget
    {
        Role,
        Member
    }

    // A text channel in the server: its name and the group it's in (null at the top level).
    public record GuildTextChannel(ulong Id, string Name, ulong? CategoryId);

    public record PermissionOverwrite(ulong TargetId, OverwriteTarget TargetType, ChannelPermissions Allow, ChannelPermissions Deny);

    // A message as Requestarr reads it back: its text, its first embed's title and description (version cards), and
    // its buttons' and menus' custom IDs (which panel it is).
    // Labels: its buttons' labels, in order. IsCards: it uses the newer layout (cards).
    public record ChannelMessage(ulong Id, string Content, string EmbedTitle = null, string EmbedDescription = null, IReadOnlyList<string> CustomIds = null, IReadOnlyList<string> Labels = null, bool IsCards = false)
    {
        public string EmbedFooter { get; init; }

        public bool Has(string route) => CustomIds != null && CustomIds.Any(id => id == route || id.StartsWith(route + ":"));
    }

    // Messages sent, edited and deleted in Discord right now, whatever a member has open (IHeldUpdates decides when).
    public interface IDirectMessages
    {
        bool IsConnected { get; }

        Task<ulong> SendNowAsync(ulong channelId, InteractionReply message);
        Task<bool> EditNowAsync(ulong channelId, ulong messageId, InteractionReply message);
        Task<bool> DeleteNowAsync(ulong channelId, ulong messageId);
    }

    // Operations Requestarr performs in its one Discord server. Implemented over Discord.Net
    // for the live bot and in memory for tests, so all rules are testable without Discord.
    public interface IDiscordGuildGateway
    {
        bool IsConnected { get; }

        // Pin Messages (1 << 51) is separate from Manage Messages; without it panels are posted unpinned.
        bool CanPinMessages { get; }
        ulong GuildId { get; }
        ulong BotUserId { get; }
        ulong OwnerId { get; }

        Task<GuildMember> GetMemberAsync(ulong userId);

        // Any Discord user by ID (their username, global name and picture), in this server or not; null when there's none.
        Task<GuildMember> GetUserAsync(ulong userId);

        // Everyone in the server, bots too.
        Task<IReadOnlyList<GuildMember>> GetMembersAsync();

        // The server's roles by ID, without @everyone.
        Task<IReadOnlyDictionary<ulong, string>> GetRoleNamesAsync();

        // Every channel in the server, categories and voice channels included, as Discord's 500-channel limit counts them.
        Task<int> GetChannelCountAsync();

        // The names of the server's categories.
        Task<IReadOnlyList<string>> GetCategoryNamesAsync();

        Task<bool> ChannelExistsAsync(ulong channelId);
        Task<ulong?> FindCategoryAsync(string name);
        Task<ulong?> FindTextChannelAsync(string name);
        Task<int> GetChannelCountInCategoryAsync(ulong categoryId);

        // Whether a group holds no channels, from Discord (not the bot's copy, which can trail a deletion).
        Task<bool> IsCategoryEmptyAsync(ulong categoryId);

        // Every text channel in the server, as the bot last heard from Discord. A channel's group may be one since
        // deleted: check it exists.
        Task<IReadOnlyList<GuildTextChannel>> GetTextChannelsAsync();

        // The group (category) a channel sits in; null when it's in none or is gone.
        Task<ulong?> GetChannelCategoryAsync(ulong channelId);

        // Moves a channel into a group, keeping its messages and its own permissions.
        Task MoveChannelAsync(ulong channelId, ulong categoryId);

        // Puts these channels of one group (or these groups) in this order, in the places they hold between them; the
        // server's other channels and groups stay where they are.
        Task OrderChannelsAsync(IReadOnlyList<ulong> inOrder);

        // Sets a channel's topic (the line under its name) when it says something else.
        Task SetChannelTopicAsync(ulong channelId, string topic);
        Task<ulong> CreateCategoryAsync(string name, IReadOnlyList<PermissionOverwrite> overwrites);
        Task<ulong> CreateTextChannelAsync(string name, ulong? categoryId, string topic, IReadOnlyList<PermissionOverwrite> overwrites);
        Task SetChannelOverwritesAsync(ulong channelId, IReadOnlyList<PermissionOverwrite> overwrites);
        Task<IReadOnlyList<PermissionOverwrite>> GetChannelOverwritesAsync(ulong channelId);
        Task RenameChannelAsync(ulong channelId, string name);
        Task DeleteChannelAsync(ulong channelId);

        Task<ulong> CreateRoleAsync(string name);
        Task<bool> RoleExistsAsync(ulong roleId);
        Task<ulong?> FindRoleAsync(string name);

        Task DeleteRoleAsync(ulong roleId);
        Task AddRoleToMemberAsync(ulong userId, ulong roleId);
        Task RemoveRoleFromMemberAsync(ulong userId, ulong roleId);

        // In a member's channel where something is open, the message waits until it isn't (IHeldUpdates). The ID it returns
        // works for the message either way.
        Task<ulong> SendMessageAsync(ulong channelId, InteractionReply message);

        // A message's news, in place of it (RepostAsync), while something is open: the ID of what waits. Null when nothing is.
        Task<ulong?> HoldRepostAsync(ulong channelId, ulong messageId, InteractionReply message);

        // Whether the message with this ID still waits to be posted.
        bool IsWaiting(string messageId);

        // False when the message no longer exists (deleted by someone).
        Task<bool> EditMessageAsync(ulong channelId, ulong messageId, InteractionReply message);

        // Pins a message and removes Discord's "pinned a message" notice, so pins don't clutter the channel.
        Task PinMessageAsync(ulong channelId, ulong messageId);
        Task UnpinMessageAsync(ulong channelId, ulong messageId);

        // A private message to a member; false when Discord refuses (they don't accept messages from the server).
        Task<bool> SendDirectMessageAsync(ulong userId, InteractionReply message);

        // The newest message in a channel, whoever wrote it; null when it's empty or gone.
        Task<ulong?> GetLatestMessageIdAsync(ulong channelId);

        // False when the message is gone already or can't be deleted.
        Task<bool> DeleteMessageAsync(ulong channelId, ulong messageId);

        // The bot's own messages among the channel's newest `limit`, oldest first; empty when the channel is gone.
        Task<IReadOnlyList<ChannelMessage>> GetOwnMessagesAsync(ulong channelId, int limit);
    }
}
