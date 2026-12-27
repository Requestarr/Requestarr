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

        public static string ToNative(string path, bool isWindows) => isWindows ? path.Replace('/', '\\') : path;
    }

    // One of the title's files on Plex's disk, and the libraries whose folders it's in.
    public sealed record PlexPlace(string Path, IReadOnlyList<PlexFolder> Folders);

    // Where a title's folder and files are on Plex's own disk. Plex can see the library under another path than the app does,
    // and other titles' folders can have the same name, so each file is looked for where the path is most like the app's.
    public class PlexPlaces
    {
        private readonly Func<string, IReadOnlyList<string>> _browse;
        private readonly MediaServerFixOrder _order;
        private readonly string[] _parts;
        private readonly Dictionary<string, HashSet<string>> _seen = new(StringComparer.OrdinalIgnoreCase);

        public PlexPlaces(Func<string, IReadOnlyList<string>> browse, MediaServerFixOrder order, IReadOnlyList<PlexSection> libraries)
        {
            _browse = browse;
            _order = order;
            _parts = order.Folder.Split('/', StringSplitOptions.RemoveEmptyEntries);

            var folders = libraries.SelectMany(FoldersIn).ToList();
            var found = order.Files.Select(file => PlacesOf(file, folders)).ToList();

            Places = found.Where(f => f.Count == 1).Select(f => f[0]).ToList();
            Unclear = order.Files.Zip(found).FirstOrDefault(f => f.Second.Count > 1).First;
            Gone = order.Files.Zip(found).Where(f => f.Second.Count == 0).Select(f => f.First).ToList();
            Folders = Places.Count > 0 ? Places.SelectMany(p => p.Folders).Distinct().ToList() : MostAlike(folders);

            // Nothing left of it, in a library that is there: its place is still scanned, so Plex lets go of it.
            if (Folders.Count == 0)
            {
                Folders = libraries.SelectMany(EmptyPlacesIn).ToList();
            }
        }

        // The title's own folders; none when no library has the place it would be in.
        public IReadOnlyList<PlexFolder> Folders { get; }

        public IReadOnlyList<PlexPlace> Places { get; }

        // Files that aren't on Plex's disk.
        public IReadOnlyList<string> Gone { get; }

        // A file two folders have, with nothing to tell which is the title's.
        public string Unclear { get; }

        // Whatever the end of the app's path is that Plex has in one of the library's own folders.
        private IEnumerable<PlexFolder> FoldersIn(PlexSection library) =>
            library.Folders.SelectMany(root => EndsOf(_parts).Select(end => FolderAt(library, root, end))).Where(f => Look(f.Path, f.IsWindows).Count > 0);

        private IEnumerable<PlexFolder> EmptyPlacesIn(PlexSection library)
        {
            var parents = _parts[..^1];

            return parents.Length == 0
                ? Array.Empty<PlexFolder>()
                : library.Folders.SelectMany(root => EndsOf(parents).Select(end => FolderAt(library, root, end))
                    .Append(FolderAt(library, root, null))
                    .Where(parent => parent.Path.EndsWith($"/{parents[^1]}", StringComparison.OrdinalIgnoreCase) && Look(parent.Path, parent.IsWindows).Count > 0)
                    .Take(1)
                    .Select(parent => parent with { Path = $"{parent.Path}/{_order.FolderName}" }));
        }

        private PlexFolder FolderAt(PlexSection library, string root, string end)
        {
            var slashed = root.Replace('\\', '/').TrimEnd('/');
            var path = end == null ? slashed : $"{slashed}/{end}";

            return new PlexFolder(library, path, AlikeTo(path), root.Contains('\\'));
        }

        // The places on the disk that can be this file's: more than one only when nothing tells them apart.
        private List<PlexPlace> PlacesOf(string file, IReadOnlyList<PlexFolder> folders)
        {
            var below = file[_order.FolderName.Length..];
            var holders = folders.Where(f => IsOnDisk($"{f.Path}{below}", f.IsWindows)).ToList();

            return MostAlike(holders).GroupBy(f => $"{f.Path}{below}", StringComparer.OrdinalIgnoreCase).Select(g => new PlexPlace(g.Key, g.ToList())).ToList();
        }

        private static List<PlexFolder> MostAlike(IReadOnlyList<PlexFolder> folders) => folders.Where(f => f.Alike == folders.Max(o => o.Alike)).ToList();

        private int AlikeTo(string path) =>
            path.Split('/').Reverse().Zip(_parts.Reverse()).TakeWhile(p => string.Equals(p.First, p.Second, StringComparison.OrdinalIgnoreCase)).Count();

        private bool IsOnDisk(string path, bool isWindows) => Look(path[..path.LastIndexOf('/')], isWindows).Contains(path);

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
