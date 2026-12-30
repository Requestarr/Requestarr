using System;
using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // Another title's files under a title's own entry on Plex, which plays them as this one's: the entry is split, and each
    // part that isn't the title's is matched to the title it's of. The two stay two.
    public class PlexOthers
    {
        private readonly IPlexServerApi _server;
        private readonly string _url;
        private readonly string _token;
        private readonly MediaServerFixOrder _order;
        private readonly string _site;

        public PlexOthers(IPlexServerApi server, string url, string token, MediaServerFixOrder order, string site)
        {
            _server = server;
            _url = url;
            _token = token;
            _order = order;
            _site = site;
        }

        // What the title's own entries have of others, the parts a split left of them too.
        public IReadOnlyList<OthersHeld> Under(IEnumerable<(PlexSection Library, PlexItem Item)> own, IReadOnlyList<PlexFolder> folders) =>
            own.DistinctBy(e => (e.Library.Key, string.IsNullOrEmpty(e.Item.Guid) ? e.Item.Key : e.Item.Guid, e.Item.Edition))
                .SelectMany(PartsOf).Select(part => HeldBy(part, folders)).Where(IsAnyonesBusiness).ToList();

        private IEnumerable<PlexItem> PartsOf((PlexSection Library, PlexItem Item) entry) => string.IsNullOrEmpty(entry.Item.Guid)
            ? new[] { entry.Item }
            : _server.WithGuid(_url, _token, entry.Library, entry.Item.Guid).Where(i => i.Edition == entry.Item.Edition);

        private OthersHeld HeldBy(PlexItem part, IReadOnlyList<PlexFolder> folders)
        {
            var there = _server.Files(_url, _token, part).Where(f => !f.IsGone).Select(f => f.Path).ToList();
            var others = there.Where(f => !folders.Any(o => o.Contains(f))).Select(f => (File: f, Owner: _order.OwnerOf(f))).Where(f => f.Owner != null)
                .GroupBy(f => f.Owner.Name, f => f).Select(g => new OwnersFiles(g.First().Owner, g.Select(f => f.File).ToList())).ToList();

            return new OthersHeld(part, others, others.Count == 1 && others[0].Files.Count == there.Count);
        }

        // Plex goes by who an album says it's from: one made with others is rightly theirs, whichever folder it's in. Only one
        // that's surely the other artist's is in the wrong place.
        private bool IsAnyonesBusiness(OthersHeld held) => held.Others.Count > 0 && (_order.Title.Type != ContentType.Music || held.Others.Any(IsTheirs));

        private bool IsTheirs(OwnersFiles others) => _order.MayGiveBack(others.Owner, others.Files);

        // The next thing that gives them back; null when there's nothing to do about them.
        public MediaServerFixStep GiveBack(IReadOnlyList<OthersHeld> held)
        {
            if (held.Count == 0)
            {
                return null;
            }

            // Plex can't split an artist, and what isn't sure is never changed.
            if (_order.Title.Type == ContentType.Music || held.SelectMany(h => h.Others).Any(o => !IsTheirs(o)))
            {
                return _order.IsUnasked ? null : NotDone(MediaServerText.HasOthers(PlexText.Name, held[0].Others[0].Owner.Name));
            }

            var mixed = held.Where(h => !h.IsOneOwners).ToList();

            if (mixed.Count > 0 && !_order.Has(MediaServerFixActions.Parted))
            {
                mixed.ForEach(h => _server.Split(_url, _token, h.Part.Key));
                return Doing(MediaServerFixActions.Parted, held);
            }

            if (mixed.Count > 0 || _order.Has(MediaServerFixActions.Sent))
            {
                return NotDone(MediaServerText.KeepsOthers(PlexText.Name, held[0].Others[0].Owner.Name));
            }

            return Send(held);
        }

        private MediaServerFixStep Send(IReadOnlyList<OthersHeld> held)
        {
            foreach (var (part, others, _) in held)
            {
                var owner = others[0].Owner;

                if (owner.Title.Ids.FirstOrDefault(i => i.StartsWith(_site, StringComparison.Ordinal)) is not { } id || !_server.MatchTo(_url, _token, part.Key, id.Replace("://", "-")))
                {
                    return NotDone(MediaServerText.KeepsOthers(PlexText.Name, owner.Name));
                }
            }

            return Doing(MediaServerFixActions.Sent, held);
        }

        private static MediaServerFixStep Doing(MediaServerFixActions action, IReadOnlyList<OthersHeld> held) => MediaServerFixStep.Doing(action) with
        {
            Found = held.SelectMany(h => h.Others).GroupBy(o => o.Owner.Name)
                .Select(g => new ClearedEntry(g.Key, ClearedKind.Returned) { Files = g.SelectMany(o => o.Files).ToList() }).ToList()
        };

        private MediaServerFixStep NotDone(string why) => new(MediaServerFixState.NotShown, why) { IsBusy = _server.IsBusy(_url, _token) };
    }

    public sealed record OwnersFiles(FileOwner Owner, IReadOnlyList<string> Files);

    // An entry with the files of others it has. IsOneOwners: nothing else is in it.
    public sealed record OthersHeld(PlexItem Part, IReadOnlyList<OwnersFiles> Others, bool IsOneOwners);
}
