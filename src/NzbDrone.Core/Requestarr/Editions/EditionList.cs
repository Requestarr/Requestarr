using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Requestarr.Core.Backends;
using Requestarr.Core.Users;

namespace Requestarr.Core.Editions
{
    // One cut of a movie or show. Key: what settings, requests and Discord's buttons keep. Name: what people read, and
    // what Plex shows. Pattern: how release names say it, as a regular expression that ignores case; null for the
    // standard cut, which most releases don't name.
    public record Edition(string Key, string Name, string Pattern)
    {
        public bool IsStandard => Key == EditionList.StandardKey;

        // As a movie's or show's card lists it: a movie's standard cut is the theatrical one.
        public string NameOn(ContentType type) => IsStandard && type == ContentType.Movie ? $"{Name} (theatrical)" : Name;

        public bool IsIn(string release) => Pattern != null && Regex.IsMatch(release, Pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    // The cuts Requestarr knows, for every card and setting: the edition names Radarr itself recognizes in a release's name
    // (Radarr's Parser, EditionRegex), named plainly.
    public static class EditionList
    {
        public const string StandardKey = "standard";
        public const string ExtendedKey = "extended";

        private const string Cut = ".(cut|edition|version)";

        public static readonly Edition Standard = new(StandardKey, "Standard", null);
        public static readonly Edition Extended = new(ExtendedKey, "Extended", @"\bextended\b");

        // In the order lists show them, the ones people look for first. A Discord menu holds 25 choices, the server
        // default among them.
        public static readonly IReadOnlyList<Edition> All = new[]
        {
            Standard,
            Extended,
            new Edition("directors", "Director's Cut", @"\bdirector.?s\b"),
            new Edition("final", "Final Cut", $@"\bfinal{Cut}\b"),
            new Edition("unrated", "Unrated", @"\bunrated\b"),
            new Edition("uncut", "Uncut", @"\buncut\b"),
            new Edition("uncensored", "Uncensored", @"\buncensored\b"),
            new Edition("ultimate", "Ultimate", @"\bultimate\b"),
            new Edition("imax", "IMAX", @"\bimax\b"),
            new Edition("openmatte", "Open Matte", @"\bopen.?matte\b"),
            new Edition("remastered", "Remastered", @"\bremastered\b"),
            new Edition("restored", "Restored", @"\brestored\b"),
            new Edition("special", "Special Edition", $@"\bspecial{Cut}\b"),
            new Edition("collectors", "Collector's Edition", @"\bcollector.?s\b"),
            new Edition("anniversary", "Anniversary Edition", @"\b\d{2,3}(th)?.anniversary\b"),
            new Edition("assembly", "Assembly Cut", $@"\bassembly{Cut}\b"),
            new Edition("rogue", "Rogue Cut", $@"\bro(gue|uge){Cut}\b"),
            new Edition("imperial", "Imperial Edition", $@"\bimperial{Cut}\b"),
            new Edition("diamond", "Diamond Edition", $@"\bdiamond{Cut}\b"),
            new Edition("signature", "Signature Edition", $@"\bsignature{Cut}\b"),
            new Edition("redux", "Redux", @"\bredux\b"),
            new Edition("encore", "Encore Edition", @"\bencore\b"),
            new Edition("despecialized", "Despecialized", @"\bdespecialized\b"),
            new Edition("fanedit", "Fan Edit", @"\bfan.?edit\b")
        };

        // A show's cuts: its episodes are the standard ones or extended ones.
        public static readonly IReadOnlyList<Edition> ForShows = new[] { Standard, Extended };

        // The cuts a connection can have as its default; none for one that has no cuts.
        public static IReadOnlyList<Edition> For(string implementation) => implementation switch
        {
            BackendImplementations.Radarr => All,
            BackendImplementations.Sonarr => ForShows,
            _ => Array.Empty<Edition>()
        };

        public static Edition Find(string key) => All.FirstOrDefault(e => string.Equals(e.Key, key?.Trim(), StringComparison.OrdinalIgnoreCase));

        // A connection's default as it's kept; anything it can't have reads as standard.
        public static Edition DefaultFor(string implementation, string key) =>
            Find(key) is { } edition && For(implementation).Contains(edition) ? edition : Standard;

        // The cuts among these that a release's name says it is, standard when it says none. The title comes first in a
        // release's name and may hold such a word itself, so it isn't read.
        public static IReadOnlyList<Edition> In(string release, string title, IReadOnlyList<Edition> cuts)
        {
            var afterTitle = AfterTitle(release, title);
            var named = cuts.Where(e => e.IsIn(afterTitle)).ToList();

            return named.Any() ? named : new List<Edition> { Standard };
        }

        private static string AfterTitle(string release, string title)
        {
            var words = Regex.Matches(title ?? string.Empty, @"\w+").Select(w => Regex.Escape(w.Value));
            var start = Regex.Match(release, $@"^\W*{string.Join(@"\W+", words)}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            return release[start.Length..];
        }
    }

    // A Sonarr's Extended episodes: they take the standard ones' place in the show, or go in a show of their own on the
    // Special editions connection.
    public static class ExtendedEpisodes
    {
        public const string Replace = "replace";
        public const string Separate = "separate";

        public static string Key(string setting) => IsSeparate(setting) ? Separate : Replace;

        public static bool IsSeparate(string setting) => string.Equals(setting?.Trim(), Separate, StringComparison.OrdinalIgnoreCase);

        // As the form and the change record word it.
        public static string Words(string setting) => IsSeparate(setting) ? "Separate show" : "Replace standard";
    }
}
