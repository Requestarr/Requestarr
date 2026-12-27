using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // What the apps have next to what Plex shows of it: titles and episodes missing there, shown as another title or under
    // one, there twice, and entries whose files are all gone. A title Plex shows with as many files of the same size in all is
    // right as it is; only the others have their files read from their app.
    public class PlexCompare
    {
        // Plex may not have seen a file yet that just came in.
        public static readonly TimeSpan NewFor = TimeSpan.FromHours(1);

        private static readonly Regex EpisodeNumber = new(@"S(?<season>\d+)E(?<episode>\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private readonly PlexShelf _shelf;
        private readonly string _server;
        private readonly ContentType _type;
        private readonly DateTime _now;
        private readonly Dictionary<string, bool> _covered = new(StringComparer.OrdinalIgnoreCase);
        private List<Look> _looks;

        // Every title by its folder's name, those without files too.
        private ILookup<string, MediaServerTitle> _byFolder;

        // Server: its name, as problems call it.
        public PlexCompare(PlexShelf shelf, string server, ContentType type, DateTime now)
        {
            _shelf = shelf;
            _server = server;
            _type = type;
            _now = now;
        }

        public IReadOnlyList<LibraryProblem> Compare(IReadOnlyList<KnownTitle> titles)
        {
            _byFolder = titles.Where(t => t.Folder != null).ToLookup(t => t.FolderName, t => t.Title, StringComparer.OrdinalIgnoreCase);
            _looks = titles.Where(t => t.FileCount > 0 && t.Folder != null).Select(LookFor).ToList();
            LeaveToTheirOwn(_looks);
            _looks.Where(l => l.Folders.Count > 0).ToList().ForEach(Read);

            var problems = _looks.Where(l => !l.IsUnread).Select(l => ShownWrong(l) ?? LeftBehind(l) ?? ThereTwice(l) ?? Missing(l)).Where(p => p != null);

            return problems.Concat(NoAppsOwn()).Concat(_shelf.Thinned.Select(l => new LibraryProblem(_type, l.Title, LibraryProblemText.DiskAway) { Library = l.Key })).ToList();
        }

        // The folders named as the title's, where the path is most like the app's.
        private Look LookFor(KnownTitle title)
        {
            var named = _shelf.FoldersNamed(title.FolderName).Select(f => (Folder: f, Alike: AlikeTo(f, title.Folder))).ToList();
            var most = named.Select(n => n.Alike).DefaultIfEmpty().Max();

            return new Look(title, most) { Folders = named.Where(n => n.Alike == most).Select(n => n.Folder).ToList(), IsNamedThere = named.Count > 0 };
        }

        // Two titles can have a folder of the same name: it's the one's whose path it's most like, or nobody's.
        private static void LeaveToTheirOwn(List<Look> looks)
        {
            foreach (var claims in looks.SelectMany(l => l.Folders.Select(f => (Folder: f, Look: l))).ToLookup(c => c.Folder, c => c.Look, StringComparer.OrdinalIgnoreCase).Where(c => c.Count() > 1))
            {
                var most = claims.Max(l => l.Alike);
                var best = claims.Where(l => l.Alike == most).ToList();
                var isOneTitle = best.TrueForAll(l => l == best[0] || l.Title.Title.Ids.Intersect(best[0].Title.Title.Ids).Any());

                foreach (var other in claims.Where(l => !isOneTitle || l.Alike < most))
                {
                    other.Folders.Remove(claims.Key);
                }
            }
        }

        private void Read(Look look)
        {
            look.Files = look.Folders.SelectMany(_shelf.FilesIn).ToList();
            var there = look.Files.Where(f => !f.IsGone).ToList();
            var once = there.DistinctBy(f => f.Path).ToList();

            if (once.Count == look.Title.FileCount && look.Title.Size > 0 && once.Sum(f => f.File.Size) == look.Title.Size)
            {
                look.Known = there.ToHashSet();
                look.IsSameFiles = true;
                return;
            }

            if (look.Title.Files() is not { } files)
            {
                look.IsUnread = true;
                return;
            }

            var sizes = files.GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Size, StringComparer.OrdinalIgnoreCase);
            look.Known = there.Where(f => sizes.ContainsKey(look.InTitle(f))).ToHashSet();
            look.IsSameFiles = look.Known.Any(f => sizes[look.InTitle(f)] == f.File.Size);
            var shown = look.Known.Select(look.InTitle).ToHashSet(StringComparer.OrdinalIgnoreCase);
            look.NotShown = files.Where(f => !shown.Contains(f.Path)).ToList();
        }

        private LibraryProblem ShownWrong(Look look)
        {
            var live = look.Files.Where(f => !f.IsGone).DistinctBy(f => f.Path).Count();
            var wrong = look.Files.GroupBy(f => f.Entry).Where(g => g.Key.IsWrongFor(look.Title.Title))
                .Select(g => (Entry: g.Key, Files: g.Where(f => IsTheirs(look, f)).DistinctBy(f => f.Path).ToList(), HoldsOthers: g.Count() < g.Key.Files.Count))
                .Where(w => w.Files.Count > 0 && (_type != ContentType.Music || (!w.HoldsOthers && IsTheArtists(look, w.Entry, w.Files.Count == live))))
                .OrderByDescending(w => w.Files.Count).ToList();

            if (wrong.Count == 0)
            {
                return null;
            }

            var (entry, files, _) = wrong[0];
            var isWhole = _type != ContentType.Tv || files.Count == live;

            if (entry.Item.IsUnmatched)
            {
                return Of(look, LibraryProblemText.NoDetails);
            }

            if (isWhole)
            {
                // An album made with others can be all an artist has.
                return Of(look, LibraryProblemText.ShownAs(entry.Item.Name)) with { IsCertain = _type != ContentType.Music };
            }

            return Of(look, files.Count == 1
                ? LibraryProblemText.Under(PieceOf(look, files[0].File.Season, files[0].File.Number), entry.Item.Name)
                : LibraryProblemText.ManyUnder(files.Count, entry.Item.Name));
        }

        // An album made with others is rightly under who made it, whichever artist's folder it's in: only an entry with
        // everything the artist has, or by the artist's own name, is surely this one's.
        private static bool IsTheArtists(Look look, ShelfEntry entry, bool hasEverything) =>
            hasEverything || (entry.Item.IsUnmatched && entry.Item.Title == look.Title.Title.Title);

        // An entry that only ever had this title's files, all gone now: another title's, or the title's own beside the one it
        // has now (an edition that was replaced).
        private LibraryProblem LeftBehind(Look look)
        {
            var dead = look.Files.GroupBy(f => f.Entry)
                .Where(g => g.Key.IsWrongFor(look.Title.Title) || (look.Known.Count > 0 && _shelf.TwinsOf(g.Key).Count == 0))
                .FirstOrDefault(g => g.Count() == g.Key.Files.Count && g.All(f => f.IsGone || (!look.Known.Contains(f) && !_shelf.IsOnDisk(f))));

            return dead == null ? null : Of(look, LibraryProblemText.Gone(_server)) with { Title = dead.Key.Item.Name };
        }

        private LibraryProblem ThereTwice(Look look)
        {
            var isTwice = look.Files.Select(f => f.Entry).Distinct()
                .Any(e => !e.IsWrongFor(look.Title.Title) && _shelf.TwinsOf(e).Any(twin => twin != e && !HoldsAnothers(twin)));

            return isTwice ? Of(look, LibraryProblemText.Twice(_server)) : null;

            // Another title's files, shown as this one: that's the other's to put right.
            bool HoldsAnothers(ShelfEntry twin) =>
                twin.Files.Except(look.Files).Any(f => !f.IsGone && f.Path.Split('/').Any(name => _byFolder[name].Any(t => !t.Ids.Intersect(look.Title.Title.Ids).Any())));
        }

        private LibraryProblem Missing(Look look)
        {
            // Folders of its name are there, and nothing tells whose they are.
            var isUnclear = look.IsNamedThere && look.Folders.Count == 0;

            if (_shelf.IsPartlyAway || isUnclear || !IsCovered(look.Title.Root))
            {
                return null;
            }

            var files = look.Folders.Count > 0 ? look.NotShown : look.Title.Files();
            var missing = files?.Where(f => f.Added == null || _now - f.Added > NewFor).ToList();

            if (missing == null || missing.Count == 0)
            {
                return null;
            }

            if (look.Known.Count == 0)
            {
                return Of(look, look.Files.Count > 0 ? LibraryProblemText.Gone(_server) : LibraryProblemText.NotThere(_server));
            }

            return Of(look, missing.Count > 1
                ? LibraryProblemText.ManyNotThere(missing.Count, _type, _server)
                : LibraryProblemText.PieceNotThere(PieceOf(look, missing[0].Path), _server));
        }

        // Entries no app's title has files under: all gone, or the same title more than once.
        private IEnumerable<LibraryProblem> NoAppsOwn()
        {
            var theirs = _looks.SelectMany(l => l.Files).Select(f => f.Entry).ToHashSet();
            var others = _shelf.Entries.Where(e => !theirs.Contains(e) && !_shelf.TwinsOf(e).Any(theirs.Contains)).ToList();
            var twins = others.Select(_shelf.TwinsOf).Where(t => t.Count > 0).Distinct().ToList();

            return twins.Select(t => OfEntries(t, LibraryProblemText.Twice(_server)))
                .Concat(others.Where(e => e.IsGone && _shelf.TwinsOf(e).Count == 0).Select(e => OfEntries(new[] { e }, LibraryProblemText.Gone(_server))));
        }

        // The app's own files, and whatever else is in a show's or an artist's folder; a movie's can have another movie's in it.
        private bool IsTheirs(Look look, ShelfFile file) => look.Known.Contains(file) || (!file.IsGone && _type != ContentType.Movie && _shelf.IsOnDisk(file));

        // Whether Plex has the app's folder this title is in: one of the files there is in Plex too, or a library is named the
        // same, isn't another of the apps' folders, and has nothing else by its titles' names. Without that, none of an app's
        // titles belong in Plex.
        private bool IsCovered(string root)
        {
            if (!_covered.TryGetValue(root, out var isCovered))
            {
                var name = PlexShelf.NameOf(root);
                var beside = _looks.Where(l => string.Equals(l.Title.Root, root, StringComparison.OrdinalIgnoreCase)).ToList();
                isCovered = beside.Exists(l => l.IsSameFiles) || (_shelf.LibraryNames.Contains(name) && !beside.Exists(l => l.IsNamedThere) && !IsAnotherRoots(name));
                _covered[root] = isCovered;
            }

            return isCovered;
        }

        private bool IsAnotherRoots(string name) => _looks.Exists(l => l.IsSameFiles && string.Equals(PlexShelf.NameOf(l.Title.Root), name, StringComparison.OrdinalIgnoreCase));

        // A file Plex doesn't have: the app named it by its episode.
        private static string PieceOf(Look look, string path)
        {
            var number = EpisodeNumber.Match(path);

            return number.Success ? PieceOf(look, int.Parse(number.Groups["season"].Value), int.Parse(number.Groups["episode"].Value)) : PieceOf(look, null, null);
        }

        private static string PieceOf(Look look, int? season, int? number) =>
            number == null ? LibraryProblemText.OnePiece(look.Title.Title.Type) : LibraryProblemText.Episode(season, number.Value, look.Files.TrueForAll(f => f.File.Season is null or 1) && season is null or 1);

        private LibraryProblem Of(Look look, string problem) =>
            new(_type, Requests.Titles.WithYear(look.Title.Title.Title, look.Title.Title.Year), problem) { BackendId = look.Title.BackendId, ItemId = look.Title.ItemId };

        private LibraryProblem OfEntries(IReadOnlyList<ShelfEntry> entries, string problem) =>
            new(_type, entries[0].Item.Name, problem) { Library = entries[0].Library.Key, Entries = entries.Select(e => e.Item.Key).ToList() };

        private static int AlikeTo(string path, string folder) =>
            path.Split('/').Reverse().Zip(folder.Split('/').Reverse()).TakeWhile(p => string.Equals(p.First, p.Second, StringComparison.OrdinalIgnoreCase)).Count();

        // One title and what Plex has in its folder.
        private sealed class Look
        {
            public Look(KnownTitle title, int alike)
            {
                Title = title;
                Alike = alike;
            }

            public KnownTitle Title { get; }

            // How many folders, from the end, are named as in the app's own path.
            public int Alike { get; }
            public List<string> Folders { get; init; }

            // Plex has a folder of its name, its own or not.
            public bool IsNamedThere { get; init; }

            public List<ShelfFile> Files { get; set; } = new();

            // Of those, the ones the app has too, and still there.
            public HashSet<ShelfFile> Known { get; set; } = new();
            public IReadOnlyList<KnownFile> NotShown { get; set; } = Array.Empty<KnownFile>();

            // The very same file, by its size as well.
            public bool IsSameFiles { get; set; }
            public bool IsUnread { get; set; }

            // As the app names it: from the title's own folder down.
            public string InTitle(ShelfFile file)
            {
                var folder = Folders.First(f => file.Path.StartsWith($"{f}/", StringComparison.OrdinalIgnoreCase));
                return $"{Title.FolderName}{file.Path[folder.Length..]}";
            }
        }
    }
}
