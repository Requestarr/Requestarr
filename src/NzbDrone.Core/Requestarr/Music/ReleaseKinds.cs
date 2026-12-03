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
