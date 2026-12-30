using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Users;

namespace Requestarr.Core.Remakes
{
    // What a title's files say about which of two titles they are, in plain words.
    public static class RemakeText
    {
        // As many reasons as fit on a line.
        private const int Reasons = 2;
        private const int NamedUpTo = 3;

        // Two by the very same name are told apart by what's said of them: "Beverly (Brooklyn-based indie pop duo)".
        public static string Called(RemakeAnswer found, bool isApps)
        {
            var title = isApps ? found.App : found.Server;

            return found.App.Name == found.Server.Name && title.About != null ? $"{title.Name} ({title.About})" : title.Name;
        }

        public static string NotSure(int files) => files == 1 ? "Not sure which one the file is." : "Not sure which one the files are.";

        // "The files are MacGyver (1985): season 1 has 22 episodes, and 12 release names say 1985."
        public static string TheyAre(RemakeAnswer found, bool isApps)
        {
            var subject = found.FileCount == 1 ? "The file is" : "The files are";
            var reasons = Signs(found, isApps).Take(Reasons).ToList();

            return $"{subject} {Called(found, isApps)}{(reasons.Count == 0 ? null : $": {string.Join(", and ", reasons)}")}.";
        }

        // "S1E1 and S1E2 are from MacGyver (2016).", "9 episodes are from MacGyver (2016).", "2 albums are by Beverly
        // (Brooklyn-based indie pop duo)."
        public static string FromAnother(ContentType type, IReadOnlyList<SeenFile> files, string other)
        {
            var count = files.Count;

            if (type == ContentType.Movie)
            {
                return $"The file is {other}.";
            }

            var (piece, whose) = type == ContentType.Music ? ("album", "by") : ("episode", "from");

            return $"{Named(files) ?? $"{count} {piece}{(count == 1 ? null : "s")}"} {(count == 1 ? "is" : "are")} {whose} {other}.";
        }

        // A few episodes by their numbers; null when there are more, or it isn't known which they are.
        private static string Named(IReadOnlyList<SeenFile> files)
        {
            if (files.Count > NamedUpTo || files.Any(f => f.Season == null || f.Numbers.Count == 0))
            {
                return null;
            }

            var names = files.OrderBy(f => f.Season).ThenBy(f => f.Numbers[0]).Select(f => $"S{f.Season}E{f.Numbers[0]}").ToList();

            return names.Count == 1 ? names[0] : $"{string.Join(", ", names.SkipLast(1))} and {names[^1]}";
        }

        // What was found for each side: "MacGyver (1985): 12 release names say 1985." and "MacGyver (2016): nothing."
        public static IReadOnlyList<string> Sides(RemakeAnswer found) => new[] { Side(found, true), Side(found, false) };

        private static string Side(RemakeAnswer found, bool isApps)
        {
            var reasons = Signs(found, isApps).ToList();

            return $"{Called(found, isApps)}: {(reasons.Count == 0 ? "nothing" : string.Join(", ", reasons))}.";
        }

        private static IEnumerable<string> Signs(RemakeAnswer found, bool isApps)
        {
            var title = isApps ? found.App : found.Server;

            return found.Files.Evidence.Where(e => e.IsApps == isApps).GroupBy(e => e.Sign).OrderBy(g => Rank(g.Key))
                .Select(g => Sign(g.Key, title, g.Select(e => e.File).Distinct().ToList()));
        }

        // What convinces a person first.
        private static int Rank(FileSign sign) => sign == FileSign.Number ? -1 : (int)sign;

        private static string Sign(FileSign sign, TitleFacts title, IReadOnlyList<SeenFile> files)
        {
            var isOne = files.Count == 1;

            return sign switch
            {
                FileSign.Number => LongestSeason(title, files),
                FileSign.Year => $"{Many(files, "release name")} {(isOne ? "says" : "say")} {title.GoesByYear}",
                FileSign.Name => $"{Many(files, "release name")} {(isOne ? "says" : "say")} {title.Title}",
                FileSign.EpisodeTitle => $"{Many(files, "name")} {(isOne ? "has" : "have")} its episode {(isOne ? "title" : "titles")}",
                FileSign.Album => $"{Many(files, "album")} {(isOne ? "is" : "are")} only by this artist",
                FileSign.Runtime => $"{Many(files, "file")} {(isOne ? "plays" : "play")} as long as it does",
                _ => $"{Many(files, "picture")} {(isOne ? "has" : "have")} the old, nearly square shape"
            };
        }

        private static string LongestSeason(TitleFacts title, IReadOnlyList<SeenFile> files)
        {
            var season = files.GroupBy(f => f.Season).MaxBy(g => g.Count()).Key;

            return $"season {season} has {title.Episodes.Count(e => e.Season == season)} episodes";
        }

        private static string Many(IReadOnlyCollection<SeenFile> files, string what) => $"{files.Count} {what}{(files.Count == 1 ? null : "s")}";
    }
}
