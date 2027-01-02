using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Discord.Net;
using NLog;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;

namespace Requestarr.Core.Discord.Waiting
{
    // Everything Requestarr posts, edits or deletes in a channel comes through here. While a member has something open in
    // theirs, what would be posted below it waits, kept up to date, and is posted once when nothing is open any more.
    public interface IHeldUpdates
    {
        Task<ulong> SendAsync(ulong channel, InteractionReply message);
        Task<bool> EditAsync(ulong channel, ulong message, InteractionReply edited);
        Task<bool> DeleteAsync(ulong channel, ulong message);

        // Instead of deleting a message and posting its news below: null when nothing is open, so it goes ahead.
        Task<ulong?> HoldRepostAsync(ulong channel, ulong old, InteractionReply message);

        // Whether the message with this ID hasn't been posted yet.
        bool IsWaiting(string message);

        // What was waiting to take this message's place isn't needed: the member just had it change in front of them.
        Task SettleAsync(ulong channel, ulong message);

        // Posts what waited, in the order it happened, unless something is open.
        Task PostDueAsync(ulong channel);
        Task PostAllDueAsync();
    }

    public class HeldUpdates : IHeldUpdates
    {
        // Discord's own IDs stay below this for the next sixty years.
        private const ulong FirstId = 1UL << 63;

        // One Discord keeps failing to post is given up after this long, so it can't hold back the rest for good.
        private static readonly TimeSpan TriedFor = TimeSpan.FromDays(1);

        private static readonly Regex Ping = new(@"^<@!?\d+>", RegexOptions.Compiled);

        private readonly IHeldUpdateRepository _updates;
        private readonly IOpenCards _open;
        private readonly Lazy<IDirectMessages> _direct;
        private readonly IEventAggregator _events;
        private readonly Logger _logger;

        // One change at a time to what waits in a channel, so an update can't be posted while it's being changed.
        private readonly ConcurrentDictionary<ulong, SemaphoreSlim> _turns = new();

        public HeldUpdates(IHeldUpdateRepository updates, IOpenCards open, Lazy<IDirectMessages> direct, IEventAggregator events, Logger logger)
        {
            _updates = updates;
            _open = open;
            _direct = direct;
            _events = events;
            _logger = logger;
        }

        public Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

        private static ulong IdOf(HeldUpdate update) => FirstId + (ulong)update.Id;

        private HeldUpdate Find(ulong message) => message < FirstId ? null : _updates.Find((int)(message - FirstId));

        public bool IsWaiting(string message) => ulong.TryParse(message, out var id) && Find(id) is { PostedAs: null };

        private async Task<IDisposable> TurnAsync(ulong channel)
        {
            var turn = _turns.GetOrAdd(channel, _ => new SemaphoreSlim(1, 1));
            await turn.WaitAsync();

            return new Turn(turn);
        }

        // Behind something that's open, and behind what already waits, so nothing overtakes it.
        private bool MustWait(ulong channel) => _open.MustWait(channel) || (!_open.IsAnswering(channel) && _updates.Waiting(channel).Any());

        public async Task<ulong> SendAsync(ulong channel, InteractionReply message)
        {
            if (!message.NeverWaits && MustWait(channel))
            {
                using var turn = await TurnAsync(channel);

                // It may all have been posted while this had to wait for its turn.
                if (MustWait(channel))
                {
                    var same = message.About == null ? null : _updates.Waiting(channel).FirstOrDefault(u => u.About == message.About);
                    return Hold(same ?? new HeldUpdate { ChannelId = channel.ToString(), About = message.About }, message);
                }
            }

            return await _direct.Value.SendNowAsync(channel, message);
        }

        public async Task<ulong?> HoldRepostAsync(ulong channel, ulong old, InteractionReply message)
        {
            if (!MustWait(channel))
            {
                return null;
            }

            using var turn = await TurnAsync(channel);

            if (!MustWait(channel))
            {
                return null;
            }

            var earlier = Find(old);

            if (earlier is { PostedAs: null })
            {
                await ShowWhereItIsAsync(channel, earlier.Replaces, message);
                return Hold(earlier, message);
            }

            // Its place in the channel is now this one's; the earlier one's number means nothing any more.
            var replaces = earlier == null ? old.ToString() : earlier.PostedAs;

            if (earlier != null)
            {
                _updates.Delete(earlier);
            }

            await ShowWhereItIsAsync(channel, replaces, message);
            return Hold(new HeldUpdate { ChannelId = channel.ToString(), Replaces = replaces }, message);
        }

        private ulong Hold(HeldUpdate update, InteractionReply message)
        {
            update.Held = Now();
            update.Message = OpenCardLook.Store(Newer(update, message));
            return IdOf(_updates.Upsert(update));
        }

        // The message it will replace already shows the news, without a ping, unless it's what the member has open.
        private async Task ShowWhereItIsAsync(ulong channel, string replaces, InteractionReply message)
        {
            if (!ulong.TryParse(replaces, out var old) || _open.IsCard(old))
            {
                return;
            }

            try
            {
                await _direct.Value.EditNowAsync(channel, old, message);
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Message {0} could not be edited while its update waits", old);
            }
        }

        // The waiting message with what's new: still with its ping, and with its picture when the news has none of its own.
        private static InteractionReply Newer(HeldUpdate update, InteractionReply message)
        {
            if (update.Message == null)
            {
                return message;
            }

            var before = OpenCardLook.Read(update.Message);
            var ping = Ping.Match(before.Content ?? string.Empty).Value;
            var content = ping.Length == 0 || message.Content?.StartsWith(ping, StringComparison.Ordinal) == true ? message.Content : $"{ping}\n{message.Content}";

            return message with
            {
                Content = content,
                Embeds = message.KeepEmbeds ? before.Embeds : message.Embeds,
                KeepEmbeds = message.KeepEmbeds && before.KeepEmbeds
            };
        }

        public async Task<bool> EditAsync(ulong channel, ulong message, InteractionReply edited)
        {
            if (message < FirstId)
            {
                return await ClosingAsync(channel, message, shown => _direct.Value.EditNowAsync(channel, message, OpenCardLook.Finished(edited, shown)));
            }

            using var turn = await TurnAsync(channel);

            if (Find(message) is not { } update)
            {
                return false;
            }

            if (update.PostedAs != null)
            {
                return await _direct.Value.EditNowAsync(channel, ulong.Parse(update.PostedAs), edited);
            }

            if (ulong.TryParse(update.Replaces, out var shownAs) && _open.IsPressed(shownAs))
            {
                // The answer to what they just pressed on the message it would replace: that one changes, and nothing follows.
                MarkPosted(update, shownAs);
                return await _direct.Value.EditNowAsync(channel, shownAs, edited);
            }

            // Not news of its own: it keeps its place in the order.
            update.Message = OpenCardLook.Store(Newer(update, edited));
            _updates.Update(update);
            await ShowWhereItIsAsync(channel, update.Replaces, edited);
            return true;
        }

        // Changes or deletes a message, which closes the card it may have been: what waited for it is posted.
        private async Task<bool> ClosingAsync(ulong channel, ulong message, Func<InteractionReply, Task<bool>> change)
        {
            var shown = _open.Close(message);
            var done = await change(shown);

            if (shown != null && !_open.IsAnswering(channel))
            {
                await PostDueAsync(channel);
            }

            return done;
        }

        public async Task<bool> DeleteAsync(ulong channel, ulong message)
        {
            if (message < FirstId)
            {
                return await ClosingAsync(channel, message, _ => _direct.Value.DeleteNowAsync(channel, message));
            }

            using var turn = await TurnAsync(channel);

            if (Find(message) is not { } update)
            {
                return false;
            }

            _updates.Delete(update);
            return !ulong.TryParse(update.PostedAs ?? update.Replaces, out var real) || await _direct.Value.DeleteNowAsync(channel, real);
        }

        public async Task SettleAsync(ulong channel, ulong message)
        {
            var id = message.ToString();
            using var turn = await TurnAsync(channel);

            foreach (var update in _updates.Waiting(channel).Where(u => u.Replaces == id))
            {
                MarkPosted(update, message);
            }
        }

        public async Task PostAllDueAsync()
        {
            foreach (var channel in _updates.Waiting().Select(u => ulong.Parse(u.ChannelId)).Distinct().ToList())
            {
                await PostDueAsync(channel);
            }
        }

        public async Task PostDueAsync(ulong channel)
        {
            using var turn = await TurnAsync(channel);

            while (!_open.MustWait(channel) && _updates.Waiting(channel).FirstOrDefault() is { } update && await PostAsync(channel, update))
            {
                _logger.Debug("Posted an update that waited since {0:u}", update.Held);
            }
        }

        // False when Discord is away or has trouble: it's tried again within a minute (OpenCards).
        private async Task<bool> PostAsync(ulong channel, HeldUpdate update)
        {
            if (!_direct.Value.IsConnected)
            {
                return false;
            }

            var message = OpenCardLook.Read(update.Message);
            ulong posted;

            try
            {
                posted = await _direct.Value.SendNowAsync(channel, message);
            }
            catch (Exception ex)
            {
                if (!IsRefusal(ex) && update.Held + TriedFor > Now())
                {
                    _logger.Debug(ex, "An update that waited could not be posted in channel {0} yet", channel);
                    return false;
                }

                _logger.Warn(ex, "An update that waited could not be posted in channel {0}", channel);
                _updates.Delete(update);
                return true;
            }

            var replaced = update.Replaces;
            MarkPosted(update, posted);

            if (ulong.TryParse(replaced, out var old))
            {
                await Reposts.RemoveAsync(old, message, () => _direct.Value.DeleteNowAsync(channel, old), stripped => _direct.Value.EditNowAsync(channel, old, stripped), _logger);
            }

            return true;
        }

        // Discord won't take it however often it's tried: the channel is gone, say.
        private static bool IsRefusal(Exception ex) =>
            ex is HttpException { HttpCode: >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError and not (HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout) };

        private void MarkPosted(HeldUpdate update, ulong message)
        {
            // Told before it counts as posted, so a time limit has moved by the time anyone looks at it.
            _events.PublishEvent(new HeldUpdatePostedEvent { Message = IdOf(update).ToString(), Held = update.Held, Posted = Now() });

            update.PostedAs = message.ToString();
            update.Message = null;
            update.Replaces = null;
            _updates.Update(update);
        }

        private sealed class Turn : IDisposable
        {
            private readonly SemaphoreSlim _taken;

            public Turn(SemaphoreSlim taken)
            {
                _taken = taken;
            }

            public void Dispose() => _taken.Release();
        }
    }
}
