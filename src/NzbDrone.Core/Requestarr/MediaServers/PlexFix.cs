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
            var places = new PlexPlaces(folder => _server.Browse(_url, _token, folder), _order, libraries);

            if (places.Folders.Count == 0)
            {
                return Settled(MediaServerFixState.NotShown, MediaServerText.FolderNotThere(_order.FolderName));
            }

            if (places.Unclear != null)
            {
                return Settled(MediaServerFixState.NotShown, MediaServerText.TwoFolders(NameOf(places.Unclear), _order.FolderName));
            }

            if (!_order.Has(MediaServerFixActions.Scanned))
            {
                foreach (var folder in places.Folders)
                {
                    _server.Scan(_url, _token, folder.Library.Key, folder.Native);
                }

                return MediaServerFixStep.Doing(MediaServerFixActions.Scanned);
            }

            return Look(places);
        }

        private MediaServerFixStep Look(PlexPlaces places)
        {
            var entries = places.Folders.Select(f => f.Library).Distinct().SelectMany(l => EntriesIn(l, places)).ToList();
            var shown = entries.SelectMany(e => e.Files).Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);

            // Gone from the disk, or Plex won't take them.
            var bad = places.Gone.Select(f => MediaServerText.FileGone(NameOf(f)))
                .Concat(places.Files.Where(f => !shown.Contains(f)).Select(f => MediaServerText.FileNotTaken(NameOf(f))))
                .ToList();

            if (bad.Count > 0 && (entries.Count == 0 || !_order.Has(MediaServerFixActions.LeftOut)))
            {
                return Settled(MediaServerFixState.BadFile, Reason(bad)) with { HasRest = entries.Count > 0 };
            }

            return PutRight(entries, bad, places);
        }

        private MediaServerFixStep PutRight(List<Entry> entries, List<string> bad, PlexPlaces places)
        {
            var id = _order.Title.Ids.FirstOrDefault(i => i.StartsWith(_site, StringComparison.Ordinal));
            var wrong = id == null ? new List<Entry>() : entries.Where(e => IsWrong(e.Item)).ToList();
            var right = entries.Except(wrong).ToList();

            if (Match(wrong.Where(e => IsOursToMatch(e, places)).ToList(), id) is { } matching)
            {
                return matching;
            }

            if (right.Count > 0 && !_order.Has(MediaServerFixActions.Refreshed))
            {
                // The show or artist, and the one episode or track that was picked.
                var pieces = _order.IsOnePiece ? right.SelectMany(e => e.Files).Select(f => f.Key) : Array.Empty<string>();

                foreach (var key in right.Select(e => e.Item.Key).Concat(pieces).Distinct())
                {
                    _server.Refresh(_url, _token, key);
                }

                return MediaServerFixStep.Doing(MediaServerFixActions.Refreshed);
            }

            if (wrong.Count > 0)
            {
                return Settled(MediaServerFixState.NotShown, Reason(wrong.Select(e => WhyWrong(e, id, places)).Concat(bad).ToList()));
            }

            bad.AddRange(entries.SelectMany(e => e.Files).Where(f => !f.IsReadable).Select(f => f.Path).Distinct().Select(f => MediaServerText.FileUnreadable(NameOf(f))));

            if (bad.Count == 0)
            {
                return Settled(MediaServerFixState.Right);
            }

            return Settled(bad.Count < _order.Files.Count ? MediaServerFixState.SomeBad : MediaServerFixState.BadFile, Reason(bad));
        }

        // Plainly another title's information, or none. A library whose IDs say nothing either way (one without online
        // information, or read by a plugin) is left as it is.
        private bool IsWrong(PlexItem item) => item.IsUnmatched || _order.Title.Ids.Any(id => item.IsAnother(_order.Title.Ids, SiteOf(id)));

        // Nothing of another title's: its folder can be named the same. And an artist can rightly hold albums from several
        // folders: splitting it would take them all apart.
        private bool IsOursToMatch(Entry entry, PlexPlaces places) =>
            entry.Files.All(f => places.IsSurelyOurs(f.Path)) && !(entry.HoldsOthers && _order.Title.Type == Users.ContentType.Music);

        // Another title's files under the same entry are split off first, or they would get this one's information. Null when
        // there's nothing more to do about them.
        private MediaServerFixStep Match(List<Entry> wrong, string id)
        {
            if (wrong.Count == 0 || _order.Has(MediaServerFixActions.Matched))
            {
                return null;
            }

            var shared = wrong.Where(e => e.HoldsOthers).ToList();

            if (shared.Count > 0 && !_order.Has(MediaServerFixActions.Split))
            {
                shared.ForEach(e => _server.Split(_url, _token, e.Item.Key));
                return MediaServerFixStep.Doing(MediaServerFixActions.Split);
            }

            var matched = wrong.Except(shared).Count(e => _server.MatchTo(_url, _token, e.Item.Key, id.Replace("://", "-")));

            return matched > 0 ? MediaServerFixStep.Doing(MediaServerFixActions.Matched) : null;
        }

        private string WhyWrong(Entry entry, string id, PlexPlaces places)
        {
            if (entry.Files.FirstOrDefault(f => !places.IsSurelyOurs(f.Path)) is { } file)
            {
                return MediaServerText.UnsureFolder(places.Folders.First(f => f.Contains(file.Path)).Native, entry.Item.Title);
            }

            return entry.HoldsOthers || _order.Has(MediaServerFixActions.Matched) ? MediaServerText.StillAnother(entry.Item.Title) : MediaServerText.UnknownId(id);
        }

        // Every entry in the library that holds one of the title's files.
        private List<Entry> EntriesIn(PlexSection library, PlexPlaces places)
        {
            var here = places.Files.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var left = new Queue<string>(here);
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var entries = new List<Entry>();

            while (left.TryDequeue(out var path))
            {
                if (found.Contains(path) || _server.FindFile(_url, _token, library, path) is not { } item)
                {
                    continue;
                }

                var files = _server.Files(_url, _token, item);
                var own = files.Where(f => here.Contains(f.Path)).ToList();
                var holdsOthers = files.Any(f => !places.Folders.Any(o => o.Contains(f.Path)));
                entries.Add(new Entry(item, own, holdsOthers));
                found.UnionWith(own.Select(f => f.Path));
            }

            return entries;
        }

        private MediaServerFixStep Settled(MediaServerFixState state, string problem = null) => new(state, problem) { IsBusy = _server.IsBusy(_url, _token) };

        private static string Reason(List<string> bad) => bad.Count == 1 ? bad[0] : MediaServerText.AndMore(bad[0], bad.Count - 1);

        private static string SiteOf(string id) => id[..(id.IndexOf("://", StringComparison.Ordinal) + "://".Length)];

        private static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

        // Files: the title's own ones there.
        private sealed record Entry(PlexItem Item, IReadOnlyList<PlexFile> Files, bool HoldsOthers);
    }
}
