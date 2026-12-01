using System;
using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Requests;

namespace Requestarr.Core.Anime
{
    // What Requestarr creates in Sonarr for anime, and the release terms it starts from. Every name
    // starts with "requestarr" so it is clearly Requestarr's and never mistaken for the owner's.
    public static class AnimeDefaults
    {
        public const string DubTag = "requestarr-dub";
        public const string SubTag = "requestarr-sub";
        public const string DubProfile = "Requestarr: anime dub";
        public const string SubProfile = "Requestarr: anime sub";

        // The default language as an instance's settings and the provisioning file write it.
        public const string DubKey = "dub";
        public const string SubKey = "sub";

        // Dub releases say so in the name: English-dubbed ("Dubbed", "English Dub", "[Dub]") or carrying
        // both tracks ("Dual Audio" / "Dual-Audio", "Multi-Audio", which include English). A dub series
        // must match one of these, so a Japanese-only release is never picked for it.
        public static readonly IReadOnlyList<string> DubRequired = new[]
        {
            "Dual Audio", "Dual-Audio", "DualAudio", "Multi-Audio", "Multi Audio", "Dubbed", "English Dub", "Eng Dub", "Eng-Dub", "EN Dub", "[Dub]", "(Dub)"
        };

        public static readonly IReadOnlyList<string> DubIgnored = Array.Empty<string>();

        public static readonly IReadOnlyList<string> SubRequired = Array.Empty<string>();

        // Sub releases rarely label themselves (most fansub and simulcast groups never write "sub"), so
        // the sub profile works the other way round: it refuses English-dub-only releases and accepts
        // everything else, including dual-audio, which still has the original audio and subtitles.
        public static readonly IReadOnlyList<string> SubIgnored = new[]
        {
            "Dubbed", "English Dub", "Eng Dub", "Eng-Dub", "EN Dub", "[Dub]", "(Dub)"
        };

        // An instance's default language as its settings store it. Settings saved before the default existed hold the
        // old rule for two people wanting different versions: "sub" (sub won) reads as Sub, and "dub" and "first" (whoever
        // asked first) read as Dub, the list's first choice.
        public static AnimeLanguage ParseLanguage(string value) =>
            string.Equals(value?.Trim(), SubKey, StringComparison.OrdinalIgnoreCase) ? AnimeLanguage.Sub : AnimeLanguage.Dub;

        public static string LanguageKey(AnimeLanguage language) => language == AnimeLanguage.Sub ? SubKey : DubKey;

        public static AnimeLanguage Other(AnimeLanguage language) => language == AnimeLanguage.Dub ? AnimeLanguage.Sub : AnimeLanguage.Dub;

        public static string Key(AnimeLanguage language) => language == AnimeLanguage.Dub ? "d" : "s";

        public static AnimeLanguage? ParseKey(string key) => key switch
        {
            "d" => AnimeLanguage.Dub,
            "s" => AnimeLanguage.Sub,
            _ => null
        };

        public static List<string> Clean(IEnumerable<string> terms, IReadOnlyList<string> fallback) =>
            (terms ?? fallback).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
