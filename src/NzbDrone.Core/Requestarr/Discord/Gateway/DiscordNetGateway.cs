using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.Net;
using Discord.Rest;
using Discord.WebSocket;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Discord.Waiting;

namespace Requestarr.Core.Discord.Gateway
{
    // IDiscordGuildGateway over Discord.Net. Reads that matter for correctness (members,
    // overwrites, a group's channels near the limit or before it's deleted) go through REST so they reflect Discord's
    // current state, not the cache.
    public class DiscordNetGateway : IDiscordGuildGateway, IDirectMessages
    {
        private const ulong ThreadPermissions = (ulong)(ChannelPermission.CreatePublicThreads | ChannelPermission.CreatePrivateThreads | ChannelPermission.SendMessagesInThreads);

        // A profile banner wide enough for the web app's member header.
        private const ushort BannerSize = 1024;

        // A group within this many channels of Discord's limit is counted by Discord, not the bot's copy: setup makes
        // and moves a few channels in a row, each of which the copy may not show yet.
        private const int NearLimit = 5;

        // How Discord's notice of a pin is looked for: among this many newest messages, this many times.
        private const int PinNoticeScan = 10;
        private const int PinNoticeLooks = 3;
        private static readonly TimeSpan PinNoticeWait = TimeSpan.FromSeconds(1);

        private readonly IDiscordClientHost _host;
        private readonly IDiscordSettingsStore _settings;
        private readonly IHeldUpdates _held;

        // Held: none in tests that don't look at what waits.
        public DiscordNetGateway(IDiscordClientHost host, IDiscordSettingsStore settings, IHeldUpdates held = null)
        {
            _host = host;
            _settings = settings;
            _held = held;
        }

        public bool IsConnected => _host.State == DiscordBotState.Connected && Guild != null;
        public bool CanPinMessages => Guild?.CurrentUser?.GuildPermissions.PinMessages ?? false;
        public ulong GuildId => _settings.Current.GuildId;
        public ulong BotUserId => Client.CurrentUser?.Id ?? 0;
        public ulong OwnerId => Guild?.OwnerId ?? 0;

        private DiscordSocketClient Client => _host.Client ?? throw new InvalidOperationException(DiscordText.NotConnected);
        private SocketGuild Guild => _host.Client?.GetGuild(GuildId);

        public async Task<GuildMember> GetMemberAsync(ulong userId)
        {
            var member = await Client.Rest.GetGuildUserAsync(GuildId, userId);

            return member == null ? null : ToMember(member);
        }

        public async Task<GuildMember> GetUserAsync(ulong userId)
        {
            var user = await Client.Rest.GetUserAsync(userId);

            if (user == null)
            {
                return null;
            }

            var accent = user.AccentColor is { } color ? $"#{color.RawValue:X6}" : null;

            return new GuildMember(user.Id, user.Username, user.GlobalName ?? user.Username, user.GetDisplayAvatarUrl(), user.IsBot, Array.Empty<ulong>())
            {
                BannerUrl = user.GetBannerUrl(ImageFormat.Auto, BannerSize),
                AccentColor = accent
            };
        }

        public async Task<IReadOnlyList<GuildMember>> GetMembersAsync()
        {
            var all = await ((IGuild)RequireGuild()).GetUsersAsync(CacheMode.AllowDownload);

            return all.Select(ToMember).ToList();
        }

        public Task<IReadOnlyDictionary<ulong, string>> GetRoleNamesAsync()
        {
            var guild = RequireGuild();
            var roles = guild.Roles.Where(r => r.Id != guild.EveryoneRole.Id).ToDictionary(r => r.Id, r => r.Name);

            return Task.FromResult<IReadOnlyDictionary<ulong, string>>(roles);
        }

        // Threads are channels to Discord.Net but don't count toward the server's limit.
        public Task<int> GetChannelCountAsync() => Task.FromResult(RequireGuild().Channels.Count(c => c is not SocketThreadChannel));

        public Task<IReadOnlyList<string>> GetCategoryNamesAsync() =>
            Task.FromResult<IReadOnlyList<string>>(RequireGuild().CategoryChannels.Select(c => c.Name).ToList());

        public async Task<bool> ChannelExistsAsync(ulong channelId)
        {
            return await ChannelAsync(channelId) is RestGuildChannel;
        }

        public Task<ulong?> FindCategoryAsync(string name) =>
            Task.FromResult(RequireGuild().CategoryChannels.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))?.Id);

        public Task<ulong?> FindTextChannelAsync(string name) =>
            Task.FromResult(RequireGuild().TextChannels.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))?.Id);

        // Counted in the bot's own copy of the server: Discord limits how often one server's channels are listed, and
        // setup counts often. The copy can trail a channel just made or moved by a moment, so a group near Discord's
        // limit is counted by Discord itself.
        public async Task<int> GetChannelCountInCategoryAsync(ulong categoryId)
        {
            if (CurrentCopy() is { } guild)
            {
                var copied = ChannelsIn(guild.Channels, categoryId);

                if (copied < DiscordLimits.ChannelsPerCategory - NearLimit)
                {
                    return copied;
                }
            }

            return ChannelsIn(await (await Client.Rest.GetGuildAsync(GuildId)).GetChannelsAsync(), categoryId);
        }

        // Asked of Discord: it's checked right after setup deletes or moves a group's last channel, which the bot's copy
        // may still show.
        public async Task<bool> IsCategoryEmptyAsync(ulong categoryId)
        {
            return ChannelsIn(await (await Client.Rest.GetGuildAsync(GuildId)).GetChannelsAsync(), categoryId) == 0;
        }

        // From the bot's own copy of the server, threads left out: they aren't channels setup places.
        public async Task<IReadOnlyList<GuildTextChannel>> GetTextChannelsAsync()
        {
            IEnumerable<ITextChannel> channels = CurrentCopy() is { } guild
                ? guild.TextChannels.Where(c => c is not SocketThreadChannel)
                : await (await Client.Rest.GetGuildAsync(GuildId)).GetTextChannelsAsync();

            return channels.Select(c => new GuildTextChannel(c.Id, c.Name, c.CategoryId)).ToList();
        }

        public async Task<ulong?> GetChannelCategoryAsync(ulong channelId)
        {
            return await ChannelAsync(channelId) is INestedChannel channel ? channel.CategoryId : null;
        }

        public async Task MoveChannelAsync(ulong channelId, ulong categoryId)
        {
            if (await ChannelAsync(channelId) is RestTextChannel channel && channel.CategoryId != categoryId)
            {
                await channel.ModifyAsync(p => p.CategoryId = categoryId);
            }
        }

        public async Task OrderChannelsAsync(IReadOnlyList<ulong> inOrder)
        {
            var guild = await Client.Rest.GetGuildAsync(GuildId);
            var channels = await guild.GetChannelsAsync();
            var wanted = channels.Where(c => inOrder.Contains(c.Id)).ToList();

            if (wanted.Count == 0)
            {
                return;
            }

            // Discord sorts groups among groups, and a group's channels among themselves, by position and then by ID.
            var group = (wanted[0] as INestedChannel)?.CategoryId;
            var siblings = channels
                .Where(c => wanted[0] is ICategoryChannel ? c is ICategoryChannel : c is ITextChannel and INestedChannel nested && nested.CategoryId == group)
                .OrderBy(c => c.Position).ThenBy(c => c.Id)
                .ToList();
            var positions = siblings.ToDictionary(c => c.Id, c => c.Position);
            var moved = ChannelOrder.Arrange(siblings.Select(c => c.Id).ToList(), inOrder)
                .Select((id, position) => new ReorderChannelProperties(id, position))
                .Where(p => positions[p.Id] != p.Position)
                .ToList();

            if (moved.Count > 0)
            {
                await guild.ReorderChannelsAsync(moved);
            }
        }

        public async Task SetChannelTopicAsync(ulong channelId, string topic)
        {
            if (await ChannelAsync(channelId) is RestTextChannel channel && channel.Topic != topic)
            {
                await channel.ModifyAsync(p => p.Topic = topic);
            }
        }

        public async Task<ulong> CreateCategoryAsync(string name, IReadOnlyList<PermissionOverwrite> overwrites)
        {
            var category = await RequireGuild().CreateCategoryChannelAsync(name, p => p.PermissionOverwrites = Map(overwrites));
            return category.Id;
        }

        public async Task<ulong> CreateTextChannelAsync(string name, ulong? categoryId, string topic, IReadOnlyList<PermissionOverwrite> overwrites)
        {
            var channel = await RequireGuild().CreateTextChannelAsync(name, p =>
            {
                p.CategoryId = categoryId.HasValue ? categoryId.Value : Optional<ulong?>.Unspecified;
                p.Topic = topic;
                p.PermissionOverwrites = Map(overwrites);
            });

            return channel.Id;
        }

        public async Task SetChannelOverwritesAsync(ulong channelId, IReadOnlyList<PermissionOverwrite> overwrites)
        {
            var channel = await GetGuildChannel(channelId);
            await channel.ModifyAsync(p => p.PermissionOverwrites = Map(overwrites));
        }

        public async Task<IReadOnlyList<PermissionOverwrite>> GetChannelOverwritesAsync(ulong channelId)
        {
            var channel = await GetGuildChannel(channelId);

            return channel.PermissionOverwrites
                .Select(o => new PermissionOverwrite(o.TargetId,
                    o.TargetType == PermissionTarget.Role ? OverwriteTarget.Role : OverwriteTarget.Member,
                    FromDiscord(o.Permissions.AllowValue),
                    FromDiscord(o.Permissions.DenyValue)))
                .ToList();
        }

        public async Task RenameChannelAsync(ulong channelId, string name)
        {
            var channel = await GetGuildChannel(channelId);
            await channel.ModifyAsync(p => p.Name = name);
        }

        public async Task DeleteChannelAsync(ulong channelId)
        {
            var channel = await GetGuildChannel(channelId);
            await channel.DeleteAsync();
        }

        public async Task<ulong> CreateRoleAsync(string name)
        {
            var role = await RequireGuild().CreateRoleAsync(name, GuildPermissions.None, null, false, false);
            return role.Id;
        }

        public async Task<bool> RoleExistsAsync(ulong roleId)
        {
            var guild = await Client.Rest.GetGuildAsync(GuildId);
            return guild.GetRole(roleId) != null;
        }

        public async Task<ulong?> FindRoleAsync(string name)
        {
            var guild = await Client.Rest.GetGuildAsync(GuildId);
            return guild.Roles.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase))?.Id;
        }

        public async Task DeleteRoleAsync(ulong roleId)
        {
            var guild = await Client.Rest.GetGuildAsync(GuildId);
            var role = guild.GetRole(roleId);

            if (role != null)
            {
                await role.DeleteAsync();
            }
        }

        public async Task AddRoleToMemberAsync(ulong userId, ulong roleId)
        {
            await Client.Rest.AddRoleAsync(GuildId, userId, roleId);
        }

        public async Task RemoveRoleFromMemberAsync(ulong userId, ulong roleId)
        {
            await Client.Rest.RemoveRoleAsync(GuildId, userId, roleId);
        }

        public Task<ulong> SendMessageAsync(ulong channelId, InteractionReply message) =>
            _held?.SendAsync(channelId, message) ?? SendNowAsync(channelId, message);

        public Task<bool> EditMessageAsync(ulong channelId, ulong messageId, InteractionReply message) =>
            _held?.EditAsync(channelId, messageId, message) ?? EditNowAsync(channelId, messageId, message);

        public Task<bool> DeleteMessageAsync(ulong channelId, ulong messageId) =>
            _held?.DeleteAsync(channelId, messageId) ?? DeleteNowAsync(channelId, messageId);

        public Task<ulong?> HoldRepostAsync(ulong channelId, ulong messageId, InteractionReply message) =>
            _held?.HoldRepostAsync(channelId, messageId, message) ?? Task.FromResult<ulong?>(null);

        public bool IsWaiting(string messageId) => _held?.IsWaiting(messageId) == true;

        public async Task<ulong> SendNowAsync(ulong channelId, InteractionReply message)
        {
            try
            {
                return await SendOnceAsync(channelId, message);
            }
            catch (HttpException) when (HasLinks(message))
            {
                DropLinks(message);
                return await SendOnceAsync(channelId, message);
            }
        }

        public async Task<bool> EditNowAsync(ulong channelId, ulong messageId, InteractionReply message)
        {
            try
            {
                return await EditOnceAsync(channelId, messageId, message);
            }
            catch (HttpException) when (HasLinks(message))
            {
                DropLinks(message);
                return await EditOnceAsync(channelId, messageId, message);
            }
        }

        // Discord refuses a whole message over a link button whose address it won't take (one only this network knows,
        // say): the message goes without its links rather than not at all.
        private static bool HasLinks(InteractionReply message) => message.Buttons?.Any(b => b.Url != null) == true;

        private static void DropLinks(InteractionReply message) => message.Buttons.RemoveAll(b => b.Url != null);

        private async Task<ulong> SendOnceAsync(ulong channelId, InteractionReply message)
        {
            if (await ChannelAsync(channelId) is not IMessageChannel channel)
            {
                throw new InvalidOperationException($"Channel {channelId} is not a text channel");
            }

            var files = DiscordNetResponder.Files(message);

            try
            {
                var text = DiscordLimits.Truncate(DiscordNetResponder.Text(message), DiscordLimits.MessageLength);
                var mentions = message.Quiet ? AllowedMentions.None : new AllowedMentions(AllowedMentionTypes.Users);
                var flags = (message.Quiet ? MessageFlags.SuppressNotification : MessageFlags.None) | DiscordNetResponder.Flags(message);
                var sent = files.Count == 0
                    ? await channel.SendMessageAsync(text, embeds: DiscordNetResponder.Embeds(message), components: DiscordNetResponder.Components(message), allowedMentions: mentions, flags: flags)
                    : await channel.SendFilesAsync(files, text, embeds: DiscordNetResponder.Embeds(message), components: DiscordNetResponder.Components(message), allowedMentions: mentions, flags: flags);

                return sent.Id;
            }
            finally
            {
                files.ForEach(f => f.Dispose());
            }
        }

        private async Task<bool> EditOnceAsync(ulong channelId, ulong messageId, InteractionReply message)
        {
            if (await ChannelAsync(channelId) is not IMessageChannel channel ||
                await channel.GetMessageAsync(messageId) is not IUserMessage existing)
            {
                return false;
            }

            var files = message.KeepEmbeds || message.KeepFiles ? new List<FileAttachment>() : DiscordNetResponder.Files(message);

            try
            {
                await existing.ModifyAsync(m =>
                {
                    m.Content = message.IsCards ? string.Empty : DiscordLimits.Truncate(message.Content, DiscordLimits.MessageLength);

                    if (message.IsCards)
                    {
                        m.Flags = MessageFlags.ComponentsV2;
                    }

                    if (!message.KeepEmbeds)
                    {
                        m.Embeds = DiscordNetResponder.Embeds(message) ?? Array.Empty<Embed>();

                        // The files the new embeds and cards point to, replacing any earlier ones (unless they're kept).
                        if (!message.KeepFiles)
                        {
                            m.Attachments = files;
                        }
                    }

                    m.Components = DiscordNetResponder.Components(message) ?? new ComponentBuilder().Build();
                });
            }
            catch (HttpException) when (message.IsCards)
            {
                // An older plain message Discord won't turn into cards: the caller posts a new one instead.
                return false;
            }
            finally
            {
                files.ForEach(f => f.Dispose());
            }

            return true;
        }

        public async Task<bool> DeleteNowAsync(ulong channelId, ulong messageId)
        {
            try
            {
                if (await ChannelAsync(channelId) is IMessageChannel channel && await channel.GetMessageAsync(messageId) is { } message)
                {
                    await message.DeleteAsync();
                    return true;
                }
            }
            catch (global::Discord.Net.HttpException)
            {
                // Missing permission or already gone: the caller falls back.
            }

            return false;
        }

        public async Task<IReadOnlyList<ChannelMessage>> GetOwnMessagesAsync(ulong channelId, int limit)
        {
            if (await ChannelAsync(channelId) is not IMessageChannel channel)
            {
                return Array.Empty<ChannelMessage>();
            }

            // Pages through Discord's 100-message batches; a bot always sees the content of its own messages.
            var messages = await channel.GetMessagesAsync(limit).FlattenAsync();

            return messages.Where(m => m.Author.Id == BotUserId && m.Type != MessageType.ChannelPinnedMessage)
                .OrderBy(m => m.Id)
                .Select(Read)
                .ToList();
        }

        // The gateway's own events carry the member too (a rename, a press).
        internal static GuildMember ToMember(IGuildUser member) =>
            new(member.Id, member.Username, member.DisplayName ?? member.GlobalName ?? member.Username, member.GetDisplayAvatarUrl(), member.IsBot, member.RoleIds.ToList(), member.JoinedAt);

        private static ChannelMessage Read(IMessage m) => new(
            m.Id,
            string.IsNullOrEmpty(m.Content) ? CardText(m) : m.Content,
            m.Embeds.FirstOrDefault()?.Title,
            m.Embeds.FirstOrDefault()?.Description,
            CustomIds(m),
            All(m.Components).OfType<ButtonComponent>().Select(b => b.Label).ToList(),
            m.Flags.GetValueOrDefault().HasFlag(MessageFlags.ComponentsV2))
        {
            EmbedFooter = m.Embeds.FirstOrDefault()?.Footer?.Text
        };

        // The custom IDs of a message's buttons and menus, inside cards too.
        private static List<string> CustomIds(IMessage message) =>
            All(message.Components).OfType<IInteractableComponent>().Select(c => c.CustomId).Where(id => id != null).ToList();

        // A card message's text.
        private static string CardText(IMessage message) =>
            string.Join("\n", All(message.Components).OfType<TextDisplayComponent>().Select(t => t.Content));

        private static IEnumerable<IMessageComponent> All(IEnumerable<IMessageComponent> components)
        {
            foreach (var component in components)
            {
                yield return component;

                var children = component switch
                {
                    ActionRowComponent row => row.Components,
                    ContainerComponent container => container.Components,
                    _ => null
                };

                foreach (var child in All(children ?? Enumerable.Empty<IMessageComponent>()))
                {
                    yield return child;
                }
            }
        }

        public async Task PinMessageAsync(ulong channelId, ulong messageId)
        {
            if (await ChannelAsync(channelId) is not IMessageChannel channel ||
                await channel.GetMessageAsync(messageId) is not IUserMessage message)
            {
                return;
            }

            var isNew = !message.IsPinned;

            if (isNew)
            {
                await message.PinAsync();
            }

            try
            {
                // One pinned earlier is looked at once: its notice may have come after the last look then.
                await RemovePinNoticeAsync(channel, messageId, isNew ? PinNoticeLooks : 1);
            }
            catch (global::Discord.Net.HttpException)
            {
                // The notice stays; the pin itself worked.
            }
        }

        // Discord posts "Requestarr pinned a message" right after a pin, sometimes a moment late; it's the bot's own
        // message, so it can go.
        private async Task RemovePinNoticeAsync(IMessageChannel channel, ulong pinned, int looks)
        {
            for (var look = 1; look <= looks; look++)
            {
                if (look > 1)
                {
                    await Task.Delay(PinNoticeWait);
                }

                var notices = (await channel.GetMessagesAsync(PinNoticeScan).FlattenAsync())
                    .Where(m => m.Type == MessageType.ChannelPinnedMessage && m.Author.Id == BotUserId && m.Reference?.MessageId.GetValueOrDefault() == pinned)
                    .ToList();

                foreach (var notice in notices)
                {
                    await notice.DeleteAsync();
                }

                if (notices.Count > 0)
                {
                    return;
                }
            }
        }

        public async Task UnpinMessageAsync(ulong channelId, ulong messageId)
        {
            if (await ChannelAsync(channelId) is IMessageChannel channel &&
                await channel.GetMessageAsync(messageId) is IUserMessage message && message.IsPinned)
            {
                await message.UnpinAsync();
            }
        }

        public async Task<bool> SendDirectMessageAsync(ulong userId, InteractionReply message)
        {
            try
            {
                var user = await Client.Rest.GetUserAsync(userId);

                if (user == null)
                {
                    return false;
                }

                var dm = await user.CreateDMChannelAsync();
                await dm.SendMessageAsync(DiscordLimits.Truncate(message.Content, DiscordLimits.MessageLength), embeds: DiscordNetResponder.Embeds(message), components: DiscordNetResponder.Components(message), allowedMentions: AllowedMentions.None);
                return true;
            }
            catch (global::Discord.Net.HttpException)
            {
                // Their privacy settings don't allow messages from the server's members.
                return false;
            }
        }

        public async Task<ulong?> GetLatestMessageIdAsync(ulong channelId)
        {
            if (await ChannelAsync(channelId) is not IMessageChannel channel)
            {
                return null;
            }

            return (await channel.GetMessagesAsync(1).FlattenAsync()).FirstOrDefault()?.Id;
        }

        private SocketGuild RequireGuild() => Guild ?? throw new InvalidOperationException(DiscordText.NotConnected);

        // The bot's copy of the server, or null while it's reconnecting or Discord has the server down: the copy then
        // misses every change since.
        private SocketGuild CurrentCopy() => IsConnected && Guild.IsConnected ? Guild : null;

        private static int ChannelsIn(IEnumerable<IGuildChannel> channels, ulong categoryId) =>
            channels.OfType<INestedChannel>().Count(c => c.CategoryId == categoryId);

        private async Task<RestGuildChannel> GetGuildChannel(ulong channelId)
        {
            return await ChannelAsync(channelId) as RestGuildChannel ?? throw new InvalidOperationException($"Channel {channelId} not found");
        }

        // Every channel the gateway reads or writes goes through here: one in this server, or a private message. A
        // channel in any other server the bot is in (one it was invited to only for an import) counts as not found.
        private async Task<IChannel> ChannelAsync(ulong channelId)
        {
            var channel = await Client.Rest.GetChannelAsync(channelId);

            return channel switch
            {
                IGuildChannel inServer => ServerScope.IsOurs(inServer.GuildId, GuildId) ? channel : null,
                IDMChannel => channel,
                _ => null
            };
        }

        private static List<Overwrite> Map(IEnumerable<PermissionOverwrite> overwrites)
        {
            return overwrites.Select(o => new Overwrite(o.TargetId,
                o.TargetType == OverwriteTarget.Role ? PermissionTarget.Role : PermissionTarget.User,
                new OverwritePermissions(ToDiscord(o.Allow), ToDiscord(o.Deny)))).ToList();
        }

        private static ulong ToDiscord(ChannelPermissions permissions)
        {
            ulong value = 0;

            if (permissions.HasFlag(ChannelPermissions.ViewChannel))
            {
                value |= (ulong)ChannelPermission.ViewChannel;
            }

            if (permissions.HasFlag(ChannelPermissions.SendMessages))
            {
                value |= (ulong)ChannelPermission.SendMessages;
            }

            if (permissions.HasFlag(ChannelPermissions.ReadMessageHistory))
            {
                value |= (ulong)ChannelPermission.ReadMessageHistory;
            }

            if (permissions.HasFlag(ChannelPermissions.EmbedLinks))
            {
                value |= (ulong)ChannelPermission.EmbedLinks;
            }

            if (permissions.HasFlag(ChannelPermissions.Threads))
            {
                value |= ThreadPermissions;
            }

            return value;
        }

        private static ChannelPermissions FromDiscord(ulong value)
        {
            var result = ChannelPermissions.None;

            if ((value & (ulong)ChannelPermission.ViewChannel) != 0)
            {
                result |= ChannelPermissions.ViewChannel;
            }

            if ((value & (ulong)ChannelPermission.SendMessages) != 0)
            {
                result |= ChannelPermissions.SendMessages;
            }

            if ((value & (ulong)ChannelPermission.ReadMessageHistory) != 0)
            {
                result |= ChannelPermissions.ReadMessageHistory;
            }

            if ((value & (ulong)ChannelPermission.EmbedLinks) != 0)
            {
                result |= ChannelPermissions.EmbedLinks;
            }

            if ((value & ThreadPermissions) == ThreadPermissions)
            {
                result |= ChannelPermissions.Threads;
            }

            return result;
        }
    }
}
