using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Requestarr.Core.Upgrades
{
    // The quality profiles Requestarr makes in an app for /upgrade, told by their names. "Requestarr upgrade: 1080p Remux"
    // is temporary: a title is on it while its better copy is looked for. "Requestarr: 1080p Remux" stays: a title rests on
    // it when no other profile there includes its new quality. Both allow the quality and the ones below it in its tier
    // (UpgradeTiers) and nothing else; only the temporary one lets the app upgrade.
    public static class RequestarrProfiles
    {
        private const string TemporaryPrefix = "Requestarr upgrade: ";
        private const string PermanentPrefix = "Requestarr: ";

        // Copies nobody means by "a better one": they're allowed only when picked.
        private static readonly HashSet<string> OddCopies = new(StringComparer.OrdinalIgnoreCase) { "brdisk", "rawhd", "screener", "regional" };

        public static string TemporaryName(string label) => TemporaryPrefix + label;

        public static string PermanentName(string label) => PermanentPrefix + label;

        public static bool IsTemporary(string name) => name?.StartsWith(TemporaryPrefix, StringComparison.OrdinalIgnoreCase) == true;

        public static bool IsRequestarrs(string name) => IsTemporary(name) || name?.StartsWith(PermanentPrefix, StringComparison.OrdinalIgnoreCase) == true;

        // A profile up to a quality, from one of the app's own: its order of qualities, language and custom formats are kept.
        public static JObject UpTo(string implementation, JObject basis, string name, JObject quality, bool upgrades)
        {
            var tier = QualityTiers.TierOf(implementation, quality);
            var items = Items(basis).SelectMany(i => InTier(implementation, i, tier)).Select(i => (JObject)i.DeepClone()).ToList();
            var top = items.FindIndex(i => Holds(i, IdOf(quality)));

            for (var index = 0; index < items.Count; index++)
            {
                var below = index < top && Qualities(items[index]).All(q => QualityTiers.TierOf(implementation, q) == tier && !IsOdd(q));
                Allow(items[index], below || index == top);
            }

            var profile = (JObject)basis.DeepClone();
            profile.Remove("id");
            profile["name"] = name;
            profile["upgradeAllowed"] = upgrades;
            profile["cutoff"] = IdOfItem(items[top]);
            profile["items"] = new JArray(items);

            return profile;
        }

        public static bool Allows(JObject profile, JObject quality) => Items(profile).Any(i => (bool?)i["allowed"] == true && Holds(i, IdOf(quality)));

        // Where a quality sits in the profile's order, higher is better; the qualities of a group share a place. -1: it isn't there.
        public static int Place(JObject profile, int qualityId) => Items(profile).FindIndex(i => Holds(i, qualityId));

        // The qualities of each allowed item above the cutoff, lowest first.
        public static IEnumerable<IEnumerable<JObject>> AllowedAboveCutoff(JObject profile) =>
            Items(profile).Skip(CutoffPlace(profile) + 1).Where(i => (bool?)i["allowed"] == true).Select(Qualities);

        public static int CutoffPlace(JObject profile) => Items(profile).FindIndex(i => IdOfItem(i) == (int?)profile["cutoff"]);

        public static int IdOf(JObject quality) => (int)quality["id"];

        // A profile's item is a quality, or a group of them with an ID of its own.
        private static int? IdOfItem(JObject item) => (int?)(item["quality"] is JObject quality ? quality["id"] : item["id"]);

        // A group with qualities of another tier in it can't be allowed whole: its qualities go in one by one.
        private static IEnumerable<JObject> InTier(string implementation, JObject item, int? tier)
        {
            var mixed = item["quality"] is not JObject && Qualities(item).Any(q => QualityTiers.TierOf(implementation, q) != tier);

            return mixed ? Members(item) : new[] { item };
        }

        private static void Allow(JObject item, bool allowed)
        {
            item["allowed"] = allowed;

            foreach (var member in Members(item))
            {
                member["allowed"] = allowed;
            }
        }

        // Radarr marks a raw TV recording by its modifier, Sonarr by its source.
        public static bool IsOdd(JObject quality) =>
            OddCopies.Contains((string)quality["modifier"] ?? string.Empty) ||
            string.Equals((string)quality["source"], "televisionRaw", StringComparison.OrdinalIgnoreCase);

        private static bool Holds(JObject item, int qualityId) => Qualities(item).Any(q => IdOf(q) == qualityId);

        private static List<JObject> Items(JObject profile) => Members(profile).ToList();

        private static IEnumerable<JObject> Qualities(JObject item) =>
            item["quality"] is JObject quality ? new[] { quality } : Members(item).Select(m => m["quality"]).OfType<JObject>();

        // The entries of a profile, or of a group in it.
        private static IEnumerable<JObject> Members(JObject holder) => (holder["items"] as JArray ?? new JArray()).OfType<JObject>();
    }
}
