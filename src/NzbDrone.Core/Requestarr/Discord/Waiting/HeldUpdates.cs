using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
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
        Task SettleAsync(ulong message);

        // Posts what waited, in the order it happened, unless something is open.
        Task PostDueAsync(ulong channel);
        Task PostAllDueAsync();
    }

    public class HeldUpdates : IHeldUpdates
    {
        // Discord's own IDs stay below this for the next sixty years.
        private const ulong FirstId = 1UL << 63;

        private static readonly Regex Ping = new(@"^<@!?\d+>", RegexOptions.Compiled);

        private readonly IHeldUpdateRepository _updates;
        private readonly IOpenCards _open;
        private readonly Lazy<IDirectMessages> _direct;
        private readonly IEventAggregator _events;
        private readonly Logger _logger;

        // One change to what waits at a time, so an update can't be posted while it's being changed.
        private readonly SemaphoreSlim _gate = new(1, 1);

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

        public async Task<ulong> SendAsync(ulong channel, InteractionReply message)
        {
            if (message.NeverWaits || !_open.MustWait(channel))
            {
                return await _direct.Value.SendNowAsync(channel, message);
            }

            await _gate.WaitAsync();

            try
            {
                var same = message.About == null ? null : _updates.Waiting(channel).FirstOrDefault(u => u.About == message.About);
                return Hold(same ?? new HeldUpdate { ChannelId = channel.ToString(), About = message.About }, message);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<ulong?> HoldRepostAsync(ulong channel, ulong old, InteractionReply message)
        {
            if (!_open.MustWait(channel))
            {
                return null;
            }

            await _gate.WaitAsync();

            try
            {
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
            finally
            {
                _gate.Release();
            }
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

            return message with { Content = content, Embeds = message.KeepEmbeds ? before.Embeds : message.Embeds, KeepEmbeds = message.KeepEmbeds && before.KeepEmbeds };
        }

        public async Task<bool> EditAsync(ulong channel, ulong message, InteractionReply edited)
        {
            if (message < FirstId)
            {
                _open.Close(message);
                return await _direct.Value.EditNowAsync(channel, message, edited);
            }

            await _gate.WaitAsync();

            try
            {
                if (Find(message) is not { } update)
                {
                    return false;
                }

                if (update.PostedAs != null)
                {
                    return await _direct.Value.EditNowAsync(channel, ulong.Parse(update.PostedAs), edited);
                }

                // Not news of its own: it keeps its place in the order.
                update.Message = OpenCardLook.Store(Newer(update, edited));
                _updates.Update(update);
                await ShowWhereItIsAsync(channel, update.Replaces, edited);
                return true;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<bool> DeleteAsync(ulong channel, ulong message)
        {
            if (message < FirstId)
            {
                _open.Close(message);
                return await _direct.Value.DeleteNowAsync(channel, message);
            }

            await _gate.WaitAsync();

            try
            {
                if (Find(message) is not { } update)
                {
                    return false;
                }

                _updates.Delete(update);
                return !ulong.TryParse(update.PostedAs ?? update.Replaces, out var real) || await _direct.Value.DeleteNowAsync(channel, real);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task SettleAsync(ulong message)
        {
            var id = message.ToString();
            await _gate.WaitAsync();

            try
            {
                foreach (var update in _updates.Waiting().Where(u => u.Replaces == id))
                {
                    _events.PublishEvent(new HeldUpdatePostedEvent { Message = IdOf(update).ToString(), Held = update.Held, Posted = Now() });
                    Posted(update, message);
                }
            }
            finally
            {
                _gate.Release();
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
            await _gate.WaitAsync();

            try
            {
                while (!_open.MustWait(channel) && _updates.Waiting(channel).FirstOrDefault() is { } update && await PostAsync(channel, update))
                {
                    _logger.Debug("Posted an update that waited since {0:u}", update.Held);
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        // False when Discord is away: it's posted when it's back.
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
                if (!_direct.Value.IsConnected)
                {
                    return false;
                }

                _logger.Warn(ex, "An update that waited could not be posted in channel {0}", channel);
                _updates.Delete(update);
                return true;
            }

            // Told before it counts as posted, so a time limit has moved by the time anyone looks at it.
            _events.PublishEvent(new HeldUpdatePostedEvent { Message = IdOf(update).ToString(), Held = update.Held, Posted = Now() });
            var replaced = update.Replaces;
            Posted(update, posted);

            if (ulong.TryParse(replaced, out var old))
            {
                await Reposts.RemoveAsync(old, message, () => _direct.Value.DeleteNowAsync(channel, old), stripped => _direct.Value.EditNowAsync(channel, old, stripped), _logger);
            }

            return true;
        }

        private void Posted(HeldUpdate update, ulong message)
        {
            update.PostedAs = message.ToString();
            update.Message = null;
            update.Replaces = null;
            _updates.Update(update);
        }
    }
}
