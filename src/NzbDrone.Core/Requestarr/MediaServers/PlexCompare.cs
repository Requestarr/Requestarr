using System;
using System.Collections.Generic;
using System.Linq;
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

        private readonly PlexShelf _shelf;
        private readonly LibraryProblemText _text;
        private readonly ContentType _type;
        private readonly DateTime _now;
        private readonly Dictionary<string, bool> _covered = new(SamePath.Comparer);
        private List<Look> _looks;

        // Every title by its folder's name, those without files too.
        private ILookup<string, MediaServerTitle> _byFolder;

        // Server: its name, as problems call it.
        public PlexCompare(PlexShelf shelf, string server, ContentType type, DateTime now)
        {
            _shelf = shelf;
            _text = new LibraryProblemText(server, type);
            _type = type;
            _now = now;
        }

        public IReadOnlyList<LibraryProblem> Compare(IReadOnlyList<KnownTitle> titles)
        {
            _byFolder = titles.Where(t => t.Folder != null).ToLookup(t => t.FolderName, t => t.Title, SamePath.Comparer);
            _looks = titles.Where(t => t.FileCount > 0 && t.Folder != null).Select(LookFor).ToList();
            LeaveToTheirOwn(_looks);
            _looks.Where(l => l.Folders.Count > 0).ToList().ForEach(Read);

            var problems = _looks.Where(l => !l.IsUnread).Select(l => ShownWrong(l) ?? LeftBehind(l) ?? ThereTwice(l) ?? Missing(l) ?? HoldsNobodys(l)).Where(p => p != null);

            return problems.Concat(NotShared()).Concat(NoAppsOwn())
                .Concat(_shelf.Thinned.Select(l => new LibraryProblem(_type, l.Title, _text.DiskAway) { Library = l.Key, Plan = _text.BringDiskBack })).ToList();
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
            foreach (var claims in looks.SelectMany(l => l.Folders.Select(f => (Folder: f, Look: l))).ToLookup(c => c.Folder, c => c.Look, SamePath.Comparer).Where(c => c.Count() > 1))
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

            var sizes = files.GroupBy(f => f.Path, SamePath.Comparer).ToDictionary(g => g.Key, g => g.First().Size, SamePath.Comparer);
            look.Known = there.Where(f => sizes.ContainsKey(look.InTitle(f))).ToHashSet();
            look.IsSameFiles = look.Known.Any(f => sizes[look.InTitle(f)] == f.File.Size);
            var shown = look.Known.Select(look.InTitle).ToHashSet(SamePath.Comparer);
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
            var found = Of(look, _text.WithoutDetails) with { Fix = ProblemFix.Change, Plan = _text.ChangeTo(look.Title.Name), ShownAs = entry.Item.Name, ShownKey = entry.Item.Key };

            if (entry.Item.IsUnmatched)
            {
                return found;
            }

            found = found with { Shown = entry.Item.TitleOf(_type), Says = _text.BothSay(look.Title.App, look.Title.Name, entry.Item.Name) };

            // An album made with others can be all an artist has.
            return _type != ContentType.Tv || files.Count == live
                ? found with { Problem = _text.WrongTitle(look.Title.Title, found.Shown), IsCertain = _type != ContentType.Music }
                : found with { Problem = _text.UnderAnother(files.Count), Fix = ProblemFix.Move, Plan = _text.Move(files.Count, look.Title.Name), Files = files.Select(look.InTitle).ToList() };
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

            if (dead == null)
            {
                return null;
            }

            return Of(look, _text.StillListed) with
            {
                Title = dead.Key.Item.Name,
                Says = dead.Key.IsWrongFor(look.Title.Title) ? _text.FolderHas(look.Title.Name) : null,
                Fix = ProblemFix.Remove,
                Plan = _text.RemoveEntry,
                Files = dead.Select(look.InTitle).ToList(),
                ShownAs = dead.Key.Item.Name,
                ShownKey = dead.Key.Item.Key
            };
        }

        private LibraryProblem ThereTwice(Look look)
        {
            var twice = look.Files.Select(f => f.Entry).Distinct()
                .FirstOrDefault(e => !e.IsWrongFor(look.Title.Title) && _shelf.TwinsOf(e).Any(twin => twin != e && !HoldsAnothers(twin)));

            return twice == null ? null : Of(look, _text.Twice) with
            {
                Fix = ProblemFix.Merge,
                Plan = _text.Merge(_shelf.TwinsOf(twice).Count(twin => !HoldsAnothers(twin))),
                ShownAs = twice.Item.Name,
                ShownKey = twice.Item.Key
            };

            // Another title's files, shown as this one: that's the other's to put right.
            bool HoldsAnothers(ShelfEntry twin) =>
                twin.Files.Except(look.Files).Any(f => !f.IsGone && IsAnothers(look, f));
        }

        // As the fix decides it (FileOwner.IsPlain), or it would leave what's listed.
        private bool IsAnothers(Look look, ShelfFile file)
        {
            var folders = file.Path.Split('/').SelectMany(name => _byFolder[name]).ToList();

            return folders.Count > 0 ? folders.Exists(t => !t.Ids.Intersect(look.Title.Title.Ids).Any()) : NobodysOwner(look, file) is { IsPlain: true };
        }

        // For a file in no app's folder.
        private static FileOwner NobodysOwner(Look look, ShelfFile file) => FileOwners.NamedOwner(look.Title.Title, look.Title.Names, file.Path);

        private LibraryProblem Missing(Look look)
        {
            // Folders of its name are there, and nothing tells whose they are.
            var isUnclear = look.IsNamedThere && look.Folders.Count == 0;

            if (_shelf.IsPartlyAway || isUnclear || !IsCovered(look.Title.Root))
            {
                return null;
            }

            var files = look.Folders.Count > 0 ? look.NotShown : look.Title.Files();
            var missing = files?.Where(f => !IsNew(f)).ToList();

            if (missing == null || missing.Count == 0)
            {
                return null;
            }

            var found = Of(look, _text.Missing) with { Fix = ProblemFix.Scan, Plan = _text.ScanFolder };

            if (look.Known.Count > 0)
            {
                var entry = look.Known.First().Entry.Item;

                return found with
                {
                    Problem = _text.PiecesMissing(missing.Count),
                    Says = _text.Counts(look.Title.App, look.Title.FileCount, look.Known.DistinctBy(f => f.Path).Count()),
                    Files = missing.Select(f => f.Path).ToList(),
                    ShownAs = entry.Name,
                    ShownKey = entry.Key
                };
            }

            if (look.Files.Count > 0)
            {
                return found with { Problem = _text.StillListed, Files = look.Files.Select(look.InTitle).Distinct().ToList() };
            }

            return ElsewhereCount(look) >= look.Title.FileCount ? null : WhyMissing(look, found);
        }

        // How many files Plex has of the title in folders of another name.
        private int ElsewhereCount(Look look) => _shelf.Named(look.Title.Title).SelectMany(e => e.Files).Where(f => !f.IsGone).DistinctBy(f => f.Path).Count();

        // Files under the title that are named as another one no app has: only an admin knows whether they belong there. Another
        // title of the apps' is told of its own.
        private LibraryProblem HoldsNobodys(Look look)
        {
            if (_type == ContentType.Music)
            {
                return null;
            }

            var others = look.Files.Select(f => f.Entry).Distinct().Where(e => !e.IsWrongFor(look.Title.Title)).SelectMany(e => e.Files.Except(look.Files))
                .Where(f => !f.IsGone && !f.Path.Split('/').Any(_byFolder.Contains))
                .Select(f => (File: f, Owner: NobodysOwner(look, f))).Where(f => f.Owner != null).ToList();

            if (others.Count == 0)
            {
                return null;
            }

            var other = others[0].Owner.Name;
            var entry = others[0].File.Entry.Item;

            return Of(look, MediaServerText.HasOthers(PlexText.Name, other)) with
            {
                Plan = PlexText.PartOthers(other),
                Files = others.Select(o => _shelf.Native(o.File.Path)).Distinct().ToList(),
                ShownAs = entry.Name,
                ShownKey = entry.Key
            };
        }

        // Its folder is looked for beside those of the app's other titles there.
        private LibraryProblem WhyMissing(Look look, LibraryProblem found)
        {
            var named = PlexShelf.NameOf(look.Title.Root);
            var parents = _looks.Where(l => l.IsSameFiles && SamePath.Is(l.Title.Root, look.Title.Root)).SelectMany(l => l.Folders).Select(PlexShelf.ParentOf)
                .Distinct(SamePath.Comparer).DefaultIfEmpty(_shelf.Roots.Find(r => SamePath.Is(PlexShelf.NameOf(r), named)) ?? _shelf.LibraryFolders.GetValueOrDefault(named, look.Title.Root)).ToList();
            var held = parents.Select(parent => _shelf.HoldsAnything(parent, look.Title.FolderName)).ToList();

            if (held.Contains(true))
            {
                return found with { Says = _text.NotScanned };
            }

            return found with
            {
                Says = held.Contains(false) ? _text.CannotRead : _text.CannotSee,
                Fix = ProblemFix.None,
                Plan = _text.LetRead(_shelf.Native($"{parents[0]}/{look.Title.FolderName}"))
            };
        }

        // Folders of the apps that none of Plex's libraries has: one row for all that's in one.
        private IEnumerable<LibraryProblem> NotShared()
        {
            if (_shelf.IsPartlyAway)
            {
                return Array.Empty<LibraryProblem>();
            }

            return _looks.GroupBy(l => l.Title.Root, SamePath.Comparer)
                .Where(root => !root.Any(l => l.IsNamedThere) && !IsCovered(root.Key))
                .Select(root => (Folder: root.Key, Missing: root.Where(l => ElsewhereCount(l) < l.Title.FileCount).ToList()))
                .Where(root => root.Missing.Count > 0 && !IsAllNew(root.Missing[0]))
                .Select(root => new LibraryProblem(_type, root.Folder, _text.MissingFrom(root.Missing.Count))
                {
                    Says = _text.FolderNotShared,
                    Plan = _text.AddFolder(root.Folder),
                    Folder = root.Folder,
                    Files = root.Missing.Select(l => l.Title.FolderName).ToList()
                });
        }

        private bool IsAllNew(Look look) => look.Title.Files() is not { } files || files.All(IsNew);

        private bool IsNew(KnownFile file) => file.Added != null && _now - file.Added <= NewFor;

        // Entries no app's title has files under: all gone, or the same title more than once.
        private IEnumerable<LibraryProblem> NoAppsOwn()
        {
            var theirs = _looks.SelectMany(l => l.Files).Select(f => f.Entry).ToHashSet();
            var others = _shelf.Entries.Where(e => !theirs.Contains(e) && !_shelf.TwinsOf(e).Any(theirs.Contains)).ToList();
            var twins = others.Select(_shelf.TwinsOf).Where(t => t.Count > 0).Distinct().ToList();

            return twins.Select(t => OfEntries(t, _text.Twice) with { Fix = ProblemFix.Merge, Plan = _text.Merge(t.Count) })
                .Concat(others.Where(e => e.IsGone && _shelf.TwinsOf(e).Count == 0)
                    .Select(e => OfEntries(new[] { e }, _text.StillListed) with { Says = _text.NoAppHas, Fix = ProblemFix.Remove, Plan = _text.RemoveEntry }));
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
                var beside = _looks.Where(l => SamePath.Is(l.Title.Root, root)).ToList();
                isCovered = beside.Exists(l => l.IsSameFiles) || (_shelf.LibraryFolders.ContainsKey(name) && !beside.Exists(l => l.IsNamedThere) && !IsAnotherRoots(name));
                _covered[root] = isCovered;
            }

            return isCovered;
        }

        private bool IsAnotherRoots(string name) => _looks.Exists(l => l.IsSameFiles && SamePath.Is(PlexShelf.NameOf(l.Title.Root), name));

        private LibraryProblem Of(Look look, string problem) =>
            new(_type, look.Title.Name, problem) { BackendId = look.Title.BackendId, ItemId = look.Title.ItemId, Folder = look.Title.Folder };

        private LibraryProblem OfEntries(IReadOnlyList<ShelfEntry> entries, string problem) => new(_type, entries[0].Item.Name, problem)
        {
            Library = entries[0].Library.Key,
            Entries = entries.Select(e => e.Item.Key).ToList(),
            Files = entries.SelectMany(e => e.Files).Select(f => _shelf.Native(f.Path)).Distinct().ToList(),
            ShownAs = entries[0].Item.Name,
            ShownKey = entries[0].Item.Key
        };

        private static int AlikeTo(string path, string folder) =>
            path.Split('/').Reverse().Zip(folder.Split('/').Reverse()).TakeWhile(p => SamePath.Is(p.First, p.Second)).Count();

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
                var folder = Folders.First(f => SamePath.IsUnder(file.Path, f));
                return $"{Title.FolderName}{SamePath.Below(file.Path, folder)}";
            }
        }
    }
}
