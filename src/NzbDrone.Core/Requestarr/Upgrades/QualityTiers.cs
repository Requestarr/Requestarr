using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Requestarr.Core.Backends;
using Requestarr.Core.Music;

namespace Requestarr.Core.Upgrades
{
    // A connection's quality profile placed in a tier of UpgradeTiers. Grade ranks it within the tier, higher is better.
    // Quality is its cutoff in the member's words; Label adds the resolution for Sonarr and Radarr (1080p WEB-DL).
    public record TieredProfile(int Id, string Tier, int TierIndex, int Grade, string Label, QualityName Quality = null);

    // Which tier each quality profile of a connection is. A profile is what it upgrades to, its cutoff: for Sonarr and
    // Radarr the cutoff's resolution is its tier and its source its grade (Remux above Bluray above WEB above HDTV above
    // DVD); for Lidarr a lossless cutoff is Lossless, anything else Lossy, ranked by Lidarr's own order of qualities. A
    // cutoff that's a group goes by its best quality. Profiles whose cutoff has no resolution (Unknown) are left out.
    public static class QualityTiers
    {
        private const int Remux = 4;
        private const int Bluray = 3;
        private const int Web = 2;
        private const int Hdtv = 1;
        private const int Dvd = 0;
        private const int Other = -1;

        // Lidarr ranks a profile by its cutoff, then by the best quality it allows (MusicQuality): one grade for both.
        private const int CutoffWeight = 1000;

        private static readonly HashSet<string> LosslessQualities = new(StringComparer.OrdinalIgnoreCase)
        {
            "FLAC", "FLAC 24bit", "ALAC", "ALAC 24bit", "APE", "WavPack", "WAV"
        };

        public static List<TieredProfile> Sort(string implementation, IReadOnlyList<JObject> profiles) =>
            implementation == BackendImplementations.Lidarr ? Music(profiles) : Video(profiles);

        private static List<TieredProfile> Video(IReadOnlyList<JObject> profiles)
        {
            var tiered = new List<TieredProfile>();

            foreach (var profile in profiles)
            {
                var best = CutoffQualities(profile).OrderByDescending(Resolution).ThenByDescending(SourceGrade).FirstOrDefault();

                if (best == null || Resolution(best) <= 0)
                {
                    continue;
                }

                var index = TierIndex(Resolution(best));
                var tier = UpgradeTiers.Video[index];
                var quality = QualityNames.Describe((string)best["name"]);
                tiered.Add(new TieredProfile((int)profile["id"], tier, index, SourceGrade(best), $"{UpgradeTiers.Display(tier)} {quality.Name}", quality));
            }

            return tiered;
        }

        private static List<TieredProfile> Music(IReadOnlyList<JObject> profiles)
        {
            var ranks = MusicQuality.Rank(profiles);

            return profiles.Zip(ranks, (profile, rank) =>
            {
                var cutoff = CutoffQualities(profile).ToList();
                var lossless = cutoff.Any(q => LosslessQualities.Contains((string)q["name"] ?? string.Empty));
                var index = lossless ? 1 : 0;

                var quality = QualityNames.Describe(CutoffName(profile) ?? rank.Name);
                return new TieredProfile(rank.Id, UpgradeTiers.Music[index], index, (rank.Cutoff * CutoffWeight) + rank.Best, quality.Name, quality);
            }).ToList();
        }

        private static int TierIndex(int resolution) => resolution switch
        {
            <= 576 => 0,
            <= 720 => 1,
            <= 1080 => 2,
            _ => 3
        };

        private static int Resolution(JObject quality) => (int?)quality["resolution"] ?? 0;

        // Sonarr names a remux's source blurayRaw; Radarr calls its source bluray with a remux (or full disc) modifier.
        private static int SourceGrade(JObject quality)
        {
            var source = ((string)quality["source"] ?? string.Empty).ToLowerInvariant();
            var modifier = ((string)quality["modifier"] ?? string.Empty).ToLowerInvariant();

            if (source == "blurayraw" || modifier is "remux" or "brdisk")
            {
                return Remux;
            }

            return source switch
            {
                "bluray" => Bluray,
                "web" or "webdl" or "webrip" => Web,
                "television" or "televisionraw" or "tv" => Hdtv,
                "dvd" => Dvd,
                _ => Other
            };
        }

        // What the cutoff is called: a group's own name (Lidarr's Lossless), or its one quality's.
        private static string CutoffName(JObject profile)
        {
            var cutoff = (int?)profile["cutoff"];
            var items = (profile["items"] as JArray ?? new JArray()).OfType<JObject>().ToList();
            var group = items.FirstOrDefault(i => i["quality"] is not JObject && (int?)i["id"] == cutoff);

            return group != null ? (string)group["name"] : (string)items.Select(i => i["quality"]).OfType<JObject>().FirstOrDefault(q => (int?)q["id"] == cutoff)?["name"];
        }

        // The qualities the cutoff stands for: one quality, or every member of the cutoff's group.
        private static IEnumerable<JObject> CutoffQualities(JObject profile)
        {
            var cutoff = (int?)profile["cutoff"];

            foreach (var item in (profile["items"] as JArray ?? new JArray()).OfType<JObject>())
            {
                if (item["quality"] is JObject quality && (int?)quality["id"] == cutoff)
                {
                    yield return quality;
                }
                else if ((int?)item["id"] == cutoff)
                {
                    foreach (var member in (item["items"] as JArray ?? new JArray()).OfType<JObject>().Select(m => m["quality"]).OfType<JObject>())
                    {
                        yield return member;
                    }
                }
            }
        }
    }

    // One step up a member can pick: the profile it goes to, whether an admin must OK it, and whether it stays in the
    // title's tier (a better copy) rather than moving up.
    public record UpgradeOption(TieredProfile To, bool NeedsApproval, bool Within);

    // Every step up the connection's Upgrades setting allows from the profile a title is on (From), best first. Null
    // From: the title's profile can't be placed in a tier.
    public record UpgradeMenu(TieredProfile From, IReadOnlyList<UpgradeOption> Options)
    {
        public IReadOnlyList<UpgradeOption> In(int tierIndex) => Options.Where(o => o.To.TierIndex == tierIndex).ToList();

        // The higher tiers it can move up to, lowest first.
        public IReadOnlyList<int> HigherTiers => Options.Where(o => !o.Within).Select(o => o.To.TierIndex).Distinct().OrderBy(i => i).ToList();

        public UpgradeOption Find(int profileId) => Options.FirstOrDefault(o => o.To.Id == profileId);
    }

    public static class UpgradeMenus
    {
        // Better copies within the title's tier follow that tier's Better copies rule; each higher tier its Moving up
        // rule, skipped when turned off. Two profiles a member would read the same way (both 4K Remux) show as one, and
        // one that reads the same as the title's own isn't offered: it would change nothing they can see.
        public static UpgradeMenu Menu(IReadOnlyList<TieredProfile> profiles, int? currentId, IReadOnlyList<UpgradeRule> rules)
        {
            var from = profiles.FirstOrDefault(p => p.Id == currentId);

            if (from == null)
            {
                return new UpgradeMenu(null, Array.Empty<UpgradeOption>());
            }

            var withinApproval = !UpgradeTiers.Rule(rules, from.Tier).Within;
            var options = profiles.Where(p => p.TierIndex == from.TierIndex && p.Grade > from.Grade)
                .Select(p => new UpgradeOption(p, withinApproval, true))
                .Concat(profiles.Where(p => p.TierIndex > from.TierIndex)
                    .Select(p => (Profile: p, Mode: UpgradeTiers.Rule(rules, p.Tier).MoveUp))
                    .Where(p => p.Mode != UpgradeMode.Disabled)
                    .Select(p => new UpgradeOption(p.Profile, p.Mode == UpgradeMode.NeedsApproval, false)))
                .OrderByDescending(o => o.To.TierIndex).ThenByDescending(o => o.To.Grade).ThenBy(o => o.To.Id)
                .Where(o => o.To.Label != from.Label)
                .GroupBy(o => o.To.Label).Select(g => g.First())
                .ToList();

            return new UpgradeMenu(from, options);
        }
    }
}
