using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Announcements;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Library;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Admin
{
    public enum AdminFeedKind
    {
        Repair,
        Replace,
        Upgrade
    }

    // What somebody asked for with /repair, /replace or /upgrade: one message in the admins' feed, changed where it is as
    // it goes on.
    public class AdminFeedCard : ModelBase
    {
        public AdminFeedKind Kind { get; set; }

        // As they were called when they asked.
        public string Who { get; set; }
        public string What { get; set; }
        public string Why { get; set; }
        public string Result { get; set; }

        public string MessageId { get; set; }

        // The message says what the card does. False while Discord is away, or has refused it.
        public bool IsPosted { get; set; }
    }

    public interface IAdminFeedCardRepository : IBasicRepository<AdminFeedCard>
    {
        List<AdminFeedCard> Behind();
    }

    public class AdminFeedCardRepository : BasicRepository<AdminFeedCard>, IAdminFeedCardRepository
    {
        public AdminFeedCardRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<AdminFeedCard> Behind() => Query(c => c.IsPosted == false);
    }

    // The admins' channel of who asked for what, and why, and how it ended. What needs an admin is in the admin channel.
    public interface IAdminFeed
    {
        // The new card's ID, to say how it went.
        Task<int> AskedAsync(AdminFeedKind kind, int userId, AdminFeedNews news);

        // The same in two steps, for a card somebody may answer before it's posted.
        int Add(AdminFeedKind kind, int userId, AdminFeedNews news);
        Task PostAsync(int cardId);

        // An ask that came to nothing at once. Without a name in the news, the title's as its app was last read.
        Task FailedAsync(AdminFeedKind kind, int userId, (int BackendId, int ItemId) title, AdminFeedNews news);

        // Nothing for something asked before there was a feed.
        Task ResultAsync(int? cardId, string result);

        // Whatever Discord didn't take when it was sent.
        Task CatchUpAsync();
    }

    public record AdminFeedNews(string What, string Why, string Result);

    public class AdminFeed : IAdminFeed, IHandleAsync<DiscordReadyEvent>
    {
        // One card at a time: a start that catches up never posts one that is just being posted.
        private readonly SemaphoreSlim _showing = new(1, 1);
        private readonly IAdminFeedCardRepository _cards;
        private readonly IRequestarrUserRepository _users;
        private readonly IDiscordGuildConfigRepository _configs;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IBackendService _backends;
        private readonly ILibraryTitles _titles;
        private readonly Logger _logger;

        public AdminFeed(IAdminFeedCardRepository cards,
                         IRequestarrUserRepository users,
                         IDiscordGuildConfigRepository configs,
                         IDiscordGuildGateway gateway,
                         IBackendService backends,
                         ILibraryTitles titles,
                         Logger logger)
        {
            _cards = cards;
            _users = users;
            _configs = configs;
            _gateway = gateway;
            _backends = backends;
            _titles = titles;
            _logger = logger;
        }

        public async Task<int> AskedAsync(AdminFeedKind kind, int userId, AdminFeedNews news)
        {
            var card = Add(kind, userId, news);
            await PostAsync(card);

            return card;
        }

        public int Add(AdminFeedKind kind, int userId, AdminFeedNews news) => _cards.Insert(new AdminFeedCard
        {
            Kind = kind,
            Who = _users.Find(userId)?.DisplayName ?? $"user {userId}",
            What = news.What,
            Why = news.Why,
            Result = news.Result
        }).Id;

        public Task PostAsync(int cardId) => ShowAsync(cardId);

        public async Task FailedAsync(AdminFeedKind kind, int userId, (int BackendId, int ItemId) title, AdminFeedNews news) =>
            await AskedAsync(kind, userId, news with { What = news.What ?? await NameAsync(title) });

        private async Task<string> NameAsync((int BackendId, int ItemId) title)
        {
            var known = _backends.Find(title.BackendId) is { } instance ? await _titles.KnownAsync(new[] { instance }) : Array.Empty<KnownLibrary>();
            var named = known.SelectMany(l => l.Titles).FirstOrDefault(t => t.Id == title.ItemId);

            return named == null ? "a title" : Titles.WithYear(named.Title, named.Year);
        }

        public async Task ResultAsync(int? cardId, string result)
        {
            if (cardId is { } id)
            {
                await ShowAsync(id, result);
            }
        }

        // What Discord missed while it was away.
        public void HandleAsync(DiscordReadyEvent message) => CatchUpAsync().GetAwaiter().GetResult();

        public async Task CatchUpAsync()
        {
            foreach (var card in _cards.Behind().Select(c => c.Id).Order())
            {
                await ShowAsync(card);
            }
        }

        // Result: how it stands now; null leaves it as the card has it.
        private async Task ShowAsync(int cardId, string result = null)
        {
            await _showing.WaitAsync();

            try
            {
                if (_cards.Find(cardId) is not { } card)
                {
                    return;
                }

                if (result != null && result != card.Result)
                {
                    card.Result = result;
                    card.IsPosted = false;
                    _cards.Update(card);
                }

                if (!card.IsPosted)
                {
                    await SendAsync(card);
                }
            }
            finally
            {
                _showing.Release();
            }
        }

        private async Task SendAsync(AdminFeedCard card)
        {
            if (!ulong.TryParse(_configs.FindByGuild(_gateway.GuildId.ToString())?.AdminFeedChannelId, out var channel))
            {
                return;
            }

            var reply = new InteractionReply { Content = AdminFeedText.Card(card), Quiet = true };

            try
            {
                if (!ulong.TryParse(card.MessageId, out var message) || !await _gateway.EditMessageAsync(channel, message, reply))
                {
                    card.MessageId = (await _gateway.SendMessageAsync(channel, reply)).ToString();
                }

                card.IsPosted = true;
                _cards.Update(card);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "A card in the admins' feed could not be posted; the next check tries again");
            }
        }
    }

    public static class AdminFeedText
    {
        public static string Card(AdminFeedCard card)
        {
            var lines = new[]
            {
                $"**{card.Who}** asked to {Verb(card.Kind)} **{card.What}**",
                card.Why == null ? null : $"Why: {card.Why}",
                $"Result: {card.Result}"
            };

            return DiscordLimits.Truncate(string.Join("\n", lines.Where(l => l != null)), DiscordLimits.MessageLength);
        }

        private static string Verb(AdminFeedKind kind) => kind switch
        {
            AdminFeedKind.Repair => "repair",
            AdminFeedKind.Replace => "replace",
            _ => "upgrade"
        };
    }
}
