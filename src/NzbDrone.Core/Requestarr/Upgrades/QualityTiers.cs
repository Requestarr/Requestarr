using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Requestarr.Core.Backends;
using Requestarr.Core.Music;

namespace Requestarr.Core.Upgrades
{
    // A connection's quality profile placed in a tier of UpgradeTiers. Grade ranks it within the tier, higher is better.
    // Label says what it is in the member's words: a resolution and source such as 1080p WEB, or a Lidarr profile's name.
    public record TieredProfile(int Id, string Tier, int TierIndex, int Grade, string Label);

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
                tiered.Add(new TieredProfile((int)profile["id"], tier, index, SourceGrade(best), $"{tier} {SourceName(SourceGrade(best))}"));
            }

            return tiered;
        }

        private static List<TieredProfile> Music(IReadOnlyList<JObject> profiles)
        {
            var ranks = MusicQuality.Rank(profiles);

            return profiles.Zip(ranks, (profile, rank) =>
            {
                var lossless = CutoffQualities(profile).Any(q => LosslessQualities.Contains((string)q["name"] ?? string.Empty));
                var index = lossless ? 1 : 0;
                return new TieredProfile(rank.Id, UpgradeTiers.Music[index], index, (rank.Cutoff * CutoffWeight) + rank.Best, rank.Name);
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

        private static string SourceName(int grade) => grade switch
        {
            Remux => "Remux",
            Bluray => "Bluray",
            Web => "WEB",
            Hdtv => "HDTV",
            Dvd => "DVD",
            _ => "other"
        };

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

    public enum UpgradeOutcome
    {
        Automatic,
        NeedsApproval,

        // A better profile exists, but every tier with one is turned off.
        Disabled,

        // No better profile on the connection.
        Best,

        // The title's profile isn't one that can be placed in a tier.
        Unknown
    }

    // What /upgrade does for a title on its profile From: To is the profile it goes to; Within: a better copy in the
    // same tier rather than a move up.
    public record UpgradePlan(UpgradeOutcome Outcome, TieredProfile From, TieredProfile To, bool Within);

    public static class UpgradePlans
    {
        // A better copy within the title's tier comes first, the best one there, as that tier's Better copies rule
        // says. Otherwise the lowest higher tier the connection has a profile for and doesn't turn off, its best profile,
        // as that tier's Moving up rule says.
        public static UpgradePlan Plan(IReadOnlyList<TieredProfile> profiles, int? currentId, IReadOnlyList<UpgradeRule> rules)
        {
            var from = profiles.FirstOrDefault(p => p.Id == currentId);

            if (from == null)
            {
                return new UpgradePlan(UpgradeOutcome.Unknown, null, null, false);
            }

            var better = profiles.Where(p => p.TierIndex == from.TierIndex && p.Grade > from.Grade).OrderByDescending(p => p.Grade).FirstOrDefault();

            if (better != null)
            {
                var within = UpgradeTiers.Rule(rules, from.Tier).Within;
                return new UpgradePlan(within ? UpgradeOutcome.Automatic : UpgradeOutcome.NeedsApproval, from, better, true);
            }

            var higher = profiles.Where(p => p.TierIndex > from.TierIndex).GroupBy(p => p.TierIndex).OrderBy(g => g.Key).ToList();

            foreach (var tier in higher)
            {
                var mode = UpgradeTiers.Rule(rules, tier.First().Tier).MoveUp;

                if (mode != UpgradeMode.Disabled)
                {
                    var to = tier.OrderByDescending(p => p.Grade).First();
                    return new UpgradePlan(mode == UpgradeMode.Automatic ? UpgradeOutcome.Automatic : UpgradeOutcome.NeedsApproval, from, to, false);
                }
            }

            return new UpgradePlan(higher.Any() ? UpgradeOutcome.Disabled : UpgradeOutcome.Best, from, null, false);
        }
    }
}
