using System;
using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // One look at a title a person says is missing or wrong in Plex, and the next thing that puts it right: Plex scans the
    // title's folder, the files are looked for, an entry with another title's information or none is matched to this one,
    // and its information is refreshed. Plex works on each in its own time, so the caller looks again until it has settled.
    // An entry matched to a title that's there already becomes part of it: that's how a wrong or dead one goes. Plex's own
    // delete is never used: it takes files on the disk with it.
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

            // The disk may only be away.
            if (places.Files.Count == 0)
            {
                return Settled(MediaServerFixState.BadFile, Reason(places.Gone.Select(f => MediaServerText.FileGone(NameOf(f))).ToList()));
            }

            var entries = places.Folders.Select(f => f.Library).Distinct().SelectMany(l => EntriesIn(l, places)).ToList();

            if (_order.Has(MediaServerFixActions.Scanned))
            {
                return Look(places, entries);
            }

            foreach (var (library, folder) in places.SafeToScan)
            {
                _server.Scan(_url, _token, library.Key, folder);
            }

            // Named now: the scan itself can take one away.
            return MediaServerFixStep.Doing(MediaServerFixActions.Scanned) with { Found = Cleared(entries.Where(IsWrong)) };
        }

        private MediaServerFixStep Look(PlexPlaces places, List<Entry> entries)
        {
            var shown = entries.SelectMany(e => e.Files).Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var hasAny = places.Files.Any(shown.Contains);

            // Gone from the disk, or Plex won't take them.
            var bad = places.Gone.Select(f => MediaServerText.FileGone(NameOf(f)))
                .Concat(places.Files.Where(f => !shown.Contains(f)).Select(f => MediaServerText.FileNotTaken(NameOf(f))))
                .ToList();

            if (bad.Count > 0 && (!hasAny || !_order.Has(MediaServerFixActions.LeftOut)))
            {
                return Settled(MediaServerFixState.BadFile, Reason(bad)) with { HasRest = hasAny };
            }

            return PutRight(entries, bad, places);
        }

        private MediaServerFixStep PutRight(List<Entry> entries, List<string> bad, PlexPlaces places)
        {
            var id = _order.Title.Ids.FirstOrDefault(i => i.StartsWith(_site, StringComparison.Ordinal));
            var wrong = id == null ? new List<Entry>() : entries.Where(IsWrong).ToList();
            var right = entries.Where(e => !e.IsDead).Except(wrong).ToList();

            if (Match(wrong.Where(e => IsOursToMatch(e, places)).ToList(), id) is { } matching)
            {
                return matching with { Found = Cleared(wrong) };
            }

            if (Merge(right) is { } merging)
            {
                return merging;
            }

            if (right.Count > 0 && !_order.Has(MediaServerFixActions.Refreshed))
            {
                // The show or artist, and the one episode or track that was picked.
                var pieces = _order.IsOnePiece ? right.SelectMany(e => e.Files).Where(places.IsOneOfFiles).Select(f => f.Key) : Array.Empty<string>();

                foreach (var key in right.Select(e => e.Item.Key).Concat(pieces).Distinct())
                {
                    _server.Refresh(_url, _token, key);
                }

                return MediaServerFixStep.Doing(MediaServerFixActions.Refreshed);
            }

            var stillWrong = wrong.Where(e => !e.IsDead).ToList();

            if (stillWrong.Count > 0)
            {
                return Settled(MediaServerFixState.NotShown, Reason(stillWrong.Select(e => WhyWrong(e, id, places)).Concat(bad).ToList()));
            }

            bad.AddRange(entries.SelectMany(e => e.Files).Where(f => places.IsOneOfFiles(f) && !f.IsReadable).Select(f => f.Path).Distinct().Select(f => MediaServerText.FileUnreadable(NameOf(f))));

            if (bad.Count == 0)
            {
                // A dead entry left over doesn't keep the title from being right; the admins hear of it.
                return Settled(MediaServerFixState.Right, wrong.Count == 0 ? null : MediaServerText.LeftOver(wrong[0].Item.Name));
            }

            return Settled(bad.Count < _order.Files.Count ? MediaServerFixState.SomeBad : MediaServerFixState.BadFile, Reason(bad));
        }

        // One that keeps files of its own, and has only gone ones of this title's, is that title's own business.
        private bool IsWrong(Entry entry) => entry.Item.IsWrongFor(_order.Title) && !(entry.IsDead && entry.HoldsOthers);

        // Nothing of another title's: its folder can be named the same. And an artist can rightly hold albums from several
        // folders: splitting it would take them all apart. A gone file that's back on the disk isn't gone.
        private bool IsOursToMatch(Entry entry, PlexPlaces places) =>
            entry.Files.Concat(entry.Gone).All(f => places.IsSurelyOurs(f.Path)) &&
            !(entry.HoldsOthers && _order.Title.Type == ContentType.Music) &&
            !(entry.IsDead && entry.Gone.Any(f => places.IsOnDisk(f.Path)));

        // An entry without details, or by the title's own name, has no name that says which it was.
        private List<ClearedEntry> Cleared(IEnumerable<Entry> wrong) => wrong
            .Where(e => !e.Item.IsUnmatched && e.Item.Name != Titles.WithYear(_order.Title.Title, _order.Title.Year))
            .Select(e => new ClearedEntry(e.Item.Key, e.Item.Name, e.HoldsOthers ? ClearedKind.Shared : ClearedKind.Wrong)).ToList();

        // The title itself, there more than once: everything goes under the entry with the most of its files.
        private MediaServerFixStep Merge(List<Entry> right)
        {
            if (_order.Has(MediaServerFixActions.Merged))
            {
                return null;
            }

            var twins = right.Where(e => !string.IsNullOrEmpty(e.Item.Guid)).OrderByDescending(e => e.Files.Count).DistinctBy(e => (e.Library.Key, e.Item.Guid, e.Item.Edition))
                .SelectMany(e => _server.WithGuid(_url, _token, e.Library, e.Item.Guid).Where(e.Item.IsTwinOf).Select(twin => (Kept: e.Item, Twin: twin)))
                .ToList();

            twins.ForEach(t => _server.Merge(_url, _token, t.Kept.Key, t.Twin.Key));

            return twins.Count == 0 ? null : MediaServerFixStep.Doing(MediaServerFixActions.Merged) with
            {
                Found = twins.Select(t => new ClearedEntry(t.Twin.Key, t.Twin.Name, ClearedKind.Twin)).ToList()
            };
        }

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

        // Every entry in the library that has one of the title's files, or had one that's gone. Whatever else is in a show's or
        // an artist's own folder is theirs too; a movie's folder can have another movie's file in it.
        private List<Entry> EntriesIn(PlexSection library, PlexPlaces places)
        {
            return _server.InFolder(_url, _token, library, _order.FolderName).Select(EntryOf).Where(e => e.Files.Count + e.Gone.Count > 0).ToList();

            Entry EntryOf(PlexEntry found)
            {
                var inside = found.Files.Where(f => places.Folders.Any(o => o.Contains(f.Path))).ToList();
                var files = inside.Where(f => !f.IsGone && (_order.Title.Type != ContentType.Movie || places.IsOneOfFiles(f))).ToList();
                var gone = inside.Where(f => f.IsGone).ToList();

                return new Entry(library, found.Item, files, gone, HoldsOthers: found.Files.Count > files.Count + gone.Count);
            }
        }

        private MediaServerFixStep Settled(MediaServerFixState state, string problem = null) => new(state, problem) { IsBusy = _server.IsBusy(_url, _token) };

        private static string Reason(List<string> bad) => bad.Count == 1 ? bad[0] : MediaServerText.AndMore(bad[0], bad.Count - 1);

        private static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

        // Files: the title's own ones there; Gone: ones it had that aren't on the disk any more.
        private sealed record Entry(PlexSection Library, PlexItem Item, IReadOnlyList<PlexFile> Files, IReadOnlyList<PlexFile> Gone, bool HoldsOthers)
        {
            public bool IsDead => Files.Count == 0;
        }
    }
}
