using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Requestarr.Core.Upgrades
{
    // A quality as a member reads it: its technical name, then what that means ("WEB-DL (streaming copy)").
    public record QualityName(string Name, string Meaning)
    {
        public string Text => string.IsNullOrEmpty(Meaning) ? Name : $"{Name} ({Meaning})";
    }

    // Every quality Sonarr, Radarr and Lidarr cut a profile off at, by the name the app gives it. Sonarr and Radarr name
    // a quality by its source and resolution (WEBDL-1080p, Bluray-1080p Remux, Remux-2160p): the resolution is shown on
    // its own, so only the source is named here. Lidarr names a format and a bitrate (MP3-320, FLAC 24bit).
    public static class QualityNames
    {
        private const int BetterKbps = 256;
        private const int GoodKbps = 160;

        // First match wins: a remux's name also says Bluray, DVDSCR and DVD-R start like DVD.
        private static readonly (string Part, QualityName Name)[] Video =
        {
            ("Remux", new("Remux", "untouched disc copy, best")),
            ("BR-DISK", new("BR-DISK", "full disc image")),
            ("Raw-HD", new("Raw-HD", "uncompressed TV recording")),
            ("DVDSCR", new("DVDSCR", "early review copy")),
            ("DVD-R", new("DVD-R", "full DVD image")),
            ("Bluray", new("Blu-ray", "disc copy, compressed")),
            ("WEBDL", new("WEB-DL", "streaming copy")),
            ("WEBRip", new("WEBRip", "streaming copy, re-encoded")),
            ("HDTV", new("HDTV", "recorded from TV")),
            ("SDTV", new("SDTV", "recorded from TV, low quality")),
            ("DVD", new("DVD", "DVD copy")),
            ("TELESYNC", new("TELESYNC", "filmed in a cinema, better sound")),
            ("TELECINE", new("TELECINE", "copied from the film reel")),
            ("WORKPRINT", new("WORKPRINT", "unfinished cut")),
            ("REGIONAL", new("REGIONAL", "early release from another region")),
            ("CAM", new("CAM", "filmed in a cinema"))
        };

        // Lidarr's own quality groups, which a profile can cut off at, then its lossless formats.
        private static readonly (string Name, QualityName Quality)[] Exact =
        {
            ("Lossless", new("Lossless", "CD quality or better")),
            ("High Quality Lossy", new("High-quality lossy", "compressed, better")),
            ("Mid Quality Lossy", new("Mid-quality lossy", "compressed")),
            ("Low Quality Lossy", new("Low-quality lossy", "compressed, smaller")),
            ("Poor Quality Lossy", new("Poor-quality lossy", "compressed, smaller")),
            ("Trash Quality Lossy", new("Trash-quality lossy", "compressed, poor")),
            ("FLAC 24bit", new("FLAC 24-bit", "better than CD, lossless")),
            ("ALAC 24bit", new("ALAC 24-bit", "better than CD, lossless")),
            ("FLAC", new("FLAC", "CD quality, lossless")),
            ("ALAC", new("ALAC", "CD quality, lossless")),
            ("APE", new("APE", "CD quality, lossless")),
            ("WavPack", new("WavPack", "CD quality, lossless")),
            ("WAV", new("WAV", "CD quality, uncompressed"))
        };

        // Lidarr's compressed formats with a bitrate: MP3-320, AAC-256, MP3-VBR-V0.
        private static readonly Regex Bitrate = new(@"^(MP3|AAC)-(?:VBR-)?(V\d|\d+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static QualityName Describe(string appName)
        {
            var name = appName?.Trim() ?? string.Empty;

            return Video.Where(v => name.Contains(v.Part, StringComparison.OrdinalIgnoreCase)).Select(v => v.Name).FirstOrDefault()
                ?? Exact.Where(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase)).Select(l => l.Quality).FirstOrDefault()
                ?? Compressed(name);
        }

        private static QualityName Compressed(string name)
        {
            var match = Bitrate.Match(name);

            if (!match.Success)
            {
                return new QualityName(name, name.Length == 0 || name.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ? "unknown quality" : "compressed");
            }

            var format = match.Groups[1].Value.ToUpperInvariant();
            var rate = match.Groups[2].Value.TrimStart('0').ToUpperInvariant();
            var kbps = int.TryParse(rate, out var parsed) ? parsed : 0;

            // V0 is the best variable bitrate, V2 a step below.
            var meaning = rate switch
            {
                "V0" => "compressed, better",
                "V2" or "V1" => "compressed",
                _ when kbps >= BetterKbps => "compressed, better",
                _ when kbps >= GoodKbps => "compressed",
                _ => "compressed, smaller"
            };

            return new QualityName($"{format} {rate}", meaning);
        }
    }
}
