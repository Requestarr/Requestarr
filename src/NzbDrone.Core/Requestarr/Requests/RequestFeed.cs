using System;
using System.Threading;
using System.Threading.Tasks;
using NLog;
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

    public class RequestFeed : IRequestFeed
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

                // Whoever changed the request may have read it before its card was posted.
                var posted = _requests.Find(request.Id)?.FeedMessageId;
                request.FeedMessageId = await PlaceAsync(channel, posted, BelongsIn(config, request) ? RequestCards.FeedCard(request) : null);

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

        // Someone's own request, approved since the feed began. An import's requests are the old bot's history.
        private static bool BelongsIn(DiscordGuildConfig config, Request request) =>
            request is { HasRequester: true, Imported: false, Status: RequestStatus.Approved or RequestStatus.Available } && request.Decided >= config.MemberFeedStarted;

        // The message the card is in afterwards; null when there's no card.
        private async Task<string> PlaceAsync(ulong channel, string posted, InteractionReply card)
        {
            var hasMessage = ulong.TryParse(posted, out var message);

            if (card == null)
            {
                if (hasMessage)
                {
                    await _gateway.DeleteMessageAsync(channel, message);
                }

                return null;
            }

            return hasMessage && await _gateway.EditMessageAsync(channel, message, card) ? posted : (await _gateway.SendMessageAsync(channel, card)).ToString();
        }
    }
}
