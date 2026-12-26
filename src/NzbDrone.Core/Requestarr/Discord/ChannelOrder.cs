using System.Collections.Generic;
using System.Linq;

namespace Requestarr.Core.Discord
{
    public static class ChannelOrder
    {
        // The channels (or groups) now in this order, with the wanted ones in theirs: they share out the places they
        // already hold, so everything else stays where it is.
        public static IReadOnlyList<ulong> Arrange(IReadOnlyList<ulong> current, IReadOnlyList<ulong> wanted)
        {
            var next = new Queue<ulong>(wanted.Where(current.Contains));
            var moving = next.ToHashSet();

            return current.Select(id => moving.Contains(id) ? next.Dequeue() : id).ToList();
        }
    }
}
