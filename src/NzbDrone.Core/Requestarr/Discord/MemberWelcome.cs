using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Datastore.Events;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.ThingiProvider.Events;
using Requestarr.Core.Announcements;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Imports;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Subtitles;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord
{
    public static class MemberWelcomeRoutes
    {
        // Bring over my old requests: their imported requests posted in their channel as cards (arg: the member's user ID).
        public const string BringOver = "welcome-old-requests";
    }

    // The first message in a member's channel: what to do next, only what they can use. One per member, edited in place
    // (never posted twice) when what it says changes: an app, media server or subtitle app connected or removed, their link, their access, their
    // old requests posted or brought over. It's pinned, so they can get back to it however much is posted since. The panel
    // stays the channel's newest message below it. Only onboarding (which tells them) and the start (for channels made
    // before) post one; every other change edits the one there.
    public interface IMemberWelcome
    {
        // Posts the member's welcome, or brings the one they have up to date (a failure is logged, never thrown). ping: the
        // member is told (a new channel).
        Task EnsureAsync(int userId, bool ping = false);
    }

    public class MemberWelcome : IMemberWelcome,
                                 IHandleAsync<DiscordReadyEvent>,
                                 IHandleAsync<MemberOnboardedEvent>,
                                 IHandleAsync<MediaServerLinkedEvent>,
                                 IHandleAsync<MediaServerUnlinkedEvent>,
                                 IHandleAsync<ModelEvent<UserMediaAccess>>,
                                 IHandleAsync<ProviderAddedEvent<IMediaServer>>,
                                 IHandleAsync<ProviderUpdatedEvent<IMediaServer>>,
                                 IHandleAsync<ProviderDeletedEvent<IMediaServer>>,
                                 IHandleAsync<ImportedHistoryChangedEvent>,
                                 IHandleAsync<DiscordCommandsChangedEvent>,
                                 IHandleAsync<BackendsCheckedEvent>,
                                 IHandleAsync<InstanceFirstConnectedEvent>
    {
        private readonly IRequestarrUserRepository _users;
        private readonly IUserIdentityRepository _identities;
        private readonly IUserMediaAccessRepository _access;
        private readonly IBackendService _backends;
        private readonly IPanelService _panels;
        private readonly IHistoryPosting _history;
        private readonly IMediaServerConnections _mediaServers;
        private readonly ISubtitleConnection _subtitles;
        private readonly IGuildSetupService _guildSetup;
        private readonly IDiscordGuildGateway _gateway;
        private readonly Logger _logger;

        // One update at a time for each member, and what each welcome shows now and where, so none is edited to what it
        // already says.
        private readonly ConcurrentDictionary<int, SemaphoreSlim> _gates = new();
        private readonly ConcurrentDictionary<int, (ulong Channel, ulong MessageId, string Shows)> _shown = new();

        private readonly object _offerLock = new();

        // What this server offered when the welcomes were last kept, null until the bot is in its server.
        private string _offered;

        public MemberWelcome(IRequestarrUserRepository users,
                             IUserIdentityRepository identities,
                             IUserMediaAccessRepository access,
                             IBackendService backends,
                             IPanelService panels,
                             IHistoryPosting history,
                             IMediaServerConnections mediaServers,
                             ISubtitleConnection subtitles,
                             IGuildSetupService guildSetup,
                             IDiscordGuildGateway gateway,
                             Logger logger)
        {
            _users = users;
            _identities = identities;
            _access = access;
            _backends = backends;
            _panels = panels;
            _history = history;
            _mediaServers = mediaServers;
            _subtitles = subtitles;
            _guildSetup = guildSetup;
            _gateway = gateway;
            _logger = logger;
        }

        public Task EnsureAsync(int userId, bool ping = false) => KeepAsync(userId, ping, post: true);

        private async Task KeepAsync(int userId, bool ping, bool post)
        {
            var gate = _gates.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync();

            try
            {
                await KeepLockedAsync(userId, ping, post);
            }
            catch (Exception ex)
            {
                // A welcome that can't be kept never stops what caused the update; the next change or start tries again.
                _logger.Warn(ex, "Could not keep the welcome message for member {0}", userId);
            }
            finally
            {
                gate.Release();
            }
        }

        // Every member's welcome once the bot is in its server and knows its commands: existing channels get theirs here.
        public void HandleAsync(DiscordReadyEvent message)
        {
            lock (_offerLock)
            {
                _offered = Offered();
            }

            KeepAll(refreshPanels: false, post: true);
        }

        // Onboarding may have queued their old requests already.
        public void HandleAsync(MemberOnboardedEvent message) => Update(message.UserId);

        public void HandleAsync(MediaServerLinkedEvent message) => Update(message.UserId);

        public void HandleAsync(MediaServerUnlinkedEvent message) => Update(message.UserId);

        public void HandleAsync(ModelEvent<UserMediaAccess> message) => Update(message.Model?.UserId);

        // A media server connected, changed or removed: Link Plex comes and goes on every member's panel and welcome.
        public void HandleAsync(ProviderAddedEvent<IMediaServer> message) => KeepAll(refreshPanels: true, post: false);

        public void HandleAsync(ProviderUpdatedEvent<IMediaServer> message) => KeepAll(refreshPanels: true, post: false);

        public void HandleAsync(ProviderDeletedEvent<IMediaServer> message) => KeepAll(refreshPanels: true, post: false);

        // /repair or /subtitles came or went, and the bot knows its commands' new IDs.
        public void HandleAsync(DiscordCommandsChangedEvent message) => KeepAll(refreshPanels: false, post: false);

        public void HandleAsync(BackendsCheckedEvent message) => FollowOffer();

        public void HandleAsync(InstanceFirstConnectedEvent message) => FollowOffer();

        // Old requests posted, queued, imported or cancelled: the note and its count follow.
        public void HandleAsync(ImportedHistoryChangedEvent message)
        {
            foreach (var user in Members().Where(u => message.ChannelIds == null || message.ChannelIds.Contains(u.PrivateChannelId)))
            {
                Update(user.Id);
            }
        }

        private async Task KeepLockedAsync(int userId, bool ping, bool post)
        {
            var user = _users.Find(userId);
            var discordId = user == null ? null : _identities.GetForUser(user.Id).FirstOrDefault(i => i.Provider == UserIdentity.DiscordProvider)?.ExternalId;

            if (user == null || user.Status == UserStatus.Removed || !ulong.TryParse(user.PrivateChannelId, out var channel) || discordId == null)
            {
                return;
            }

            var welcome = Welcome(user, discordId, ping);
            var shows = Shows(welcome);
            ulong.TryParse(user.WelcomeMessageId, out var stored);

            if (_shown.TryGetValue(userId, out var shown) && shown == (channel, stored, shows))
            {
                return;
            }

            var kept = await KeepExistingAsync(channel, stored, WelcomeText.MemberGreeting(discordId), welcome);

            // None yet, or someone deleted it: a new one, only where one may be posted. Only a new channel's comes first; an
            // older channel's is posted below what's there (Discord can't put a message above earlier ones), and its panel
            // moves below it.
            if (kept == null && post)
            {
                kept = await _gateway.SendMessageAsync(channel, welcome with { NeverWaits = true });
            }

            if (kept is not { } id)
            {
                return;
            }

            if (id != stored)
            {
                user.WelcomeMessageId = id.ToString();
                _users.SetFields(user, u => u.WelcomeMessageId);
            }

            _shown[userId] = (channel, id, shows);
            await PinAsync(channel, id);
        }

        // Each start comes here for every welcome, unchanged ones too: one someone unpinned is pinned again. Without the
        // permission the status page says so (DiscordHealthCheck), and the welcome works unpinned.
        private async Task PinAsync(ulong channel, ulong welcome)
        {
            if (!_gateway.CanPinMessages)
            {
                return;
            }

            try
            {
                await _gateway.PinMessageAsync(channel, welcome);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Could not pin the welcome message in channel {0}", channel);
            }
        }

        // The welcome already in the channel, brought up to date, or null when there's none: the one saved, or else the
        // bot's oldest greeting to this member there (a database reset or restore loses the saved one). Any other copy
        // goes. One that already shows this isn't edited, which would only mark it "edited".
        private async Task<ulong?> KeepExistingAsync(ulong channel, ulong stored, string greeting, InteractionReply welcome)
        {
            var own = await _gateway.GetOwnMessagesAsync(channel, PanelService.PanelScan);
            var copies = own.Where(m => m.Id == stored || (m.Content?.StartsWith(greeting, StringComparison.Ordinal) ?? false)).ToList();
            var keep = copies.FirstOrDefault(m => m.Id == stored) ?? copies.FirstOrDefault();

            foreach (var copy in copies.Where(c => c != keep))
            {
                await _gateway.DeleteMessageAsync(channel, copy.Id);
            }

            if (keep != null)
            {
                return PanelService.Shows(keep, welcome) || await _gateway.EditMessageAsync(channel, keep.Id, welcome) ? keep.Id : null;
            }

            // Older than the scan reaches in a busy channel: edited where it is (false once it's gone).
            return stored != 0 && await _gateway.EditMessageAsync(channel, stored, welcome) ? stored : null;
        }

        private InteractionReply Welcome(RequestarrUser user, string discordId, bool ping)
        {
            var canRequest = CanRequest(user);
            var oldRequests = _history.NotInChannel(user.Id);
            var parts = new MemberWelcomeParts(discordId, canRequest, _panels.LinkOffer(user), oldRequests, _subtitles.IsConnected, _mediaServers.ToLinkOn(), _guildSetup.GetConfig()?.MemberFeedChannelId);
            var buttons = new List<InteractionButton>();

            if (oldRequests > 0)
            {
                buttons.Add(new InteractionButton { CustomId = $"{MemberWelcomeRoutes.BringOver}:{user.Id}", Label = WelcomeText.BringOverLabel(oldRequests), Style = ButtonStyle.Primary });
            }

            return new InteractionReply { Content = WelcomeText.Member(parts), Buttons = buttons, Quiet = !ping };
        }

        // As /request decides: a type whose app has connected at least once, and that their access doesn't turn off.
        private List<ContentType> CanRequest(RequestarrUser user)
        {
            var access = _access.GetForUser(user.Id);

            return ContentTypes.Requestable
                .Where(t => _backends.EverConnected(t) && (access.FirstOrDefault(a => a.ContentType == t)?.State ?? _backends.DefaultAccess(t)) != AccessState.Off)
                .ToList();
        }

        private string Offered() =>
            string.Join("|", ContentTypes.Requestable.Where(_backends.EverConnected).Select(t => $"{t}:{_backends.DefaultAccess(t)}"));

        // An app was connected, removed, or given another default access: what members can request changes with it. The
        // connections are checked on every settings save, so nothing is read from Discord while the offer is the same.
        private void FollowOffer()
        {
            lock (_offerLock)
            {
                var offered = Offered();

                if (_offered == null || _offered == offered)
                {
                    return;
                }

                _offered = offered;
            }

            KeepAll(refreshPanels: true, post: false);
        }

        private static string Shows(InteractionReply welcome) =>
            welcome.Content + "|" + string.Join("|", welcome.Buttons.Select(b => b.CustomId + b.Label));

        // Edits the welcome they have; posts none.
        private void Update(int? userId)
        {
            if (userId is { } id)
            {
                KeepAsync(id, ping: false, post: false).GetAwaiter().GetResult();
            }
        }

        private void KeepAll(bool refreshPanels, bool post)
        {
            foreach (var user in Members())
            {
                if (refreshPanels)
                {
                    _panels.RefreshUserPanelAsync(user).GetAwaiter().GetResult();
                }

                KeepAsync(user.Id, ping: false, post).GetAwaiter().GetResult();
            }
        }

        private IEnumerable<RequestarrUser> Members() => _users.All().Where(u => u.PrivateChannelId != null && u.Status != UserStatus.Removed);
    }
}
