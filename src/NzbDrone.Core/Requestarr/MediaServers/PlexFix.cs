using System;
using System.Collections.Generic;
using System.Linq;

namespace Requestarr.Core.MediaServers
{
    // One look at a title a person says is missing or wrong in Plex, and the next thing that puts it right: Plex scans the
    // title's folder, the files are looked for, an entry with another title's information or none is matched to this one,
    // and its information is refreshed. Plex works on each in its own time, so the caller looks again until it has settled.
    public class PlexFix
    {
        private readonly IPlexServerApi _server;
        private readonly string _url;
        private readonly string _token;
        private readonly MediaServerFixOrder _order;
        private readonly string _site;

        // Site: whose IDs Plex names this kind of title by.
        public PlexFix(IPlexServerApi server, string url, string token, MediaServerFixOrder order, string site)
        {
            _server = server;
            _url = url;
            _token = token;
            _order = order;
            _site = site;
        }

        public MediaServerFixStep Step(IReadOnlyList<PlexSection> libraries)
        {
            var folders = libraries.SelectMany(l => FoldersIn(l).Select(folder => (Library: l, Folder: folder))).ToList();

            if (folders.Count == 0)
            {
                return Settled(MediaServerFixState.NotShown, MediaServerText.FolderNotThere(_order.FolderName));
            }

            if (!_order.Has(MediaServerFixActions.Scanned))
            {
                folders.ForEach(f => _server.Scan(_url, _token, f.Library.Key, f.Folder));
                return MediaServerFixStep.Doing(MediaServerFixActions.Scanned);
            }

            // One file can be in several of the server's libraries. The ones that don't have it (yet) matter only when none does.
            var looks = folders.Select(f => f.Library).Distinct().Select(EntriesIn).ToList();
            var entries = looks.Where(l => l.Missing == null).SelectMany(l => l.Entries).ToList();

            return entries.Count == 0 ? NotThere(looks[0].Missing, folders.Select(f => f.Folder)) : PutRight(entries);
        }

        private MediaServerFixStep PutRight(List<Entry> entries)
        {
            var id = _order.Title.Ids.FirstOrDefault(i => i.StartsWith(_site, StringComparison.Ordinal));
            var wrong = id == null ? new List<Entry>() : entries.Where(e => !e.Item.IsKnownBy(_order.Title.Ids)).ToList();

            if (wrong.Count > 0)
            {
                return Match(wrong, id);
            }

            if (!_order.Has(MediaServerFixActions.Refreshed))
            {
                // The show or artist, and the one episode or track that was picked.
                var pieces = _order.IsOnePiece ? entries.SelectMany(e => e.Files).Select(f => f.Key) : Array.Empty<string>();

                foreach (var key in entries.Select(e => e.Item.Key).Concat(pieces).Distinct())
                {
                    _server.Refresh(_url, _token, key);
                }

                return MediaServerFixStep.Doing(MediaServerFixActions.Refreshed);
            }

            return entries.SelectMany(e => e.Files).FirstOrDefault(f => !f.IsReadable) is { } unreadable
                ? Settled(MediaServerFixState.BadFile, MediaServerText.FileUnreadable(NameOf(unreadable.Path)))
                : Settled(MediaServerFixState.Right);
        }

        // Another title's files under the same entry are split off first, or they would get this one's information.
        private MediaServerFixStep Match(List<Entry> wrong, string id)
        {
            var shared = wrong.Where(e => e.HoldsOthers).ToList();

            if (shared.Count > 0 && !_order.Has(MediaServerFixActions.Split))
            {
                shared.ForEach(e => _server.Split(_url, _token, e.Item.Key));
                return MediaServerFixStep.Doing(MediaServerFixActions.Split);
            }

            if (shared.Count > 0 || _order.Has(MediaServerFixActions.Matched))
            {
                return Settled(MediaServerFixState.NotShown, MediaServerText.StillAnother(wrong[0].Item.Title));
            }

            return wrong.TrueForAll(e => _server.MatchTo(_url, _token, e.Item.Key, id.Replace("://", "-")))
                ? MediaServerFixStep.Doing(MediaServerFixActions.Matched)
                : Settled(MediaServerFixState.NotShown, MediaServerText.UnknownId(id));
        }

        // Why a file isn't in the library: it's gone from the disk, or Plex won't take it.
        private MediaServerFixStep NotThere(string file, IEnumerable<string> folders)
        {
            var inFolder = file[(file.IndexOf('/') + 1)..];
            var isOnDisk = folders.Any(folder =>
            {
                var path = $"{Slashed(folder)}/{inFolder}";
                return _server.Browse(_url, _token, Native(path[..path.LastIndexOf('/')], folder)).Any(p => string.Equals(Slashed(p), path, StringComparison.OrdinalIgnoreCase));
            });

            return Settled(MediaServerFixState.BadFile, isOnDisk ? MediaServerText.FileNotTaken(NameOf(file)) : MediaServerText.FileGone(NameOf(file)));
        }

        // The title's folder as Plex sees it, which can be under another path than the app's: whatever the end of the app's
        // path is that Plex has in one of the library's own folders.
        private IEnumerable<string> FoldersIn(PlexSection library)
        {
            var parts = _order.Folder.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var ends = Enumerable.Range(1, parts.Length).Select(n => string.Join('/', parts[^n..])).ToList();

            return library.Folders
                .Select(root => ends.Select(end => Native($"{Slashed(root).TrimEnd('/')}/{end}", root)).FirstOrDefault(folder => _server.Browse(_url, _token, folder).Count > 0))
                .Where(folder => folder != null);
        }

        // Every entry that holds one of the files, or the first file none does.
        private (List<Entry> Entries, string Missing) EntriesIn(PlexSection library)
        {
            var left = _order.Files.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var entries = new List<Entry>();

            while (left.Count > 0)
            {
                var file = left.First();

                if (_server.FindFile(_url, _token, library, file) is not { } item)
                {
                    return (entries, file);
                }

                var files = _server.Files(_url, _token, item).Select(f => (File: f, End: EndOf(f.Path))).ToList();
                entries.Add(new Entry(item, files.Where(f => left.Contains(f.End)).Select(f => f.File).ToList(), files.Exists(f => f.End == null)));
                left.ExceptWith(files.Select(f => f.End));
                left.Remove(file);
            }

            return (entries, null);
        }

        // A path from the title's own folder down, or null when it isn't in it.
        private string EndOf(string path)
        {
            var at = path.IndexOf($"/{_order.FolderName}/", StringComparison.OrdinalIgnoreCase);
            return at < 0 ? null : path[(at + 1)..];
        }

        private MediaServerFixStep Settled(MediaServerFixState state, string problem = null) => new(state, problem) { IsBusy = _server.IsBusy(_url, _token) };

        private static string Slashed(string path) => path.Replace('\\', '/');

        // Written as the server writes its own folders (Windows or not).
        private static string Native(string path, string like) => like.Contains('\\') ? path.Replace('/', '\\') : path;

        private static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

        // Files: the title's own ones there.
        private sealed record Entry(PlexItem Item, IReadOnlyList<PlexFile> Files, bool HoldsOthers);
    }
}
