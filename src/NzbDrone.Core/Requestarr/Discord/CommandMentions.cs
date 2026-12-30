using System.Collections.Concurrent;
using System.Collections.Generic;

namespace Requestarr.Core.Discord
{
    // How a message names one of the bot's slash commands: as a mention Discord shows as a clickable command once the bot
    // knows the command's ID (it learns them when it registers its commands, or reads them back), by name until then.
    // "admin requests" is a part of /admin and has its ID.
    public static class CommandMentions
    {
        private static readonly ConcurrentDictionary<string, ulong> Ids = new();

        public static void Learn(IEnumerable<(string Name, ulong Id)> commands)
        {
            Ids.Clear();

            foreach (var (name, id) in commands)
            {
                Ids[name] = id;
            }
        }

        public static string Of(string command) => Ids.TryGetValue(command.Split(' ')[0], out var id) ? $"</{command}:{id}>" : $"`/{command}`";
    }
}
