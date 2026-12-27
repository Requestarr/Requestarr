using System;
using System.Collections.Generic;
using System.Linq;

namespace Requestarr.Core.MediaServers
{
    // Clears entries in Plex that are no app's title: one whose files are all gone, or one title that's there twice. A gone one
    // is only ever let go by Plex itself, scanning the folder it was in: Plex's own delete would take a file with it that's
    // back on the disk. And only while the library's other titles can be read, so a disk that's away loses nothing.
    public class PlexClearing
    {
        // How many other folders are looked in for one that can be read.
        private const int NeighboursTried = 20;

        private readonly IPlexServerApi _server;
        private readonly string _url;
        private readonly string _token;
        private readonly MediaServerFixOrder _order;

        public PlexClearing(IPlexServerApi server, string url, string token, MediaServerFixOrder order)
        {
            _server = server;
            _url = url;
            _token = token;
            _order = order;
        }

        public MediaServerFixStep Step(IReadOnlyList<PlexSection> libraries)
        {
            var entries = _order.Entries.Select(key => _server.Entry(_url, _token, key)).Where(e => e != null).ToList();

            if (libraries.FirstOrDefault(l => l.Key == _order.Library) is not { } library)
            {
                return Settled(MediaServerFixState.NotShown, MediaServerText.LibraryGone);
            }

            if (_order.Entries.Count > 1)
            {
                return PutTogether(entries);
            }

            return entries.Count == 0 ? Settled(MediaServerFixState.Right) : LetGo(library, entries[0]);
        }

        private MediaServerFixStep PutTogether(List<PlexItem> entries)
        {
            if (entries.Count < 2)
            {
                return Settled(MediaServerFixState.Right);
            }

            var kept = entries.MaxBy(e => _server.Files(_url, _token, e).Count(f => !f.IsGone));
            var others = entries.Where(e => e != kept).ToList();

            if (_order.Has(MediaServerFixActions.Merged) || !others.TrueForAll(kept.IsTwinOf))
            {
                return Settled(MediaServerFixState.NotShown, MediaServerText.StillTwice(kept.Name));
            }

            others.ForEach(e => _server.Merge(_url, _token, kept.Key, e.Key));

            return MediaServerFixStep.Doing(MediaServerFixActions.Merged);
        }

        private MediaServerFixStep LetGo(PlexSection library, PlexItem entry)
        {
            if (_order.Has(MediaServerFixActions.Scanned))
            {
                return Settled(MediaServerFixState.NotShown, MediaServerText.KeptInTrash(entry.Name));
            }

            var folders = _server.Files(_url, _token, entry).Select(f => FolderOf(library, f.Path)).Distinct().ToList();

            if (folders.Contains(null) || !folders.TrueForAll(f => IsSafeToScan(library, f)))
            {
                return Settled(MediaServerFixState.NotShown, MediaServerText.NotSurelyGone(entry.Name));
            }

            foreach (var folder in folders)
            {
                _server.Scan(_url, _token, library.Key, folder.Native);
            }

            return MediaServerFixStep.Doing(MediaServerFixActions.Scanned);
        }

        // The title folder a file was in, right under one of the library's own; null for a file in none.
        private static PlexFolder FolderOf(PlexSection library, string file)
        {
            foreach (var root in library.Folders)
            {
                var path = root.Replace('\\', '/').TrimEnd('/');

                if (file.StartsWith($"{path}/", StringComparison.OrdinalIgnoreCase) && file.IndexOf('/', path.Length + 1) is var end and > 0)
                {
                    return new PlexFolder(library, file[..end], 0, root.Contains('\\'));
                }
            }

            return null;
        }

        // Every file Plex has from there that isn't gone is on the disk, this entry's own are not, and so is something beside it.
        private bool IsSafeToScan(PlexSection library, PlexFolder folder)
        {
            var name = folder.Path[(folder.Path.LastIndexOf('/') + 1)..];
            var inside = _server.InFolder(_url, _token, library, name)
                .SelectMany(e => e.Files.Select(f => (IsThisEntry: _order.Entries.Contains(e.Item.Key), File: f)))
                .Where(f => folder.Contains(f.File.Path)).ToList();

            return inside.TrueForAll(f => f.IsThisEntry ? !IsOnDisk(f.File.Path) : f.File.IsGone || IsOnDisk(f.File.Path)) && HasNeighbour();

            bool IsOnDisk(string file) => Browse(file[..file.LastIndexOf('/')]).Contains(file, StringComparer.OrdinalIgnoreCase);

            bool HasNeighbour() => Browse(folder.Path[..folder.Path.LastIndexOf('/')])
                .Where(beside => !string.Equals(beside, folder.Path, StringComparison.OrdinalIgnoreCase)).Take(NeighboursTried).Any(beside => Browse(beside).Count > 0);

            List<string> Browse(string path) => _server.Browse(_url, _token, PlexFolder.ToNative(path, folder.IsWindows)).Select(p => p.Replace('\\', '/').TrimEnd('/')).ToList();
        }

        private MediaServerFixStep Settled(MediaServerFixState state, string problem = null) => new(state, problem) { IsBusy = _server.IsBusy(_url, _token) };
    }
}
