using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Announcements;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;

namespace Requestarr.Core.Requests
{
    // The feed every member reads: one card for each title being added, edited where it is, never naming anyone.
    public interface IRequestFeed
    {
        // The title's card as the request stands now: posted, edited, or gone when the request has no place in the feed.
        Task UpdateAsync(Request request, MediaLookupResult item = null);
    }

    public class RequestFeed : IRequestFeed, IHandleAsync<DiscordReadyEvent>
    {
        private readonly IDiscordGuildGateway _gateway;
        private readonly IDiscordGuildConfigRepository _configs;
        private readonly IRequestRepository _requests;
        private readonly Logger _logger;

        // One card at a time: an app's webhook and a member's press can come together, and each would post a card.
        private readonly SemaphoreSlim _posting = new(1, 1);

        public RequestFeed(IDiscordGuildGateway gateway, IDiscordGuildConfigRepository configs, IRequestRepository requests, Logger logger)
        {
            _gateway = gateway;
            _configs = configs;
            _requests = requests;
            _logger = logger;
        }

        public async Task UpdateAsync(Request request, MediaLookupResult item = null)
        {
            var config = _configs.FindByGuild(_gateway.GuildId.ToString());

            if (!ulong.TryParse(config?.MemberFeedChannelId, out var channel))
            {
                return;
            }

            await _posting.WaitAsync();

            try
            {
                if (request.PosterUrl == null && item?.PosterUrl != null)
                {
                    request.PosterUrl = item.PosterUrl;
                    _requests.SetFields(request, r => r.PosterUrl);
                }

                // Whoever changed the request may have read it before its card was posted, or before it changed again.
                var current = _requests.Find(request.Id) ?? request;
                var posted = current.FeedMessageId;
                request.FeedMessageId = await PlaceAsync(channel, posted, BelongsIn(config, current) ? RequestCards.FeedCard(current) : null);

                if (request.FeedMessageId != posted)
                {
                    _requests.SetFields(request, r => r.FeedMessageId);
                }
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Request {0}: its feed card could not be brought up to date", request.Id);
            }
            finally
            {
                _posting.Release();
            }
        }

        public void HandleAsync(DiscordReadyEvent message) => CatchUpAsync().GetAwaiter().GetResult();

        // Cards of titles that have left the feed, still in it because Discord was away or refused.
        private async Task CatchUpAsync()
        {
            if (_configs.FindByGuild(_gateway.GuildId.ToString()) is not { } config)
            {
                return;
            }

            foreach (var request in _requests.All().Where(r => r.FeedMessageId != null && !BelongsIn(config, r)))
            {
                await UpdateAsync(request);
            }
        }

        // Someone's own request, approved since the feed began. An import's requests are the old bot's history.
        private static bool BelongsIn(DiscordGuildConfig config, Request request) =>
            request is { HasRequester: true, Imported: false } &&
            request.Decided >= config.MemberFeedStarted &&
            (request.Status == RequestStatus.Approved || (request.Status == RequestStatus.Available && request.FeedMessageId != null));

        // The message the card is in afterwards; null when there's no card.
        private async Task<string> PlaceAsync(ulong channel, string posted, InteractionReply card)
        {
            var hasMessage = ulong.TryParse(posted, out var message);

            if (card == null)
            {
                // One Discord didn't delete is tried again at the next start.
                return hasMessage && !await _gateway.DeleteMessageAsync(channel, message) ? posted : null;
            }

            return hasMessage && await _gateway.EditMessageAsync(channel, message, card) ? posted : (await _gateway.SendMessageAsync(channel, card)).ToString();
        }
    }
}
