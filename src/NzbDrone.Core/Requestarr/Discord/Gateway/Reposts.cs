using System;
using System.Threading.Tasks;
using NLog;
using Requestarr.Core.Discord.Interactions;

namespace Requestarr.Core.Discord.Gateway
{
    public static class Reposts
    {
        // A message that has news goes to the bottom of its channel: the old one is deleted and the new one posted, so it
        // notifies. If the old one can't be deleted, the new one is posted anyway and the old one loses its buttons. While
        // the member has something open there, all of it waits.
        public static async Task<ulong> RepostAsync(this IDiscordGuildGateway gateway, ulong channel, ulong old, InteractionReply reply, Logger logger)
        {
            if (await gateway.HoldRepostAsync(channel, old, reply) is { } waiting)
            {
                return waiting;
            }

            await RemoveAsync(old, reply, () => gateway.DeleteMessageAsync(channel, old), stripped => gateway.EditMessageAsync(channel, old, stripped), logger);

            return await gateway.SendMessageAsync(channel, reply);
        }

        // Takes away a message whose news is in a newer one.
        public static async Task RemoveAsync(ulong old, InteractionReply news, Func<Task<bool>> delete, Func<InteractionReply, Task> edit, Logger logger)
        {
            var deleted = false;

            try
            {
                deleted = await delete();
            }
            catch (Exception ex)
            {
                logger.Debug(ex, "Could not delete message {0}", old);
            }

            if (!deleted)
            {
                try
                {
                    await edit(new InteractionReply { Content = news.Content, KeepEmbeds = true });
                }
                catch (Exception ex)
                {
                    logger.Debug(ex, "Could not strip the buttons from message {0}", old);
                }
            }
        }
    }
}
