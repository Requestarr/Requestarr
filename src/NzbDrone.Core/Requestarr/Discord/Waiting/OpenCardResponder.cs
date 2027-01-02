using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Discord.Interactions;

namespace Requestarr.Core.Discord.Waiting
{
    // Passes a handler's answers on, and notes which message is left open by them and which is finished. A box can't become
    // an older kind of message, so what follows one is fitted to it here, and handlers needn't know.
    public class OpenCardResponder : IInteractionResponder
    {
        private readonly IInteractionResponder _inner;
        private readonly DiscordInteraction _interaction;
        private readonly IOpenCards _cards;
        private readonly IHeldUpdates _held;
        private readonly DateTime _at;

        private ulong? _message;
        private ulong? _privateReply;
        private InteractionReply _shown;
        private bool _isBox;
        private bool _hasShown;

        public OpenCardResponder(IInteractionResponder inner, DiscordInteraction interaction, IOpenCards cards, IHeldUpdates held, PressedCard pressed, DateTime at)
        {
            _inner = inner;
            _interaction = interaction;
            _cards = cards;
            _held = held;
            _at = at;
            _message = interaction.MessageId;
            _isBox = interaction.IsOnCards;
            Pressed = pressed;
            _shown = pressed?.Shown;
        }

        public PressedCard Pressed { get; }

        // A gray card was pressed and is still there, but nothing that followed drew it again.
        public bool MustShowAgain => Pressed is { WasLeft: true } && !_hasShown && _message is { } message && _cards.IsCard(message);

        public bool HasResponded => _inner.HasResponded;
        public bool HasPrivateReplies => _inner.HasPrivateReplies;

        public Task DeferAsync(bool ephemeral = false) => _inner.DeferAsync(ephemeral);
        public Task FollowupAsync(InteractionReply reply) => _inner.FollowupAsync(reply);
        public Task<ulong?> MessageIdAsync() => _inner.MessageIdAsync();
        public Task ShowModalAsync(InteractionModal modal) => _inner.ShowModalAsync(modal);
        public Task SuggestAsync(IReadOnlyList<InteractionChoice> choices) => _inner.SuggestAsync(choices);

        public async Task DeletePrivateRepliesAsync()
        {
            if (_privateReply is { } card)
            {
                _cards.Close(card);
            }

            await _inner.DeletePrivateRepliesAsync();
        }

        public async Task RespondAsync(InteractionReply reply)
        {
            // A note beside an open card: the card is drawn again too, so its edge is pink and it can still turn gray later.
            if (Pressed != null && reply.Ephemeral && !reply.IsOpen)
            {
                await _inner.UpdateMessageAsync(Pressed.Shown);
                await NoteAsync(Pressed.Shown);
                await _inner.FollowupAsync(reply);
                return;
            }

            await _inner.RespondAsync(reply);

            // From here on, what's edited is this answer.
            _message = null;
            await NoteAsync(reply);
        }

        public async Task UpdateMessageAsync(InteractionReply reply)
        {
            if (NeedsNewMessage(reply))
            {
                await _inner.DeferAsync();
                await ReplaceMessageAsync(reply);
                return;
            }

            var fitted = Fit(reply);
            await _inner.UpdateMessageAsync(fitted);
            await NoteAsync(fitted);
        }

        public async Task EditAsync(InteractionReply reply)
        {
            if (NeedsNewMessage(reply))
            {
                await ReplaceMessageAsync(reply);
                return;
            }

            var fitted = Fit(reply);
            await _inner.EditAsync(fitted);
            await NoteAsync(fitted);
        }

        public async Task ReplaceMessageAsync(InteractionReply reply)
        {
            await _inner.ReplaceMessageAsync(reply);

            if (_message is { } replaced)
            {
                _cards.Close(replaced);
            }

            _message = await _inner.MessageIdAsync();
            _shown = null;
            await NoteAsync(reply);
        }

        public async Task DeleteOriginalAsync()
        {
            // Finished with, even if Discord won't delete it.
            if (_message is { } message)
            {
                _cards.Close(message);
            }

            await _inner.DeleteOriginalAsync();
        }

        // A title's picture and details are the older kind of message.
        private bool NeedsNewMessage(InteractionReply reply) => _isBox && !reply.IsCards && reply.Embeds.Any();

        private InteractionReply Fit(InteractionReply reply) => _isBox && !reply.IsCards ? OpenCardLook.Unboxed(reply) : OpenCardLook.Finished(reply, _shown);

        private async Task NoteAsync(InteractionReply reply)
        {
            _isBox = reply.IsCards;
            _hasShown = true;
            _shown = reply.IsOpen ? reply : null;

            if (reply.IsOpen && await _inner.MessageIdAsync() is { } shown)
            {
                _message = shown;
                _privateReply = reply.Ephemeral && shown != _interaction.MessageId ? shown : null;

                var card = new OpenCard
                {
                    ChannelId = _interaction.ChannelId.ToString(),
                    MessageId = shown.ToString(),
                    IsPrivate = reply.Ephemeral || Pressed?.Card.IsPrivate == true,
                    LastPress = _at,
                    Shown = OpenCardLook.Store(reply)
                };
                _cards.Show(card, _inner);
            }
            else if (_message is { } message)
            {
                _cards.Close(message);
                await _held.SettleAsync(_interaction.ChannelId, message);
            }
        }
    }
}
