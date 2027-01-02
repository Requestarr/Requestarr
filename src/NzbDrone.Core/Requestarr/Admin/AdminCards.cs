using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Announcements;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Admin
{
    // Cards about requests and removals in the admin channel, besides the approval card (RequestService).
    public interface IAdminCards
    {
        // A request as the admins see it, with the buttons valid now.
        InteractionReply CardFor(Request request);

        // A request that gets stuck or fails has a card for as long as it is, and none after: the members' feed has it.
        Task UpdateTroubleAsync(Request request);

        // A removal's card, at every step.
        Task UpdateRemovalAsync(RemovalProposal removal);

        // What an import's first check found that needs attention: one silent card, nothing when there's nothing.
        Task PostImportSummaryAsync(IReadOnlyCollection<Request> needAttention);

        // Any other card, posted at the bottom in place of its old one. Its message ID, or null when it couldn't be posted.
        Task<string> PostAsync(string oldMessageId, InteractionReply card);

        // Cards for what is in trouble or being removed and has none: it happened while Discord was away, or before an
        // update that brought the cards. And none for what isn't in trouble any more.
        Task CatchUpAsync();
    }

    public class AdminCards : IAdminCards, IHandleAsync<DiscordReadyEvent>
    {
        private const int OldMessagesRead = 1000;

        private readonly IDiscordGuildGateway _gateway;
        private readonly IDiscordGuildConfigRepository _configs;
        private readonly IRequestRepository _requests;
        private readonly IRequestSubscriberRepository _subscribers;
        private readonly IRequestarrUserRepository _users;
        private readonly IBackendService _backends;
        private readonly IRemovalProposalRepository _removals;
        private readonly IRemovalFlagRepository _flags;
        private readonly IPortalLinks _portal;
        private readonly Logger _logger;

        public AdminCards(IDiscordGuildGateway gateway,
                          IDiscordGuildConfigRepository configs,
                          IRequestRepository requests,
                          IRequestSubscriberRepository subscribers,
                          IRequestarrUserRepository users,
                          IBackendService backends,
                          IRemovalProposalRepository removals,
                          IRemovalFlagRepository flags,
                          IPortalLinks portal,
                          Logger logger)
        {
            _gateway = gateway;
            _configs = configs;
            _requests = requests;
            _subscribers = subscribers;
            _users = users;
            _backends = backends;
            _removals = removals;
            _flags = flags;
            _portal = portal;
            _logger = logger;
        }

        public InteractionReply CardFor(Request request)
        {
            var followers = _subscribers.ForRequest(request.Id).Select(s => NameOf(s.UserId)).ToList();
            var all = _removals.ForRequest(request.Id).OrderByDescending(p => p.Id).ToList();
            var removal = all.FirstOrDefault(p => p.IsOpen) ?? all.FirstOrDefault();
            var instance = _backends.Find(request.BackendId ?? 0);
            var card = RequestCards.AdminCard(request, Requester(request), instance?.Name, followers, removal, removal == null ? 0 : Keeps(removal));

            // The title's page in its app, where a browser can reach it.
            if (TitleLinks.Open(instance, request) is { } open)
            {
                card.Buttons.Add(new InteractionButton { Label = DiscordText.OpenIn(instance.Implementation), Url = open });
            }

            return card;
        }

        public async Task UpdateTroubleAsync(Request request)
        {
            var card = _requests.Find(request.Id)?.TroubleMessageId;

            if (TroubleSource.InTrouble(request))
            {
                request.TroubleMessageId = await EditOrPostAsync(card, CardFor(request)) ?? card;
            }
            else if (card != null)
            {
                request.TroubleMessageId = await IsGoneAsync(request, card) ? null : card;
            }

            if (request.TroubleMessageId != card)
            {
                _requests.SetFields(request, r => r.TroubleMessageId);
            }
        }

        public async Task UpdateRemovalAsync(RemovalProposal removal)
        {
            var request = removal.RequestId.HasValue ? _requests.Find(removal.RequestId.Value) : null;
            var card = RequestCards.AdminRemovalCard(removal, request == null ? null : Requester(request), _backends.Find(removal.BackendId ?? 0)?.Name, Keeps(removal));

            // One that has come to need an admin goes to the bottom, where it's news.
            var posted = removal.NeedsAdmin ? await PostAsync(removal.AdminMessageId, card) : await EditOrPostAsync(removal.AdminMessageId, card);

            if (posted != null && posted != removal.AdminMessageId)
            {
                removal.AdminMessageId = posted;
                _removals.SetFields(removal, r => r.AdminMessageId);
            }
        }

        public async Task PostImportSummaryAsync(IReadOnlyCollection<Request> needAttention)
        {
            if (needAttention.Count == 0 || Channel() is not { } channel)
            {
                return;
            }

            var lines = needAttention
                .GroupBy(r => (Instance: _backends.Find(r.BackendId ?? 0)?.Name, Trouble: ImportTroubles.Of(r)))
                .Select(g => DiscordText.ImportTroubleLine(g.Key.Trouble, g.Key.Instance, g.Select(r => DiscordText.TitleLink(r.Label, _portal.Request(r.Id))).ToList()));

            await _gateway.SendMessageAsync(channel, RequestCards.ImportSummary(lines));
        }

        public Task<string> PostAsync(string oldMessageId, InteractionReply card) => TryAsync(async channel =>
            ulong.TryParse(oldMessageId, out var old)
                ? await _gateway.RepostAsync(channel, old, card, _logger)
                : await _gateway.SendMessageAsync(channel, card));

        public async Task CatchUpAsync()
        {
            // An import's requests in trouble are named in its summary.
            foreach (var request in _requests.All().Where(r => TroubleSource.InTrouble(r) && !r.Imported && r.TroubleMessageId == null))
            {
                await UpdateTroubleAsync(request);
            }

            foreach (var request in _requests.All().Where(r => !TroubleSource.InTrouble(r) && r.TroubleMessageId != null))
            {
                await UpdateTroubleAsync(request);
            }

            foreach (var removal in _removals.All().Where(r => r.IsOpen && r.AdminMessageId == null))
            {
                await UpdateRemovalAsync(removal);
            }
        }

        public void HandleAsync(DiscordReadyEvent message) => ClearOldTroubleAsync().GetAwaiter().GetResult();

        // Earlier versions left a card in the channel, without its buttons, once its request's trouble was over, and forgot
        // it. Looked for once, in the channel's newest messages.
        private async Task ClearOldTroubleAsync()
        {
            if (_configs.FindByGuild(_gateway.GuildId.ToString()) is not { OldTroubleCardsGone: false } config || Channel() is not { } channel || !_gateway.IsConnected)
            {
                return;
            }

            try
            {
                var areGone = await _gateway.ChannelExistsAsync(channel);
                var cards = (await _gateway.GetOwnMessagesAsync(channel, OldMessagesRead)).Where(IsTroubleCard).ToList();
                var current = _requests.All().Select(r => r.TroubleMessageId).Where(id => id != null).ToHashSet();

                foreach (var card in cards.Where(c => !current.Contains(c.Id.ToString())))
                {
                    areGone &= await _gateway.DeleteMessageAsync(channel, card.Id);
                }

                config.OldTroubleCardsGone = areGone;
                _configs.SetFields(config, c => c.OldTroubleCardsGone);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "The admin channel's old cards could not be read; the next start tries again");
            }
        }

        // A request's own card: its number in the footer, and no text above it, which an approval always has.
        private static bool IsTroubleCard(ChannelMessage message) =>
            string.IsNullOrEmpty(message.Content) && !message.IsCards && DiscordText.IsRequestNumber(message.EmbedFooter);

        // Deleted now, or by an admin before. One Discord won't delete shows its request as it is, and is tried again at the
        // next start.
        private async Task<bool> IsGoneAsync(Request request, string messageId)
        {
            if (!_gateway.IsConnected || Channel() is not { } channel)
            {
                return false;
            }

            try
            {
                var message = ulong.Parse(messageId);
                return await _gateway.DeleteMessageAsync(channel, message) || !await _gateway.EditMessageAsync(channel, message, CardFor(request));
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "A card could not be deleted from the admin channel");
                return false;
            }
        }

        private Task<string> EditOrPostAsync(string messageId, InteractionReply card) => TryAsync(async channel =>
            ulong.TryParse(messageId, out var message) && await _gateway.EditMessageAsync(channel, message, card)
                ? message
                : await _gateway.SendMessageAsync(channel, card));

        private async Task<string> TryAsync(Func<ulong, Task<ulong>> post)
        {
            if (Channel() is not { } channel)
            {
                return null;
            }

            try
            {
                return (await post(channel)).ToString();
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "A card could not be posted in the admin channel");
                return null;
            }
        }

        private string Requester(Request request) => request.HasRequester ? NameOf(request.OwnerUserId) : DiscordText.NotRequested;

        private string NameOf(int userId) => _users.Find(userId)?.DisplayName ?? $"user {userId}";

        private int Keeps(RemovalProposal removal) => _flags.ForProposal(removal.Id).Count;

        private ulong? Channel() => ulong.TryParse(_configs.FindByGuild(_gateway.GuildId.ToString())?.AdminChannelId, out var channel) ? channel : null;
    }
}
