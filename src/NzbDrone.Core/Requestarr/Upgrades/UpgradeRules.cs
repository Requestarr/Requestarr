using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Annotations;
using Requestarr.Core.Backends;

namespace Requestarr.Core.Upgrades
{
    // How a member's /upgrade goes on a connection, per tier: moving a title up into the tier, and better copies of a
    // title already in it. The stored numbers stay as they are.
    public enum UpgradeMode
    {
        [FieldOption("Disabled", Hint = "")]
        Disabled = 0,

        [FieldOption("Needs approval", Hint = "")]
        NeedsApproval = 1,

        [FieldOption("Automatic", Hint = "")]
        Automatic = 2
    }

    // One tier's row of a connection's Upgrades setting. Within: better copies inside the tier go ahead automatically
    // when on, and need an admin's approval when off.
    public class UpgradeRule
    {
        public string Tier { get; set; }
        public UpgradeMode MoveUp { get; set; }
        public bool Within { get; set; }
    }

    // The tiers a connection's titles are sorted into (QualityTiers), lowest first: by resolution for Sonarr and Radarr,
    // lossy or lossless for Lidarr.
    public static class UpgradeTiers
    {
        public const string Sd = "480p";
        public const string Hd720 = "720p";
        public const string Hd1080 = "1080p";
        public const string Uhd = "2160p";
        public const string Lossy = "Lossy";
        public const string Lossless = "Lossless";

        public const int DefaultGiveUpDays = 7;
        public const int MaxGiveUpDays = 365;

        public static readonly IReadOnlyList<string> Video = new[] { Sd, Hd720, Hd1080, Uhd };
        public static readonly IReadOnlyList<string> Music = new[] { Lossy, Lossless };

        public static IReadOnlyList<string> For(string implementation) => implementation == BackendImplementations.Lidarr ? Music : Video;

        // A tier as members say it: 2160p is 4K.
        public static string Display(string tier) => tier == Uhd ? "4K" : tier;

        // What a connection gets for a tier until an admin changes it (the owner's defaults, 2026-12-20): moving up is
        // automatic except into 2160p, which needs approval; better copies are automatic everywhere.
        public static UpgradeRule Default(string tier) => new()
        {
            Tier = tier,
            MoveUp = tier == Uhd ? UpgradeMode.NeedsApproval : UpgradeMode.Automatic,
            Within = true
        };

        // The tier's rule as saved, else its default: a connection saved before the setting existed gets the defaults.
        public static UpgradeRule Rule(IEnumerable<UpgradeRule> rules, string tier) =>
            rules?.FirstOrDefault(r => r.Tier == tier) ?? Default(tier);

        // One rule for each of the app's tiers, in order, and nothing else.
        public static List<UpgradeRule> Normalize(IEnumerable<UpgradeRule> rules, string implementation) =>
            For(implementation).Select(tier => Rule(rules, tier)).Select(r => new UpgradeRule { Tier = r.Tier, MoveUp = r.MoveUp, Within = r.Within }).ToList();

        // The setting in the change record's words: "480p up automatic, better automatic; ...".
        public static string Words(IEnumerable<UpgradeRule> rules, string implementation) =>
            string.Join("; ", Normalize(rules, implementation).Select(r => $"{r.Tier} up {ModeWords(r.MoveUp)}, better {(r.Within ? "automatic" : "needs approval")}"));

        private static string ModeWords(UpgradeMode mode) => mode switch
        {
            UpgradeMode.Automatic => "automatic",
            UpgradeMode.NeedsApproval => "needs approval",
            _ => "disabled"
        };
    }
}
