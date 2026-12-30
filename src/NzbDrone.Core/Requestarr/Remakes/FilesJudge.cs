using System;
using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Lookalikes;

namespace Requestarr.Core.Remakes
{
    public record ListedEpisode(int Season, int Number, string Title)
    {
        public TimeSpan? Runtime { get; init; }
    }

    // What's known of a title that another can be mistaken for.
    public record TitleFacts(string Title, int? Year)
    {
        // Its ID where it's listed, and the ones it had there before.
        public IReadOnlyList<string> Ids { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> OtherTitles { get; init; } = Array.Empty<string>();

        // None when they aren't known.
        public IReadOnlyList<ListedEpisode> Episodes { get; init; } = Array.Empty<ListedEpisode>();
        public IReadOnlyList<string> Albums { get; init; } = Array.Empty<string>();

        // How long the movie, or one of the show's episodes, plays.
        public TimeSpan? Runtime { get; init; }

        // What tells an artist from others of the name: "Brooklyn-based indie pop duo".
        public string About { get; init; }

        // It couldn't be read now, so only its name and year are here.
        public bool IsUnread { get; init; }

        public string Name => Requests.Titles.WithYear(Title, Year);

        public IEnumerable<string> Names => OtherTitles.Append(Title);

        public int? GoesByYear => TitleNames.YearOf(Title, Year);
    }

    // One of a title's files, and everything about it that can say which of two titles it is.
    public record SeenFile(int Id, string Path)
    {
        public int? Season { get; init; }
        public IReadOnlyList<int> Numbers { get; init; } = Array.Empty<int>();

        // What it was called before the app named it: the release it was grabbed as, the file that came in.
        public IReadOnlyList<string> Releases { get; init; } = Array.Empty<string>();
        public TimeSpan? Runtime { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }

        // Music: the album it's of.
        public string Album { get; init; }
    }

    public enum FilesAnswer
    {
        // Nothing tells, too little does, or the signs disagree.
        Unsure,

        // They're the title the app says.
        App,

        // They're the title the media server says.
        Server,

        // Some of each.
        Mixed
    }

    // What says so.
    public enum FileSign
    {
        Year,
        Name,
        EpisodeTitle,

        // An episode only one of the two has.
        Number,

        // An album only one of the two has.
        Album,

        // These two can fit by chance: they never decide, only keep an answer from being certain.
        Runtime,
        Shape
    }

    public record FileEvidence(SeenFile File, FileSign Sign, bool IsApps);

    public record FilesVerdict(FilesAnswer Answer, IReadOnlyList<FileEvidence> Evidence, IReadOnlyList<SeenFile> Servers);

    // Which of two titles some files are, when an app and the media server disagree: by the names they came with, their
    // episodes, how long they play and the shape of an old picture. An answer other than Unsure takes several files that agree
    // (all of them when there are only a few), most of every season's, and none that say otherwise.
    public class FilesJudge
    {
        public const int Several = 3;

        // Two titles this close together can't be told apart by a year: sources disagree by one.
        private const int YearsApart = 2;

        private const int LastSquareYear = 2003;
        private const int FirstWideYear = 2008;
        private const double SquareUpTo = 1.4;

        private static readonly TimeSpan FitsWithin = TimeSpan.FromMinutes(3);
        private static readonly TimeSpan DiffersFrom = TimeSpan.FromMinutes(10);

        private readonly TitleFacts _app;
        private readonly TitleFacts _server;

        public FilesJudge(TitleFacts app, TitleFacts server)
        {
            _app = app;
            _server = server;
        }

        public FilesVerdict Judge(IReadOnlyList<SeenFile> files)
        {
            var evidence = files.SelectMany(SignsOf).Distinct().ToList();
            var telling = evidence.Where(e => !IsWeak(e)).ToLookup(e => e.File);
            var apps = telling.Where(f => f.All(e => e.IsApps)).ToList();
            var servers = telling.Where(f => f.All(e => !e.IsApps)).ToList();
            var isSplit = telling.Count > apps.Count + servers.Count;

            return new FilesVerdict(AnswerOf(), evidence, servers.Select(f => f.Key).ToList());

            FilesAnswer AnswerOf()
            {
                if (isSplit)
                {
                    return FilesAnswer.Unsure;
                }

                if (apps.Count > 0 && servers.Count > 0)
                {
                    return FilesAnswer.Mixed;
                }

                var isApps = apps.Count > 0;

                if (!IsEnough(isApps ? apps : servers, files) || IsDoubted(evidence, isApps))
                {
                    return FilesAnswer.Unsure;
                }

                return isApps ? FilesAnswer.App : FilesAnswer.Server;
            }
        }

        // The files that by themselves say they're the media server's title, whatever the rest are.
        public IReadOnlyList<SeenFile> Strays(IEnumerable<SeenFile> files) => files.Where(f => Judge(new[] { f }).Answer == FilesAnswer.Server).ToList();

        // A few files that are all there is do when what each came as says so. An episode's number alone never does for a few.
        private static bool IsEnough(IReadOnlyCollection<IGrouping<SeenFile, FileEvidence>> agreeing, IReadOnlyList<SeenFile> files) =>
            SpeaksForAll(agreeing.Select(f => f.Key).ToHashSet(), files) &&
            (agreeing.Count >= Several || (files.Count > 0 && agreeing.Count(f => f.Any(e => e.Sign != FileSign.Number)) == files.Count));

        // Seasons come one by one, so one season's files don't say what another's are. Specials seldom say anything.
        private static bool SpeaksForAll(HashSet<SeenFile> agreeing, IReadOnlyList<SeenFile> files) =>
            files.Where(f => f.Season != 0).GroupBy(f => f.Season).All(season => season.Count(agreeing.Contains) * 2 >= season.Count());

        // Most of the files with a picture or a length that tells the two apart have the other's.
        private static bool IsDoubted(IReadOnlyList<FileEvidence> evidence, bool isApps)
        {
            var weak = evidence.Where(IsWeak).ToList();

            return weak.Count(e => e.IsApps != isApps) * 2 > weak.Count;
        }

        private static bool IsWeak(FileEvidence evidence) => evidence.Sign is FileSign.Runtime or FileSign.Shape;

        private IEnumerable<FileEvidence> SignsOf(SeenFile file) =>
            file.Releases.SelectMany(r => new[] { ByYear(r), ByName(r) }).Concat(ByFileName(file))
                .Append(ByEpisodeTitle(file)).Append(ByNumber(file)).Append(ByAlbum(file)).Append(ByRuntime(file)).Append(ByShape(file))
                .Where(s => s != null).Select(s => new FileEvidence(file, s.Value.Sign, s.Value.IsApps));

        // The app names its files by its own title, so what one is called now says something only when that's the other's.
        private IEnumerable<(FileSign Sign, bool IsApps)?> ByFileName(SeenFile file) =>
            new[] { ByYear(NameOf(file)), ByName(NameOf(file)) }.Where(s => s is { IsApps: false });

        private static string NameOf(SeenFile file) => file.Path[(file.Path.LastIndexOf('/') + 1)..];

        private (FileSign Sign, bool IsApps)? ByYear(string release)
        {
            if (_app.GoesByYear is not { } apps || _server.GoesByYear is not { } servers || Math.Abs(apps - servers) < YearsApart ||
                !TitleNames.IsNamed(release, _app.Names.Concat(_server.Names), out var year))
            {
                return null;
            }

            return Only(FileSign.Year, year == apps, year == servers);
        }

        // "Hawaii Five-O" and "Hawaii Five-0" are written either way.
        private (FileSign Sign, bool IsApps)? ByName(string release) => Spelled(_app.Title) == Spelled(_server.Title)
            ? null
            : Only(FileSign.Name, IsNamedOnly(release, _app, _server), IsNamedOnly(release, _server, _app));

        // "The Office (US)" is often just "The Office" in a release, so that name says nothing.
        private static bool IsNamedOnly(string release, TitleFacts title, TitleFacts other) =>
            TitleNames.IsNamed(release, title.Names.Where(name => !other.Names.Any(o => TitleNames.IsShortenedTo(o, name))), out _);

        private static string Spelled(string title) => string.Join(' ', TitleNames.Words(title)).Replace('0', 'o');

        // The app names files by its own list, so the name one has now says something only when it's the other's. "Pilot" and
        // "Pilot (1)" can't be told apart by what a name begins with.
        private (FileSign Sign, bool IsApps)? ByEpisodeTitle(SeenFile file)
        {
            var (apps, servers) = (TitleIn(_app, file), TitleIn(_server, file));

            if (string.IsNullOrWhiteSpace(apps) || string.IsNullOrWhiteSpace(servers) || TitleNames.BeginsWith(apps, servers) || TitleNames.BeginsWith(servers, apps))
            {
                return null;
            }

            var isApps = file.Releases.Any(r => TitleNames.SaysEpisode(r, apps));
            var isServers = file.Releases.Append(NameOf(file)).Any(r => TitleNames.SaysEpisode(r, servers));

            return Only(FileSign.EpisodeTitle, isApps, isServers);
        }

        private static string TitleIn(TitleFacts title, SeenFile file) => EpisodeIn(title, file)?.Title;

        private static ListedEpisode EpisodeIn(TitleFacts title, SeenFile file) =>
            file.Numbers.Count == 0 ? null : title.Episodes.FirstOrDefault(e => e.Season == file.Season && e.Number == file.Numbers[0]);

        // The episode's own length, when it's one episode and that's known; else what one of the title's usually has.
        private static TimeSpan? RuntimeIn(TitleFacts title, SeenFile file) => (file.Numbers.Count == 1 ? EpisodeIn(title, file)?.Runtime : null) ?? title.Runtime;

        // Specials are numbered every which way.
        private (FileSign Sign, bool IsApps)? ByNumber(SeenFile file)
        {
            if (file.Season is null or 0 || file.Numbers.Count == 0 || _app.Episodes.Count == 0 || _server.Episodes.Count == 0)
            {
                return null;
            }

            return Only(FileSign.Number, file.Numbers.Any(n => Has(_app, n)), file.Numbers.Any(n => Has(_server, n)));

            bool Has(TitleFacts title, int number) => title.Episodes.Any(e => e.Season == file.Season && e.Number == number);
        }

        // An album by the artist's own name says nothing: both can have one.
        private (FileSign Sign, bool IsApps)? ByAlbum(SeenFile file)
        {
            if (file.Album == null || _app.Albums.Count == 0 || _server.Albums.Count == 0 || TitleNames.SameWords(file.Album, _app.Title))
            {
                return null;
            }

            return Only(FileSign.Album, Has(_app), Has(_server));

            bool Has(TitleFacts artist) => artist.Albums.Any(a => TitleNames.SameWords(a, file.Album));
        }

        private (FileSign Sign, bool IsApps)? ByRuntime(SeenFile file)
        {
            if (file.Runtime is not { } plays || RuntimeIn(_app, file) is not { } apps || RuntimeIn(_server, file) is not { } servers)
            {
                return null;
            }

            return Only(FileSign.Runtime, Fits(apps, servers), Fits(servers, apps));

            bool Fits(TimeSpan title, TimeSpan other) => (plays - title).Duration() <= FitsWithin && (plays - other).Duration() >= DiffersFrom;
        }

        // A picture nearly square is from before wide screens. A wide one says nothing: old shows are cut to fit.
        private (FileSign Sign, bool IsApps)? ByShape(SeenFile file)
        {
            var isSquare = file.Height > 0 && (double)file.Width / file.Height <= SquareUpTo;

            return isSquare ? Only(FileSign.Shape, IsOlder(_app, _server), IsOlder(_server, _app)) : null;

            static bool IsOlder(TitleFacts title, TitleFacts other) => title.GoesByYear <= LastSquareYear && other.GoesByYear >= FirstWideYear;
        }

        private static (FileSign Sign, bool IsApps)? Only(FileSign sign, bool isApps, bool isServers) => isApps == isServers ? null : (sign, isApps);
    }
}
