using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Requestarr.Core.Upgrades;

namespace Requestarr.Core.Editions
{
    // The quality profile that prefers a version: a copy of one of the app's own where the version decides between copies
    // of the same resolution. The app compares qualities before custom formats, so the qualities of a tier (UpgradeTiers)
    // are made one group: equal to each other, and the version's custom format breaks the tie. A title without that
    // version still arrives, and a standard copy is replaced once the version turns up.
    public static class EditionProfiles
    {
        // Above any score an admin gives a custom format of their own, so the version always wins the tie.
        public const int Score = 10000;

        // The apps number a profile's groups from 1000; these are far above the ones an app makes itself.
        private const int FirstGroupId = 5000;

        public static string NameFor(Edition edition, string basis) => $"{Prefix(edition)}{basis}";

        // Whether the profile already is one of these for the version.
        public static bool Prefers(string profile, Edition edition) => profile?.StartsWith(Prefix(edition), System.StringComparison.OrdinalIgnoreCase) == true;

        private static string Prefix(Edition edition) => RequestarrProfiles.PermanentName($"{edition.Name}, ");

        public static JObject Preferring(string implementation, JObject basis, Edition edition, int formatId)
        {
            var profile = (JObject)basis.DeepClone();
            var allowedUpgrades = (bool?)basis["upgradeAllowed"] == true;
            var items = Grouped(implementation, basis);
            var cutoff = allowedUpgrades ? CutoffIn(items, basis) : null;

            profile.Remove("id");
            profile["name"] = NameFor(edition, (string)basis["name"]);
            profile["items"] = new JArray(items);
            profile["upgradeAllowed"] = true;

            // Where the app's own profile never upgrades, only the version does: any quality is good enough.
            profile["cutoff"] = IdOf(cutoff ?? items.First(IsAllowed));
            profile["cutoffFormatScore"] = Score;

            foreach (var format in (profile["formatItems"] as JArray ?? new JArray()).Where(f => (int?)f["format"] == formatId))
            {
                format["score"] = Score;
            }

            return profile;
        }

        // The profile's order with each tier's allowed qualities as one group, in the place of the tier's highest one.
        private static List<JObject> Grouped(string implementation, JObject basis)
        {
            var items = Members(basis).Select(i => (JObject)i.DeepClone()).ToList();
            var tiers = items.Where(IsAllowed)
                .Select(i => (Item: i, Tier: TierOf(implementation, i)))
                .Where(i => i.Tier != null)
                .GroupBy(i => i.Tier.Value, i => i.Item)
                .Where(g => g.Count() > 1)
                .ToList();

            foreach (var tier in tiers)
            {
                var group = new JObject
                {
                    ["id"] = FirstGroupId + tier.Key,
                    ["name"] = UpgradeTiers.Display(UpgradeTiers.Video[tier.Key]),
                    ["items"] = new JArray(tier.SelectMany(Qualities)),
                    ["allowed"] = true
                };

                items[items.IndexOf(tier.Last())] = group;
                items.RemoveAll(tier.Contains);
            }

            return items;
        }

        // The tier an item's qualities share; null when they're of several, or of none.
        private static int? TierOf(string implementation, JObject item)
        {
            var tiers = Qualities(item).Select(q => QualityTiers.TierOf(implementation, (JObject)q["quality"])).Distinct().ToList();

            return tiers.Count == 1 ? tiers[0] : null;
        }

        private static bool IsAllowed(JObject item) => (bool?)item["allowed"] == true;

        // The item that now holds what the app's own profile upgrades to.
        private static JObject CutoffIn(List<JObject> items, JObject basis)
        {
            var before = Members(basis).FirstOrDefault(i => Holds(i, (int?)basis["cutoff"]));
            var quality = before == null ? null : IdOf(Qualities(before).First());

            return items.FirstOrDefault(i => Holds(i, quality));
        }

        private static bool Holds(JObject item, int? id) => IdOf(item) == id || Members(item).Any(m => IdOf(m) == id);

        private static int? IdOf(JObject item) => (int?)(item["quality"] is JObject quality ? quality["id"] : item["id"]);

        private static IEnumerable<JObject> Qualities(JObject item) => item["quality"] is JObject ? new[] { item } : Members(item);

        private static IEnumerable<JObject> Members(JObject holder) => (holder["items"] as JArray ?? new JArray()).OfType<JObject>();
    }
}
