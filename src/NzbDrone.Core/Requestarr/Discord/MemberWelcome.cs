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
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord
{
    public static class MemberWelcomeRoutes
    {
        // Bring over my old requests: their imported requests posted in their channel as cards (arg: the member's user ID).
        public const string BringOver = "welcome-old-requests";
    }

    // The first message in a member's channel: what to do next, only what they can use. One per member, edited in place
    // (never posted twice) when what it says changes: a media server connected or removed, their link, their access, their
    // old requests brought over. The panel stays the channel's newest message below it.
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
                                 IHandleAsync<ModelEvent<UserMediaAccess>>,
                                 IHandleAsync<ProviderAddedEvent<IMediaServer>>,
                                 IHandleAsync<ProviderUpdatedEvent<IMediaServer>>,
                                 IHandleAsync<ProviderDeletedEvent<IMediaServer>>
    {
        private readonly IRequestarrUserRepository _users;
        private readonly IUserIdentityRepository _identities;
        private readonly IUserMediaAccessRepository _access;
        private readonly IBackendService _backends;
        private readonly IPanelService _panels;
        private readonly IHistoryPosting _history;
        private readonly IDiscordGuildGateway _gateway;
        private readonly Logger _logger;

        // One update at a time for each member, and what each welcome shows now, so nothing is edited to what it says.
        private readonly ConcurrentDictionary<int, SemaphoreSlim> _gates = new();
        private readonly ConcurrentDictionary<int, string> _shown = new();

        public MemberWelcome(IRequestarrUserRepository users,
                             IUserIdentityRepository identities,
                             IUserMediaAccessRepository access,
                             IBackendService backends,
                             IPanelService panels,
                             IHistoryPosting history,
                             IDiscordGuildGateway gateway,
                             Logger logger)
        {
            _users = users;
            _identities = identities;
            _access = access;
            _backends = backends;
            _panels = panels;
            _history = history;
            _gateway = gateway;
            _logger = logger;
        }

        public async Task EnsureAsync(int userId, bool ping = false)
        {
            var gate = _gates.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync();

            try
            {
                await EnsureLockedAsync(userId, ping);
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
        public void HandleAsync(DiscordReadyEvent message) => EnsureAll(refreshPanels: false);

        // Onboarding may have queued their old requests already.
        public void HandleAsync(MemberOnboardedEvent message) => Ensure(message.UserId);

        public void HandleAsync(MediaServerLinkedEvent message) => Ensure(message.UserId);

        public void HandleAsync(ModelEvent<UserMediaAccess> message) => Ensure(message.Model?.UserId);

        // A media server connected, changed or removed: Link Plex comes and goes on every member's panel and welcome.
        public void HandleAsync(ProviderAddedEvent<IMediaServer> message) => EnsureAll(refreshPanels: true);

        public void HandleAsync(ProviderUpdatedEvent<IMediaServer> message) => EnsureAll(refreshPanels: true);

        public void HandleAsync(ProviderDeletedEvent<IMediaServer> message) => EnsureAll(refreshPanels: true);

        private async Task EnsureLockedAsync(int userId, bool ping)
        {
            var user = _users.Find(userId);

            if (user is not { PrivateChannelId: not null } || user.Status == UserStatus.Removed || !ulong.TryParse(user.PrivateChannelId, out var channel) ||
                Welcome(user, ping) is not { } welcome)
            {
                return;
            }

            var shows = Shows(welcome);

            if (ulong.TryParse(user.WelcomeMessageId, out var existing))
            {
                if (_shown.TryGetValue(userId, out var shown) && shown == shows)
                {
                    return;
                }

                if (await _gateway.EditMessageAsync(channel, existing, welcome))
                {
                    _shown[userId] = shows;
                    return;
                }
            }

            // None yet, or someone deleted it: a new one. Only a new channel's comes first; an older channel's is posted
            // below what's there (Discord can't put a message above earlier ones), and its panel moves below it.
            user.WelcomeMessageId = (await _gateway.SendMessageAsync(channel, welcome)).ToString();
            _users.SetFields(user, u => u.WelcomeMessageId);
            _shown[userId] = shows;
        }

        // Null for someone without a Discord account to greet.
        private InteractionReply Welcome(RequestarrUser user, bool ping)
        {
            var discordId = _identities.GetForUser(user.Id).FirstOrDefault(i => i.Provider == UserIdentity.DiscordProvider)?.ExternalId;

            if (discordId == null)
            {
                return null;
            }

            var canRequest = CanRequest(user);
            var oldRequests = _history.NotInChannel(user.Id);
            var parts = new DiscordText.MemberWelcomeParts(discordId, canRequest, canRequest.Contains(ContentType.Tv), _panels.LinkOffer(user), oldRequests);
            var buttons = new List<InteractionButton>();

            if (oldRequests > 0)
            {
                buttons.Add(new InteractionButton { CustomId = $"{MemberWelcomeRoutes.BringOver}:{user.Id}", Label = DiscordText.BringOverLabel(oldRequests), Style = ButtonStyle.Primary });
            }

            return new InteractionReply { Content = DiscordText.MemberWelcome(parts), Buttons = buttons, Quiet = !ping };
        }

        // As /request decides: a type whose app has connected at least once, and that their access doesn't turn off.
        private List<ContentType> CanRequest(RequestarrUser user)
        {
            var access = _access.GetForUser(user.Id);

            return ContentTypes.Requestable
                .Where(t => _backends.EverConnected(t) && (access.FirstOrDefault(a => a.ContentType == t)?.State ?? _backends.DefaultAccess(t)) != AccessState.Off)
                .ToList();
        }

        private static string Shows(InteractionReply welcome) =>
            welcome.Content + "|" + string.Join("|", welcome.Buttons.Select(b => b.CustomId + b.Label));

        private void Ensure(int? userId)
        {
            if (userId is { } id)
            {
                EnsureAsync(id).GetAwaiter().GetResult();
            }
        }

        private void EnsureAll(bool refreshPanels)
        {
            foreach (var user in _users.All().Where(u => u.PrivateChannelId != null && u.Status != UserStatus.Removed))
            {
                if (refreshPanels)
                {
                    _panels.RefreshUserPanelAsync(user).GetAwaiter().GetResult();
                }

                EnsureAsync(user.Id).GetAwaiter().GetResult();
            }
        }
    }
}
