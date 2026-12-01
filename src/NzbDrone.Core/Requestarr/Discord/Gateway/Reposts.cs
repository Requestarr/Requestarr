using System;
using System.Threading.Tasks;
using NLog;
using Requestarr.Core.Discord.Interactions;

namespace Requestarr.Core.Discord.Gateway
{
    public static class Reposts
    {
        // A message that has news goes to the bottom of its channel: the old one is deleted and the new one posted, so it
        // notifies. If the old one can't be deleted, the new one is posted anyway and the old one loses its buttons.
        public static async Task<ulong> RepostAsync(this IDiscordGuildGateway gateway, ulong channel, ulong old, InteractionReply reply, Logger logger)
        {
            var deleted = false;

            try
            {
                deleted = await gateway.DeleteMessageAsync(channel, old);
            }
            catch (Exception ex)
            {
                logger.Debug(ex, "Could not delete message {0}", old);
            }

            if (!deleted)
            {
                try
                {
                    await gateway.EditMessageAsync(channel, old, new InteractionReply { Content = reply.Content, KeepEmbeds = true });
                }
                catch (Exception ex)
                {
                    logger.Debug(ex, "Could not strip the buttons from message {0}", old);
                }
            }

            return await gateway.SendMessageAsync(channel, reply);
        }
    }
}
