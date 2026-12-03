using System;
using System.Collections.Generic;
using System.Linq;

namespace Requestarr.Core.Music
{
    // A Lidarr metadata profile: the release kinds it lets into an artist's album list. Lidarr's primary types (Album, EP,
    // Single...), secondary types (Studio, Live, Compilation...) and release statuses (Official, Bootleg...), the allowed
    // ones only. The profile chosen on a Lidarr's connection is the server's default: members get those kinds without
    // approval, and anything else waits for an admin.
    public record MetadataProfileInfo(int Id, string Name, IReadOnlyList<string> PrimaryTypes, IReadOnlyList<string> SecondaryTypes, IReadOnlyList<string> Statuses);

    // Release kinds in the words members and admins read.
    public static class ReleaseKinds
    {
        // Lidarr's names for the kinds a release has when nothing else is said about it.
        public const string Studio = "Studio";
        public const string Official = "Official";

        // The profile a new Lidarr connection starts on, when Lidarr has one by that name: studio albums only.
        public const string StandardProfile = "Standard";

        private static readonly Dictionary<string, string> PrimaryWords = new(StringComparer.OrdinalIgnoreCase)
        {
            { "Album", "albums" },
            { "EP", "EPs" },
            { "Single", "singles" },
            { "Broadcast", "broadcasts" },
            { "Other", "other releases" }
        };

        private static readonly Dictionary<string, string> SecondaryWords = new(StringComparer.OrdinalIgnoreCase)
        {
            { Studio, "studio" },
            { "Compilation", "compilation" },
            { "Soundtrack", "soundtrack" },
            { "Spokenword", "spoken word" },
            { "Interview", "interview" },
            { "Audiobook", "audiobook" },
            { "Audio drama", "audio drama" },
            { "Live", "live" },
            { "Remix", "remix" },
            { "DJ-mix", "DJ mix" },
            { "Mixtape/Street", "mixtape" },
            { "Demo", "demo" }
        };

        private static readonly Dictionary<string, string> StatusWords = new(StringComparer.OrdinalIgnoreCase)
        {
            { "Promotion", "promotional releases" },
            { "Bootleg", "bootlegs" },
            { "Pseudo-Release", "pseudo-releases" }
        };

        // One release of a kind: "album", "EP"; and a status that isn't official, before it: "bootleg live album".
        private static readonly Dictionary<string, string> PrimaryWord = new(StringComparer.OrdinalIgnoreCase)
        {
            { "Album", "album" },
            { "EP", "EP" },
            { "Single", "single" },
            { "Broadcast", "broadcast" },
            { "Other", "other release" }
        };

        private static readonly Dictionary<string, string> StatusWord = new(StringComparer.OrdinalIgnoreCase)
        {
            { "Promotion", "promotional" },
            { "Bootleg", "bootleg" },
            { "Pseudo-Release", "pseudo-release" }
        };

        // Whether the profile lets the album in, as Lidarr decides it: its primary type allowed, each of its secondary types
        // allowed (none means a studio release), and one of its release statuses allowed.
        public static bool Allows(MetadataProfileInfo profile, MusicAlbum album) =>
            Has(profile.PrimaryTypes, album.PrimaryType) &&
            SecondaryOf(album).All(t => Has(profile.SecondaryTypes, t)) &&
            (!album.Statuses.Any() || album.Statuses.Any(s => Has(profile.Statuses, s)));

        // The album's kind as one release, in words: "studio album", "live album", "EP", "remix single", "bootleg live
        // album". Its plural ("live albums") is the kind's name in the album picker.
        public static string KindOf(MusicAlbum album)
        {
            var secondary = SecondaryOf(album).Where(t => !string.Equals(t, Studio, StringComparison.OrdinalIgnoreCase)).Select(t => Word(SecondaryWords, t)).ToList();
            var primary = Word(PrimaryWord, album.PrimaryType ?? "Other");

            // An album with nothing else said about it is a studio album; an EP or a single is just that.
            if (!secondary.Any() && string.Equals(album.PrimaryType, "Album", StringComparison.OrdinalIgnoreCase))
            {
                secondary.Add(SecondaryWords[Studio]);
            }

            var kind = secondary.Any() ? $"{string.Join(" ", secondary)} {primary}" : primary;
            var status = album.Statuses.Any(s => string.Equals(s, Official, StringComparison.OrdinalIgnoreCase)) ? null : album.Statuses.Select(s => Word(StatusWord, s)).FirstOrDefault();

            return status == null ? kind : $"{status} {kind}";
        }

        // The secondary types an album has, a release with none being a studio one.
        private static IReadOnlyList<string> SecondaryOf(MusicAlbum album) => album.SecondaryTypes.Any() ? album.SecondaryTypes : new[] { Studio };

        private static bool Has(IEnumerable<string> allowed, string kind) => allowed.Any(a => string.Equals(a, kind, StringComparison.OrdinalIgnoreCase));

        // What a profile lets in, as one phrase: "studio albums", "studio and live albums and EPs, bootlegs included".
        public static string Describe(MetadataProfileInfo profile)
        {
            if (!profile.PrimaryTypes.Any() || !profile.SecondaryTypes.Any() || !profile.Statuses.Any())
            {
                return "nothing";
            }

            var phrase = $"{List(profile.SecondaryTypes.Select(t => Word(SecondaryWords, t)))} {List(profile.PrimaryTypes.Select(t => Word(PrimaryWords, t)))}";
            var extra = profile.Statuses.Where(s => !string.Equals(s, Official, StringComparison.OrdinalIgnoreCase)).Select(s => Word(StatusWords, s)).ToList();

            return extra.Any() ? $"{phrase}, {List(extra)} included" : phrase;
        }

        // A name Requestarr has no words for is shown as Lidarr names it.
        private static string Word(IReadOnlyDictionary<string, string> words, string name) => words.TryGetValue(name, out var word) ? word : name.ToLowerInvariant();

        // "a", "a and b", "a, b and c".
        private static string List(IEnumerable<string> words)
        {
            var all = words.ToList();

            return all.Count <= 1 ? all.FirstOrDefault() ?? string.Empty : $"{string.Join(", ", all.Take(all.Count - 1))} and {all[^1]}";
        }
    }
}
