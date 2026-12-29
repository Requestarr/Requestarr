using System;
using System.Collections.Generic;
using System.Linq;

namespace Requestarr.Core.MediaServers
{
    // A file as one entry has it. IsGone: Plex says so, or its folder isn't in the library any more.
    public sealed record ShelfFile(ShelfEntry Entry, PlexFile File, bool IsGone, bool IsWindows)
    {
        public string Path => File.Path;
    }

    // A movie, show or artist in one of Plex's libraries, with all its files.
    public sealed class ShelfEntry
    {
        public ShelfEntry(PlexSection library, PlexItem item)
        {
            Library = library;
            Item = item;
        }

        public PlexSection Library { get; }
        public PlexItem Item { get; }
        public List<ShelfFile> Files { get; } = new();

        public bool IsGone => Files.Count > 0 && Files.TrueForAll(f => f.IsGone);

        public bool IsWrongFor(MediaServerTitle title) => Library.HasInformation && Item.IsWrongFor(title);
    }

    // Everything Plex shows of one kind, found by the folders its files are in. What's in a library folder that can't be read
    // now is left out: its disk may only be away. So is all that's gone from one that lost a lot at once: a folder made of
    // several disks still has the others' titles while one is away.
    public class PlexShelf
    {
        // A few gone titles are gone; many are on a disk that's away, or more than a few where that's one in so many.
        private const int FewGone = 5;
        private const int ManyGone = 20;
        private const int OneInMany = 20;

        private readonly Func<string, IReadOnlyList<string>> _browse;
        private readonly Dictionary<string, List<ShelfFile>> _byFolder = new(SamePath.Comparer);
        private readonly Dictionary<string, HashSet<string>> _seen = new(SamePath.Comparer);
        private readonly HashSet<string> _windows = new(SamePath.Comparer);
        private readonly ILookup<string, string> _byName;
        private readonly ILookup<string, ShelfEntry> _byId;
        private readonly Dictionary<ShelfEntry, List<ShelfEntry>> _twins;

        public PlexShelf(Func<string, IReadOnlyList<string>> browse, IEnumerable<(PlexSection Library, IReadOnlyList<PlexEntry> Entries)> libraries)
        {
            _browse = browse;

            foreach (var (library, entries) in libraries)
            {
                Add(library, entries);
            }

            _byName = _byFolder.Keys.ToLookup(NameOf, SamePath.Comparer);
            _byId = Entries.SelectMany(e => e.Item.Ids.Select(id => (Id: id, Entry: e))).ToLookup(e => e.Id, e => e.Entry, StringComparer.OrdinalIgnoreCase);
            _twins = Entries.Where(e => !e.Item.IsUnmatched && !string.IsNullOrEmpty(e.Item.Guid))
                .GroupBy(e => (e.Library.Key, e.Item.Guid, e.Item.Edition)).Where(g => g.Count() > 1)
                .SelectMany(g => g.Select(e => (Entry: e, All: g.ToList()))).ToDictionary(t => t.Entry, t => t.All);
        }

        public List<ShelfEntry> Entries { get; } = new();

        // The last name of each library folder: "movies".
        public HashSet<string> LibraryNames { get; } = new(SamePath.Comparer);

        public bool IsPartlyAway { get; private set; }

        // Libraries whose files aren't all there: a disk may be away.
        public List<PlexSection> Thinned { get; } = new();

        public IReadOnlyList<string> FoldersNamed(string name) => _byName[name].ToList();

        // The entries that are this title by its IDs, wherever their files are.
        public IReadOnlyList<ShelfEntry> Named(MediaServerTitle title) => title.Ids.SelectMany(id => _byId[id]).Distinct().ToList();

        // Whether the server can see anything in the folder of this name there; null when it isn't there at all.
        public bool? HoldsAnything(string parent, string name)
        {
            var isWindows = IsWindows(parent);
            var folder = Look(parent, isWindows).FirstOrDefault(f => SamePath.Is(NameOf(f), name));

            return folder == null ? null : Look(folder, isWindows).Count > 0;
        }

        // As the server writes its own paths.
        public string Native(string path) => PlexFolder.ToNative(path, IsWindows(path));

        // The library folders on the disk now, by their full path there.
        public List<string> Roots { get; } = new();

        public IReadOnlyList<ShelfFile> FilesIn(string folder) => _byFolder[folder];

        // The entries that are one title, this one included; none when it's there once.
        public IReadOnlyList<ShelfEntry> TwinsOf(ShelfEntry entry) => _twins.TryGetValue(entry, out var twins) ? twins : Array.Empty<ShelfEntry>();

        public bool IsOnDisk(ShelfFile file) => Look(ParentOf(file.Path), file.IsWindows).Contains(file.Path);

        public static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

        public static string ParentOf(string path) => path[..path.LastIndexOf('/')];

        private void Add(PlexSection library, IReadOnlyList<PlexEntry> entries)
        {
            var roots = library.Folders.Select(f => (Path: PlexFolder.FromNative(f), IsWindows: f.Contains('\\'))).ToList();
            LibraryNames.UnionWith(roots.Select(r => NameOf(r.Path)));

            var here = roots.Where(r => Look(r.Path, r.IsWindows).Count > 0).ToList();
            Roots.AddRange(here.Select(r => r.Path));
            _windows.UnionWith(roots.Where(r => r.IsWindows).Select(r => r.Path));
            var thinned = here.Where(r => LostMany(r.Path, r.IsWindows, entries)).ToList();

            // A folder that never had anything Plex knows of is only empty.
            var isAway = roots.Except(here).Any(r => entries.Any(e => e.Files.Any(f => IsUnder(f.Path, r.Path))));

            if (thinned.Count > 0 || isAway)
            {
                IsPartlyAway = true;
                Thinned.Add(library);
            }

            foreach (var entry in entries.Where(IsSurelyKnown))
            {
                var kept = new ShelfEntry(library, entry.Item);
                Entries.Add(kept);

                foreach (var file in entry.Files)
                {
                    var root = here.First(r => IsUnder(file.Path, r.Path));
                    Place(new ShelfFile(kept, file, file.IsGone || !IsThere(file, root.Path, root.IsWindows), root.IsWindows), root.Path);
                }
            }

            // It has a file on the disk, or all of them are gone from one that's there.
            bool IsSurelyKnown(PlexEntry entry) =>
                entry.Files.All(f => here.Exists(r => IsUnder(f.Path, r.Path))) &&
                (entry.Files.Any(f => here.Exists(r => IsUnder(f.Path, r.Path) && IsThere(f, r.Path, r.IsWindows))) || !entry.Files.Any(f => thinned.Exists(r => IsUnder(f.Path, r.Path))));
        }

        private bool LostMany(string root, bool isWindows, IReadOnlyList<PlexEntry> entries)
        {
            var titles = entries.SelectMany(e => e.Files).Where(f => IsUnder(f.Path, root)).Select(f => TopOf(f.Path, root)).ToHashSet(SamePath.Comparer);
            var gone = titles.Count(t => !Look(root, isWindows).Contains(t));

            return gone > ManyGone || (gone > FewGone && gone * OneInMany > titles.Count);
        }

        // The title's folder is, in the library's own.
        private bool IsThere(PlexFile file, string root, bool isWindows) => Look(root, isWindows).Contains(TopOf(file.Path, root));

        // Under every folder between the library's own and the file.
        private void Place(ShelfFile file, string root)
        {
            file.Entry.Files.Add(file);

            for (var folder = ParentOf(file.Path); folder.Length > root.Length; folder = ParentOf(folder))
            {
                if (!_byFolder.TryGetValue(folder, out var files))
                {
                    _byFolder[folder] = files = new List<ShelfFile>();
                }

                files.Add(file);
            }
        }

        private bool IsWindows(string path) => _windows.Any(r => SamePath.Is(r, path) || IsUnder(path, r));

        private static bool IsUnder(string file, string root) => file.StartsWith($"{root}/", StringComparison.OrdinalIgnoreCase);

        // What the library folder itself has: the title's folder, or the file when it's in none.
        private static string TopOf(string file, string root)
        {
            var end = file.IndexOf('/', root.Length + 1);
            return end < 0 ? file : file[..end];
        }

        private HashSet<string> Look(string folder, bool isWindows)
        {
            if (!_seen.TryGetValue(folder, out var seen))
            {
                seen = _browse(PlexFolder.ToNative(folder, isWindows)).Select(PlexFolder.FromNative).ToHashSet(SamePath.Comparer);
                _seen[folder] = seen;
            }

            return seen;
        }
    }
}
