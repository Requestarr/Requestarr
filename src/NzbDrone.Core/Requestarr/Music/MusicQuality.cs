using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Requestarr.Core.Music
{
    // A Lidarr quality profile, ranked: Cutoff is where its cutoff sits in Lidarr's order of qualities (the profile stops
    // upgrading once a file reaches it), Best where the best quality it allows sits. Higher is better.
    public record QualityRank(int Id, string Name, int Cutoff, int Best);

    // The quality menu's choices, best first, and the one in use now (null when none can be told).
    public record QualityChoices(IReadOnlyList<QualityRank> Ranks, int? Current);

    public enum QualityChange
    {
        Same,
        Higher,
        Lower
    }

    // Which way a switch of an artist's quality profile goes. Lidarr keeps one order of qualities, lowest first, and every
    // profile lists them all in it: a profile ranks by where its cutoff sits in that order, and with equal cutoffs by the
    // best quality it allows. Equal in both is the same quality, whatever the names.
    public static class MusicQuality
    {
        public static QualityChange Compare(QualityRank from, QualityRank to)
        {
            if (from == null || to == null || from.Id == to.Id)
            {
                return QualityChange.Same;
            }

            var byCutoff = to.Cutoff.CompareTo(from.Cutoff);
            var order = byCutoff != 0 ? byCutoff : to.Best.CompareTo(from.Best);

            return order switch
            {
                > 0 => QualityChange.Higher,
                < 0 => QualityChange.Lower,
                _ => QualityChange.Same
            };
        }

        // Lidarr's quality profiles as it returns them, ranked by the order of qualities in the first: Lidarr's own order,
        // which each profile repeats. A group ranks by its best member.
        public static List<QualityRank> Rank(IReadOnlyList<JObject> profiles)
        {
            if (profiles.Count == 0)
            {
                return new List<QualityRank>();
            }

            var order = Qualities(profiles[0]["items"]).Select(q => q.Id).Distinct().ToList();

            return profiles.Select(p => new QualityRank(
                (int)p["id"],
                (string)p["name"],
                CutoffRank(p, order),
                Qualities(p["items"]).Where(q => q.Allowed).Select(q => order.IndexOf(q.Id)).DefaultIfEmpty(-1).Max())).ToList();
        }

        private static int CutoffRank(JObject profile, List<int> order)
        {
            var cutoff = (int?)profile["cutoff"];
            var item = (profile["items"] as JArray ?? new JArray()).OfType<JObject>().FirstOrDefault(i => ItemId(i) == cutoff);
            var members = item == null ? new List<int> { cutoff ?? -1 } : Qualities(new JArray(item)).Select(q => q.Id).ToList();

            return members.Select(m => order.IndexOf(m)).DefaultIfEmpty(-1).Max();
        }

        // A profile's item is a quality, or a group of them with an ID of its own.
        private static int? ItemId(JObject item) => (int?)item["quality"]?["id"] ?? (int?)item["id"];

        private static IEnumerable<(int Id, bool Allowed)> Qualities(JToken items)
        {
            foreach (var item in (items as JArray ?? new JArray()).OfType<JObject>())
            {
                var allowed = (bool?)item["allowed"] ?? false;

                if (item["quality"] is JObject quality)
                {
                    yield return ((int)quality["id"], allowed);
                }

                foreach (var member in (item["items"] as JArray ?? new JArray()).OfType<JObject>())
                {
                    yield return ((int)member["quality"]["id"], allowed);
                }
            }
        }
    }
}
