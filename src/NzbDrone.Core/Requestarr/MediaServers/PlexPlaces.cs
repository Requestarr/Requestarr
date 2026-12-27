using System;
using System.Collections.Generic;
using System.Linq;

namespace Requestarr.Core.MediaServers
{
    // A title's folder in one of Plex's libraries, with "/" between folders. Alike: how many folders, from the end, are named
    // as in the app's own path.
    public sealed record PlexFolder(PlexSection Library, string Path, int Alike, bool IsWindows)
    {
        // Written as the server writes its own folders.
        public string Native => ToNative(Path, IsWindows);

        public bool Contains(string file) => file.StartsWith($"{Path}/", StringComparison.OrdinalIgnoreCase);

        public static string ToNative(string path, bool isWindows)
        {
            if (!isWindows)
            {
                return path;
            }

            // A whole drive ends in one there.
            return path.EndsWith(':') ? $"{path}\\" : path.Replace('/', '\\');
        }

        // With "/" between folders and none at the end.
        public static string FromNative(string path) => path.Replace('\\', '/').TrimEnd('/');
    }

    // Where a title's folder and files are on Plex's own disk. Plex can see the library under another path than the app does,
    // and other titles' folders can have the same name, so the files are looked for where the path is most like the app's.
    public class PlexPlaces
    {
        private readonly Func<string, IReadOnlyList<string>> _browse;
        private readonly MediaServerFixOrder _order;
        private readonly string[] _parts;
        private readonly List<PlexFolder> _named;
        private readonly Lazy<List<PlexFolder>> _expected;

        // How many of the title's files each folder named like it has.
        private readonly Dictionary<PlexFolder, int> _held;
        private readonly Dictionary<string, HashSet<string>> _seen = new(StringComparer.OrdinalIgnoreCase);

        public PlexPlaces(Func<string, IReadOnlyList<string>> browse, MediaServerFixOrder order, IReadOnlyList<PlexSection> libraries)
        {
            _browse = browse;
            _order = order;
            _parts = order.Folder.Split('/', StringSplitOptions.RemoveEmptyEntries);

            _named = libraries.SelectMany(FoldersIn).ToList();
            _expected = new Lazy<List<PlexFolder>>(() => libraries.SelectMany(ExpectedIn).ToList());

            _held = _named.Distinct().ToDictionary(f => f, f => order.Files.Count(file => Holds(f, file)));

            var holders = MostAlike(_held.Where(h => h.Value > 0).Select(h => h.Key).ToList());
            var found = order.Files.Select(file => (File: file, Paths: FullestWith(file, holders))).ToList();

            Files = found.Where(f => f.Paths.Count == 1).Select(f => f.Paths[0]).ToList();
            Unclear = found.FirstOrDefault(f => f.Paths.Count > 1).File;
            Gone = found.Where(f => f.Paths.Count == 0).Select(f => f.File).ToList();
            Folders = holders.Where(h => Files.Any(h.Contains)).ToList();

            // Nothing left of it: its place is still scanned, so Plex lets go of it.
            if (Folders.Count == 0)
            {
                Folders = _named.Count > 0 ? MostAlike(_named) : _expected.Value;
            }
        }

        // The title's own folders; none when no library has the place it would be in.
        public IReadOnlyList<PlexFolder> Folders { get; }

        // The title's files, by their full path on Plex's disk.
        public IReadOnlyList<string> Files { get; }

        // Files that aren't on Plex's disk.
        public IReadOnlyList<string> Gone { get; }

        // A file two folders have, with nothing to tell which is the title's.
        public string Unclear { get; }

        // What Plex can look at again without letting go of anything: a file it can't see is on a disk that may only be away, and
        // a scan would take it out of Plex. So only folders that have all the title's files they should, and none at all while
        // not one of them can be read. Shown: the files Plex has from the title's folders now.
        public IReadOnlyList<(PlexSection Library, string Native)> SafeToScan(IReadOnlyList<string> shown) =>
            Files.Count == 0 ? Array.Empty<(PlexSection Library, string Native)>() : Folders.SelectMany(f => WholeFoldersIn(f, shown)).ToList();

        public bool IsOneOfFiles(PlexFile file) => Files.Contains(file.Path, StringComparer.OrdinalIgnoreCase);

        public bool IsOnDisk(string file) => Folders.FirstOrDefault(f => f.Contains(file)) is { } folder && IsOnDisk(file, folder.IsWindows);

        // Another title's folder can have the same name, and even a file named the same: this one is only surely the title's
        // when no other is as much like the app's path, and there's no better place the folder is missing from.
        public bool IsSurelyOurs(string file)
        {
            var folder = Folders.First(f => f.Contains(file));

            return !_named.Exists(o => !IsSamePath(o, folder) && o.Alike >= folder.Alike) && !_expected.Value.Exists(o => o.Alike > folder.Alike);
        }

        // The title's folder when it misses none of its files, or the folders in it that have some and miss none. A file Plex
        // shows is only missing with its whole folder: beside others that are there, it was replaced or removed.
        private IEnumerable<(PlexSection Library, string Native)> WholeFoldersIn(PlexFolder folder, IReadOnlyList<string> shown)
        {
            var missing = Gone.Concat(_order.Rest.Where(file => !Folders.Any(f => Holds(f, file)))).Select(file => PathIn(folder, file))
                .Concat(shown.Where(file => folder.Contains(file) && Look(ParentOf(file), folder.IsWindows).Count == 0)).ToList();

            if (missing.Count == 0)
            {
                return new[] { (folder.Library, folder.Native) };
            }

            return Files.Where(folder.Contains).Select(ParentOf).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(whole => !missing.Exists(file => file.StartsWith($"{whole}/", StringComparison.OrdinalIgnoreCase)))
                .Select(whole => (folder.Library, PlexFolder.ToNative(whole, folder.IsWindows)));
        }

        // Whatever the end of the app's path is that Plex has in one of the library's own folders.
        private IEnumerable<PlexFolder> FoldersIn(PlexSection library) =>
            library.Folders.SelectMany(root => EndsOf(_parts).Select(end => FolderAt(library, root, end))).Where(IsThere);

        // Where the library would have it, whether it does or not.
        private IEnumerable<PlexFolder> ExpectedIn(PlexSection library)
        {
            var parents = _parts[..^1];

            if (parents.Length == 0)
            {
                return Array.Empty<PlexFolder>();
            }

            return library.Folders.SelectMany(root => EndsOf(parents).Select(end => FolderAt(library, root, end))
                .Append(FolderAt(library, root, null))
                .Where(parent => parent.Path.EndsWith($"/{parents[^1]}", StringComparison.OrdinalIgnoreCase) && IsThere(parent))
                .Take(1)
                .Select(parent => FolderAt(library, parent.Native, _order.FolderName)));
        }

        private PlexFolder FolderAt(PlexSection library, string root, string end)
        {
            var slashed = PlexFolder.FromNative(root);
            var path = end == null ? slashed : $"{slashed}/{end}";

            return new PlexFolder(library, path, AlikeTo(path), root.Contains('\\'));
        }

        // Where this file is, in the folder with the most of the title's files: more than one only when nothing tells them apart.
        private List<string> FullestWith(string file, IReadOnlyList<PlexFolder> holders)
        {
            var with = holders.Where(h => Holds(h, file)).ToList();
            var most = with.Select(h => _held[h]).DefaultIfEmpty().Max();

            return with.Where(h => _held[h] == most).Select(h => PathIn(h, file)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private string PathIn(PlexFolder folder, string file) => $"{folder.Path}{file[_order.FolderName.Length..]}";

        private bool Holds(PlexFolder folder, string file) => IsOnDisk(PathIn(folder, file), folder.IsWindows);

        private static bool IsSamePath(PlexFolder one, PlexFolder other) => string.Equals(one.Path, other.Path, StringComparison.OrdinalIgnoreCase);

        private static List<PlexFolder> MostAlike(IReadOnlyList<PlexFolder> folders) => folders.Where(f => f.Alike == folders.Max(o => o.Alike)).ToList();

        private int AlikeTo(string path) =>
            path.Split('/').Reverse().Zip(_parts.Reverse()).TakeWhile(p => string.Equals(p.First, p.Second, StringComparison.OrdinalIgnoreCase)).Count();

        private bool IsThere(PlexFolder folder) => Look(folder.Path, folder.IsWindows).Count > 0;

        private bool IsOnDisk(string path, bool isWindows) => Look(ParentOf(path), isWindows).Contains(path);

        private static string ParentOf(string path) => path[..path.LastIndexOf('/')];

        private HashSet<string> Look(string folder, bool isWindows)
        {
            if (!_seen.TryGetValue(folder, out var seen))
            {
                seen = _browse(PlexFolder.ToNative(folder, isWindows)).Select(p => p.Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
                _seen[folder] = seen;
            }

            return seen;
        }

        private static IEnumerable<string> EndsOf(string[] parts) => Enumerable.Range(1, parts.Length).Select(n => string.Join('/', parts[^n..]));
    }
}
