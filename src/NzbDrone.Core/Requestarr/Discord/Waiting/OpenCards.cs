using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Announcements;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Waiting
{
    // Every minute: cards that were left, and updates that couldn't be posted when their time came.
    public class OpenCardCheckCommand : Command
    {
        public override bool SendUpdatesToClient => false;
    }

    // The searches and cards members have open. One is open until it's finished or cancelled, or until nothing was pressed
    // on it for five minutes: then its edge turns gray, and what waited for it is posted.
    public interface IOpenCards
    {
        // Whether a member has something open in this channel of theirs. Not for the answer to what they're pressing there
        // right now, which never waits.
        bool MustWait(ulong channel);

        // Whether this runs for something a member is pressing or typing in this channel, or on this message.
        bool IsAnswering(ulong channel);
        bool IsPressed(ulong message);

        // Whether this message is a card that's open or was left.
        bool IsCard(ulong message);

        void Show(OpenCard card, IInteractionResponder through);

        // The card as it was shown; null when the message wasn't one.
        InteractionReply Close(ulong message);

        // Runs what was pressed or typed, keeping track of the card it's on or opens.
        Task<DispatchOutcome> FollowAsync(DiscordInteraction interaction, IInteractionResponder responder, Func<IInteractionResponder, Task<DispatchOutcome>> handle);

        // Turns the cards gray that were left, and posts what waited.
        Task CheckAsync();
    }

    public class OpenCards : IOpenCards, IExecute<OpenCardCheckCommand>, IHandleAsync<DiscordReadyEvent>
    {
        // A card left this long ago is forgotten: pressing it still works, as it carries its own state.
        private static readonly TimeSpan Remembered = TimeSpan.FromDays(1);

        // Who is being answered, by the code that answers them and whatever it calls.
        private static readonly AsyncLocal<Answer> Answering = new();

        private readonly object _lock = new();
        private readonly IOpenCardRepository _repository;
        private readonly IRequestarrUserRepository _users;
        private readonly Lazy<IHeldUpdates> _held;
        private readonly Lazy<IDirectMessages> _direct;
        private readonly Logger _logger;
        private readonly Lazy<Dictionary<ulong, OpenCard>> _cards;

        // How to change each card only its member sees. Gone after a restart, as Discord's permission for it is.
        private readonly Dictionary<ulong, IInteractionResponder> _through = new();

        public OpenCards(IOpenCardRepository repository, IRequestarrUserRepository users, Lazy<IHeldUpdates> held, Lazy<IDirectMessages> direct, Logger logger)
        {
            _repository = repository;
            _users = users;
            _held = held;
            _direct = direct;
            _logger = logger;
            _cards = new Lazy<Dictionary<ulong, OpenCard>>(() => _repository.All().ToDictionary(c => ulong.Parse(c.MessageId)));
        }

        public Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;
        public TimeSpan OpenFor { get; set; } = TimeSpan.FromMinutes(5);
        public Func<TimeSpan, Task> Wait { get; set; } = Task.Delay;

        public bool IsAnswering(ulong channel) => Answering.Value is { IsOver: false } answer && answer.Channel == channel;
        public bool IsPressed(ulong message) => Answering.Value is { IsOver: false } answer && answer.Message == message;

        public void Execute(OpenCardCheckCommand message) => CheckAsync().GetAwaiter().GetResult();

        public bool MustWait(ulong channel)
        {
            if (IsAnswering(channel))
            {
                return false;
            }

            var id = channel.ToString();

            lock (_lock)
            {
                if (!_cards.Value.Values.Any(c => c.ChannelId == id && !c.IsLeft))
                {
                    return false;
                }
            }

            return _users.All().Any(u => u.PrivateChannelId == id);
        }

        public bool IsCard(ulong message)
        {
            lock (_lock)
            {
                return _cards.Value.ContainsKey(message);
            }
        }

        public void Show(OpenCard card, IInteractionResponder through)
        {
            var message = ulong.Parse(card.MessageId);

            lock (_lock)
            {
                card.Id = _cards.Value.TryGetValue(message, out var shown) ? shown.Id : 0;
                _cards.Value[message] = _repository.Upsert(card);

                if (card.IsPrivate)
                {
                    _through[message] = through;
                }
            }

            _ = CheckLaterAsync(card.LastPress + OpenFor - Now());
        }

        public InteractionReply Close(ulong message)
        {
            lock (_lock)
            {
                if (!_cards.Value.Remove(message, out var card))
                {
                    return null;
                }

                _repository.Delete(card);
                _through.Remove(message);

                return OpenCardLook.Read(card.Shown);
            }
        }

        public async Task<DispatchOutcome> FollowAsync(DiscordInteraction interaction, IInteractionResponder responder, Func<IInteractionResponder, Task<DispatchOutcome>> handle)
        {
            var follower = new OpenCardResponder(responder, interaction, this, _held.Value, Pressed(interaction.MessageId), Now());
            var answer = new Answer(interaction.ChannelId, interaction.MessageId);
            Answering.Value = answer;

            try
            {
                return await handle(follower);
            }
            finally
            {
                if (follower.MustShowAgain)
                {
                    await ShowEdgeAsync(follower.Pressed, OpenCardLook.Color);
                }

                answer.IsOver = true;
                await _held.Value.PostDueAsync(interaction.ChannelId);
            }
        }

        // The card this was pressed on, open again; null for any other message.
        private PressedCard Pressed(ulong? message)
        {
            lock (_lock)
            {
                if (message is not { } id || !_cards.Value.TryGetValue(id, out var card))
                {
                    return null;
                }

                var pressed = new PressedCard(card, card.IsLeft);
                card.LastPress = Now();
                card.IsLeft = false;
                _repository.Update(card);
                _ = CheckLaterAsync(OpenFor);

                return pressed;
            }
        }

        public void HandleAsync(DiscordReadyEvent message)
        {
            List<OpenCard> open;

            lock (_lock)
            {
                open = _cards.Value.Values.Where(c => !c.IsLeft).ToList();
            }

            CheckAsync().GetAwaiter().GetResult();
            open.ForEach(c => _ = CheckLaterAsync(c.LastPress + OpenFor - Now()));
        }

        private async Task CheckLaterAsync(TimeSpan wait)
        {
            try
            {
                await Wait(wait < TimeSpan.Zero ? TimeSpan.Zero : wait);
                await CheckAsync();
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Could not look after the cards members have open");
            }
        }

        public async Task CheckAsync()
        {
            // While Discord is away nothing can change color or be posted, and nobody can press anything.
            if (!_direct.Value.IsConnected)
            {
                return;
            }

            foreach (var card in TakeLeft())
            {
                // Not one that was pressed while the others changed.
                if (IsLeft(card))
                {
                    await ShowEdgeAsync(new PressedCard(card, true), OpenCardLook.LeftColor);
                }
            }

            await _held.Value.PostAllDueAsync();
        }

        private bool IsLeft(OpenCard card)
        {
            lock (_lock)
            {
                return card.IsLeft && _cards.Value.GetValueOrDefault(ulong.Parse(card.MessageId)) == card;
            }
        }

        // The cards nothing was pressed on for long enough, now marked as left.
        private List<OpenCard> TakeLeft()
        {
            lock (_lock)
            {
                foreach (var old in _cards.Value.Where(c => c.Value.IsLeft && c.Value.LastPress + Remembered <= Now()).Select(c => c.Key).ToList())
                {
                    Close(old);
                }

                var left = _cards.Value.Values.Where(c => !c.IsLeft && c.LastPress + OpenFor <= Now()).ToList();
                left.ForEach(c => c.IsLeft = true);
                _repository.UpdateMany(left);

                return left;
            }
        }

        // Only the edge changes, where the card is. One that's gone, or that Discord no longer lets change, stays as it is.
        private async Task ShowEdgeAsync(PressedCard pressed, uint color)
        {
            var message = ulong.Parse(pressed.Card.MessageId);
            var shown = OpenCardLook.With(pressed.Shown, color);

            try
            {
                if (!pressed.Card.IsPrivate)
                {
                    await _direct.Value.EditNowAsync(ulong.Parse(pressed.Card.ChannelId), message, shown);
                }
                else if (Through(message) is { } through)
                {
                    await through.EditAsync(shown);
                }
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "The edge of message {0} could not change color", message);
            }
        }

        private IInteractionResponder Through(ulong message)
        {
            lock (_lock)
            {
                return _through.GetValueOrDefault(message);
            }
        }

        private sealed record Answer(ulong Channel, ulong? Message)
        {
            public bool IsOver { get; set; }
        }
    }

    // A card as it was when something was pressed on it. WasLeft: its edge was gray.
    public record PressedCard(OpenCard Card, bool WasLeft)
    {
        public InteractionReply Shown { get; } = OpenCardLook.Read(Card.Shown);
    }
}
