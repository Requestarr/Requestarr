using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Extensions;
using Requestarr.Core.MediaServers;

namespace Requestarr.Core.Portal
{
    // Which member each of the server's users most likely is, by name: the account's name or its email's first part
    // against the member's name in Requestarr and their Discord username. Each member is suggested once, for the
    // closest of the users it matches, so linking every suggestion never links one member twice. The server's owner comes
    // after a friend who matches as well: a friend's suggestion can start ticked, the owner's never does.
    public static class ServerUserMatching
    {
        // Names shorter than this only match exactly: "al" is close to too many.
        private const int ShortestClose = 4;

        // How many letters may differ for every this many in the shorter name: "eazycheaz" and "easycheese" are close.
        private const int LettersPerDifference = 4;

        public static IReadOnlyDictionary<string, (int MemberId, ServerUserMatch Match)> Suggest(
            IReadOnlyList<MediaServerShare> users, IReadOnlyList<(int Id, IReadOnlyList<string> Names)> members)
        {
            var pairs = from user in users
                        from member in members
                        let score = Score(Names(user), member.Names)
                        where score.Match != ServerUserMatch.None
                        orderby score.Match descending, score.Distance, user.OwnsServer
                        select (user.Id, MemberId: member.Id, score.Match);

            var suggested = new Dictionary<string, (int, ServerUserMatch)>();
            var used = new HashSet<int>();

            foreach (var (userId, memberId, match) in pairs)
            {
                if (!suggested.ContainsKey(userId) && used.Add(memberId))
                {
                    suggested[userId] = (memberId, match);
                }
            }

            return suggested;
        }

        private static IEnumerable<string> Names(MediaServerShare user) =>
            new[] { user.Username, user.Email?.Split('@')[0] };

        // The best of every pair of names: the same once letters, digits and accents are all that's compared, or close.
        private static (ServerUserMatch Match, int Distance) Score(IEnumerable<string> userNames, IEnumerable<string> memberNames)
        {
            var best = (Match: ServerUserMatch.None, Distance: int.MaxValue);

            foreach (var a in userNames.Select(Plain).Where(n => n.Length > 0))
            {
                foreach (var b in memberNames.Select(Plain).Where(n => n.Length > 0))
                {
                    var score = Compare(a, b);

                    if (score.Match > best.Match || (score.Match == best.Match && score.Distance < best.Distance))
                    {
                        best = score;
                    }
                }
            }

            return best;
        }

        private static (ServerUserMatch Match, int Distance) Compare(string a, string b)
        {
            if (a == b)
            {
                return (ServerUserMatch.Same, 0);
            }

            var shorter = Math.Min(a.Length, b.Length);

            if (shorter < ShortestClose)
            {
                return (ServerUserMatch.None, int.MaxValue);
            }

            // One name inside the other ("chad" in "chadwick"): close, by how much is left over.
            if (a.Contains(b) || b.Contains(a))
            {
                return (ServerUserMatch.Close, Math.Abs(a.Length - b.Length));
            }

            var distance = a.LevenshteinDistance(b);

            return distance <= Math.Max(1, shorter / LettersPerDifference)
                ? (ServerUserMatch.Close, distance)
                : (ServerUserMatch.None, int.MaxValue);
        }

        private static string Plain(string name) =>
            string.IsNullOrWhiteSpace(name) ? string.Empty : new string(name.RemoveAccent().ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    }
}
