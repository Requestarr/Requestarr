using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FluentAssertions;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Discord.Waiting;

namespace Requestarr.Core.Test.Discord.Harness
{
    // Answers a simulated press or command with real messages in the dev server, which the bot posts and edits itself: no
    // user account is automated. What only the member would see is an ordinary message here, so it can be read back.
    public class LiveResponder : IInteractionResponder
    {
        private readonly IDirectMessages _server;
        private readonly ulong _channel;

        private ulong? _message;

        public LiveResponder(IDirectMessages server, ulong channel, ulong? message)
        {
            _server = server;
            _channel = channel;
            _message = message;
        }

        public bool HasResponded { get; private set; }

        public bool HasPrivateReplies => false;

        public Task<ulong?> MessageIdAsync() => Task.FromResult(_message);

        public Task DeferAsync(bool ephemeral = false)
        {
            HasResponded = true;
            return Task.CompletedTask;
        }

        public async Task RespondAsync(InteractionReply reply)
        {
            HasResponded = true;
            _message = await _server.SendNowAsync(_channel, reply);
        }

        public Task FollowupAsync(InteractionReply reply) => _server.SendNowAsync(_channel, reply);

        public Task UpdateMessageAsync(InteractionReply reply)
        {
            HasResponded = true;
            return EditAsync(reply);
        }

        public async Task EditAsync(InteractionReply reply)
        {
            if (_message is { } message)
            {
                (await _server.EditNowAsync(_channel, message, reply)).Should().BeTrue("Discord takes the change");
                return;
            }

            _message = await _server.SendNowAsync(_channel, reply);
        }

        public async Task ReplaceMessageAsync(InteractionReply reply)
        {
            var replaced = _message.Value;
            _message = await _server.SendNowAsync(_channel, reply);
            await _server.DeleteNowAsync(_channel, replaced);
        }

        public Task DeleteOriginalAsync() => _server.DeleteNowAsync(_channel, _message.Value);

        public Task DeletePrivateRepliesAsync() => Task.CompletedTask;

        public Task ShowModalAsync(InteractionModal modal) => Task.CompletedTask;

        public Task SuggestAsync(IReadOnlyList<InteractionChoice> choices) => Task.CompletedTask;
    }

    // The updates that wait as they are now: a restart in a check makes new ones, and the server connection stays.
    public class CurrentHeldUpdates : IHeldUpdates
    {
        private readonly Func<IHeldUpdates> _now;

        public CurrentHeldUpdates(Func<IHeldUpdates> now)
        {
            _now = now;
        }

        public Task<ulong> SendAsync(ulong channel, InteractionReply message) => _now().SendAsync(channel, message);
        public Task<bool> EditAsync(ulong channel, ulong message, InteractionReply edited) => _now().EditAsync(channel, message, edited);
        public Task<bool> DeleteAsync(ulong channel, ulong message) => _now().DeleteAsync(channel, message);
        public Task<ulong?> HoldRepostAsync(ulong channel, ulong old, InteractionReply message) => _now().HoldRepostAsync(channel, old, message);
        public bool IsWaiting(string message) => _now().IsWaiting(message);
        public Task SettleAsync(ulong channel, ulong message) => _now().SettleAsync(channel, message);
        public Task PostDueAsync(ulong channel) => _now().PostDueAsync(channel);
        public Task PostAllDueAsync() => _now().PostAllDueAsync();
    }
}
