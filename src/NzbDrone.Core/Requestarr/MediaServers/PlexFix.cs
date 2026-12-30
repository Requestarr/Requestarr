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
        private readonly PlexOthers _others;

        // How many of the title's files Plex shows, under whichever entry.
        private int _live;

        // Site: whose IDs Plex names this kind of title by.
        public PlexFix(IPlexServerApi server, string url, string token, MediaServerFixOrder order, string site)
        {
            _server = server;
            _url = url;
            _token = token;
            _order = order;
            _site = site;
            _others = new PlexOthers(server, url, token, order, site);
        }

        // What Plex shows for the title now, with nothing asked of it. Null when nothing tells which of two folders is its own.
        public MediaServerLook Look(IReadOnlyList<PlexSection> libraries)
        {
            var places = PlacesIn(libraries);

            if (places.Unclear != null)
            {
                return null;
            }

            var entries = EntriesAt(places).Where(e => !e.IsDead).ToList();
            var shown = FilesOf(entries);
            _live = shown.Count;

            if (entries.Find(IsWrong) is { } wrong)
            {
                var under = entries.Where(e => IsWrong(e) && e.Item.Name == wrong.Item.Name).SelectMany(e => e.Files).Select(f => InTitle(f.Path, places)).ToList();
                return new MediaServerLook(ShownState.AsAnother, wrong.Item.IsUnmatched ? null : wrong.Item.Name) { Files = under };
            }

            if (entries.Count == 0)
            {
                return new MediaServerLook(ShownState.Missing);
            }

            var missing = places.Gone.Concat(places.Files.Where(f => !shown.Contains(f)).Select(f => InTitle(f, places))).ToList();

            if (missing.Count > 0)
            {
                return new MediaServerLook(ShownState.SomeMissing, Missing: missing.Count) { Files = missing };
            }

            var others = OthersUnder(entries, places).SelectMany(h => h.Others).ToList();

            return others.Count == 0 ? new MediaServerLook(ShownState.Right) : new MediaServerLook(ShownState.HoldsAnothers, others[0].Owner.Name) { Files = others.SelectMany(o => o.Files).ToList() };
        }

        public MediaServerFixStep Step(IReadOnlyList<PlexSection> libraries)
        {
            var places = PlacesIn(libraries);

            if (places.Folders.Count == 0)
            {
                return Settled(MediaServerFixState.NotShown, MediaServerText.FolderNotThere(PlexText.Name, _order.FolderName));
            }

            if (places.Unclear != null)
            {
                return Settled(MediaServerFixState.NotShown, MediaServerText.TwoFolders(PlexText.Name, NameOf(places.Unclear), _order.FolderName));
            }

            // The disk may only be away.
            if (places.Files.Count == 0)
            {
                return Settled(MediaServerFixState.BadFile, Reason(places.Gone.Select(f => MediaServerText.FileGone(PlexText.Name, NameOf(f))).ToList()));
            }

            var there = EntriesAt(places);
            var entries = there.Where(e => e.Files.Count + e.Gone.Count > 0).ToList();
            _live = FilesOf(entries).Count;

            if (_order.IsOnlyScanned && _order.Has(MediaServerFixActions.Scanned))
            {
                var late = NotTaken(places, FilesOf(entries)).ToList();

                return late.Count == 0 ? Settled(MediaServerFixState.Right) : Settled(MediaServerFixState.BadFile, Reason(late));
            }

            if (_order.Has(MediaServerFixActions.Scanned))
            {
                return Settle(places, entries) with { Left = entries.Where(IsWrong).Select(e => e.Item.Name).ToList() };
            }

            foreach (var (library, folder) in places.SafeToScan(there.SelectMany(e => e.Files.Concat(e.Others)).Where(f => !f.IsGone).Select(f => f.Path).ToList()))
            {
                _server.Scan(_url, _token, library.Key, folder);
            }

            // Named now: the scan itself can take one away.
            return MediaServerFixStep.Doing(MediaServerFixActions.Scanned) with { Found = Cleared(entries.Where(IsWrong)) };
        }

        private PlexPlaces PlacesIn(IReadOnlyList<PlexSection> libraries) => new(folder => _server.Browse(_url, _token, folder), _order, libraries);

        private List<Entry> EntriesAt(PlexPlaces places) => places.Folders.Select(f => f.Library).Distinct().SelectMany(l => EntriesIn(l, places)).ToList();

        private static HashSet<string> FilesOf(IEnumerable<Entry> entries) => entries.SelectMany(e => e.Files).Select(f => f.Path).ToHashSet(SamePath.Comparer);

        private static IEnumerable<string> NotTaken(PlexPlaces places, HashSet<string> shown) =>
            places.Files.Where(f => !shown.Contains(f)).Select(f => MediaServerText.FileNotTaken(PlexText.Name, NameOf(f)));

        private MediaServerFixStep Settle(PlexPlaces places, List<Entry> entries)
        {
            var shown = FilesOf(entries);
            var hasAny = places.Files.Any(shown.Contains);

            // Gone from the disk, or Plex won't take them.
            var bad = places.Gone.Select(f => MediaServerText.FileGone(PlexText.Name, NameOf(f)))
                .Concat(NotTaken(places, shown)).ToList();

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
            var unsure = wrong.Where(e => !_order.Has(MediaServerFixActions.Matched) && !MayChange(e, places)).ToList();
            var right = entries.Where(e => !e.IsDead).Except(wrong).ToList();

            if (Match(wrong.Except(unsure).Where(e => IsOursToMatch(e, places)).ToList(), id) is { } matching)
            {
                return matching with { Found = Cleared(wrong) };
            }

            if (unsure.Count > 0)
            {
                return Settled(MediaServerFixState.NotShown, MediaServerText.FilesUnsure(unsure[0].Item.Name));
            }

            if (_others.GiveBack(OthersUnder(right, places)) is { } givingBack)
            {
                return givingBack;
            }

            if (Merge(right, places) is { } merging)
            {
                return merging;
            }

            if (right.Count > 0 && !_order.Has(MediaServerFixActions.Refreshed))
            {
                return Refresh(right, places);
            }

            var stillWrong = wrong.Where(e => !e.IsDead).ToList();

            if (stillWrong.Count > 0)
            {
                return Settled(MediaServerFixState.NotShown, Reason(stillWrong.Select(e => WhyWrong(e, id, places)).Concat(bad).ToList()));
            }

            bad.AddRange(entries.SelectMany(e => e.Files).Where(f => places.IsOneOfFiles(f) && !f.IsReadable).Select(f => f.Path).Distinct().Select(f => MediaServerText.FileUnreadable(PlexText.Name, NameOf(f))));

            if (bad.Count == 0)
            {
                // A dead entry left over doesn't keep the title from being right; the admins hear of it.
                var dead = wrong.Concat(entries.Where(e => e.IsDead && !e.HoldsOthers)).FirstOrDefault();
                return Settled(MediaServerFixState.Right, dead == null ? null : MediaServerText.LeftOver(PlexText.Name, dead.Item.Name));
            }

            return Settled(bad.Count < _order.Files.Count ? MediaServerFixState.SomeBad : MediaServerFixState.BadFile, Reason(bad));
        }

        private IReadOnlyList<OthersHeld> OthersUnder(IEnumerable<Entry> right, PlexPlaces places) => _others.Under(right.Select(e => (e.Library, e.Item)), places.Folders);

        // The show or artist, and the one episode or track that was picked.
        private MediaServerFixStep Refresh(List<Entry> right, PlexPlaces places)
        {
            var pieces = _order.IsOnePiece ? right.SelectMany(e => e.Files).Where(places.IsOneOfFiles).Select(f => f.Key) : Array.Empty<string>();

            foreach (var key in right.Select(e => e.Item.Key).Concat(pieces).Distinct())
            {
                _server.Refresh(_url, _token, key);
            }

            return MediaServerFixStep.Doing(MediaServerFixActions.Refreshed);
        }

        // A dead entry has no files to be wrong about, and one without details says no other title.
        private bool MayChange(Entry entry, PlexPlaces places) =>
            entry.IsDead || entry.Item.IsUnmatched || !IsOursToMatch(entry, places) ||
            _order.MayChange(entry.Item.TitleOf(_order.Title.Type), entry.Files.Select(f => InTitle(f.Path, places)).ToList());

        // As the app names it: from the title's own folder down.
        private string InTitle(string path, PlexPlaces places) => $"{_order.FolderName}{SamePath.Below(path, places.Folders.First(f => f.Contains(path)).Path)}";

        // One that keeps files of its own, and has only gone ones of this title's, is that title's own business. So is another
        // artist some of the albums are under, unless somebody says it's wrong.
        private bool IsWrong(Entry entry) =>
            entry.Library.HasInformation && entry.Item.IsWrongFor(_order.Title) && !(entry.IsDead && entry.HoldsOthers) && !(_order.IsUnasked && IsAnotherArtists(entry));

        // Nothing of another title's: its folder can be named the same. A gone file that's back on the disk isn't gone.
        private bool IsOursToMatch(Entry entry, PlexPlaces places) =>
            entry.Files.Concat(entry.Gone).All(f => places.IsSurelyOurs(f.Path)) &&
            !IsAnotherArtists(entry) &&
            !(entry.IsDead && entry.Gone.Any(f => places.IsOnDisk(f.Path)));

        // Plex goes by who an album says it's from: one made with others is rightly theirs, whichever folder it's in. Only an
        // entry with everything the artist has, or by the artist's own name, is surely this one's.
        private bool IsAnotherArtists(Entry entry) =>
            _order.Title.Type == ContentType.Music &&
            (entry.HoldsOthers || !(entry.IsDead || entry.Files.Count == _live || (entry.Item.IsUnmatched && entry.Item.Title == _order.Title.Title)));

        // An entry without details, or by the title's own name, has no name that says which it was.
        private List<ClearedEntry> Cleared(IEnumerable<Entry> wrong) => wrong
            .Where(e => !e.Item.IsUnmatched && e.Item.Name != Titles.WithYear(_order.Title.Title, _order.Title.Year))
            .Select(e => !e.HoldsOthers ? new ClearedEntry(e.Item.Name, ClearedKind.Wrong) : new ClearedEntry(e.Item.Name, ClearedKind.Shared)
            {
                Library = e.Library.Key,
                Guid = e.Item.Guid,
                Edition = e.Item.Edition,
                Files = e.Others.Select(f => f.Path).ToList()
            }).ToList();

        // The title itself, there more than once: everything goes under the entry with the most of its files. And what a split
        // took apart of another title's is put together again.
        private MediaServerFixStep Merge(List<Entry> right, PlexPlaces places)
        {
            if (_order.Has(MediaServerFixActions.Merged))
            {
                return null;
            }

            var twins = right.Where(e => !string.IsNullOrEmpty(e.Item.Guid)).OrderByDescending(e => e.Files.Count).DistinctBy(e => (e.Library.Key, e.Item.Guid, e.Item.Edition))
                .SelectMany(e => _server.WithGuid(_url, _token, e.Library, e.Item.Guid).Where(e.Item.IsTwinOf).Select(twin => (Kept: e.Item, Twin: twin)))
                .Where(t => !HoldsAnothers(t.Twin, places)).ToList();
            var apart = _order.Has(MediaServerFixActions.Split) ? _order.Found.Where(f => !string.IsNullOrEmpty(f.Guid)).SelectMany(f => PartsOf(f, places)).ToList() : new();

            twins.Concat(apart).ToList().ForEach(t => _server.Merge(_url, _token, t.Kept.Key, t.Twin.Key));

            if (twins.Count + apart.Count == 0)
            {
                return null;
            }

            // Split apart to give another title's files back, it wasn't there twice before.
            var found = _order.Has(MediaServerFixActions.Parted) ? new() : twins.Select(t => new ClearedEntry(t.Twin.Name, ClearedKind.Twin)).ToList();

            return MediaServerFixStep.Doing(MediaServerFixActions.Merged) with { Found = found };
        }

        // Another title Plex wrongly shows as this one isn't this one there twice.
        private bool HoldsAnothers(PlexItem twin, PlexPlaces places) =>
            _server.Files(_url, _token, twin).Any(f => !f.IsGone && !places.Folders.Any(o => o.Contains(f.Path)) && _order.OwnerOf(f.Path) is { IsPlain: true });

        // The entries that have nothing but the files it kept.
        private IEnumerable<(PlexItem Kept, PlexItem Twin)> PartsOf(ClearedEntry shared, PlexPlaces places)
        {
            var library = places.Folders.First(f => f.Library.Key == shared.Library).Library;
            var parts = _server.WithGuid(_url, _token, library, shared.Guid).Where(i => i.Edition == shared.Edition)
                .Select(i => (Item: i, Files: _server.Files(_url, _token, i)))
                .Where(p => p.Files.Count > 0 && p.Files.All(f => shared.Files.Contains(f.Path)))
                .OrderByDescending(p => p.Files.Count).Select(p => p.Item).ToList();

            return parts.Skip(1).Select(p => (parts[0], p));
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
                return PlexText.UnsureFolder(places.Folders.First(f => f.Contains(file.Path)).Native, entry.Item.Title);
            }

            return entry.HoldsOthers || _order.Has(MediaServerFixActions.Matched) ? PlexText.StillAnother(entry.Item.Title) : PlexText.UnknownId(id);
        }

        // Every entry in the library that has something from the title's folder, or had. Whatever else is in a show's or
        // an artist's own folder is theirs too; a movie's folder can have another movie's file in it.
        private List<Entry> EntriesIn(PlexSection library, PlexPlaces places)
        {
            return _server.InFolder(_url, _token, library, _order.FolderName).Select(EntryOf).ToList();

            Entry EntryOf(PlexEntry found)
            {
                var inside = found.Files.Where(f => places.Folders.Any(o => o.Contains(f.Path))).ToList();
                var files = inside.Where(f => !f.IsGone && (_order.Title.Type != ContentType.Movie || places.IsOneOfFiles(f))).ToList();
                var gone = inside.Where(f => f.IsGone).ToList();

                return new Entry(library, found.Item, files, gone, found.Files.Except(files).Except(gone).ToList());
            }
        }

        private MediaServerFixStep Settled(MediaServerFixState state, string problem = null) => new(state, problem) { IsBusy = _server.IsBusy(_url, _token) };

        private static string Reason(List<string> bad) => bad.Count == 1 ? bad[0] : MediaServerText.AndMore(bad[0], bad.Count - 1);

        private static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

        // Files: the title's own ones there; Gone: ones it had that aren't on the disk any more; Others: not the title's.
        private sealed record Entry(PlexSection Library, PlexItem Item, IReadOnlyList<PlexFile> Files, IReadOnlyList<PlexFile> Gone, IReadOnlyList<PlexFile> Others)
        {
            public bool IsDead => Files.Count == 0;
            public bool HoldsOthers => Others.Count > 0;
        }
    }
}
