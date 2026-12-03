using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Backends;
using Requestarr.Core.Requests;

namespace Requestarr.Core.Music
{
    public interface IMusicSender
    {
        // Sends a music request to Lidarr; the artist's ID there.
        Task<int> SendAsync(Request request, BackendInstance instance, MediaLookupResult item, int qualityId, string root);
    }

    // Puts a music request into Lidarr, changing as little as it can. A new artist goes in with the albums asked for (or
    // all of them and new releases); an artist Lidarr has gets those albums monitored and searched for. Albums of a kind
    // the artist's metadata profile leaves out (a live album under Standard) need the profile to let that kind in, so the
    // artist moves to a copy of its profile with only those kinds added (one Lidarr has already, or a new one), and every
    // album that brings in, except those asked for, is left unmonitored.
    public class MusicSender : IMusicSender
    {
        private readonly ILidarrApi _lidarr;
        private readonly IMusicCatalog _catalog;

        public MusicSender(ILidarrApi lidarr, IMusicCatalog catalog)
        {
            _lidarr = lidarr;
            _catalog = catalog;
        }

        public async Task<int> SendAsync(Request request, BackendInstance instance, MediaLookupResult item, int qualityId, string root)
        {
            var asked = request.AllSeasons ? new List<string>() : request.Albums.Select(a => a.ForeignId).ToList();

            // An artist Lidarr has starts from its own metadata profile; a new one from the server's default kinds.
            var profileId = item.LibraryId.HasValue && item.MetadataProfileId is { } own ? own : (await _catalog.DefaultKindsAsync(instance)).Id;
            var widened = await ProfileForAsync(instance, item, profileId, asked);

            if (item.LibraryId is not { } artistId)
            {
                return await _lidarr.AddArtistAsync(instance.Config, item, new ArtistOptions(qualityId, widened ?? profileId, root, request.AllSeasons, asked));
            }

            var before = await _lidarr.GetAlbumsAsync(instance.Config, artistId);
            var albums = before;

            if (widened.HasValue)
            {
                await _lidarr.SetArtistProfilesAsync(instance.Config, artistId, null, widened);
                await _lidarr.RefreshArtistAsync(instance.Config, artistId);
                albums = await _lidarr.GetAlbumsAsync(instance.Config, artistId);

                // Every album asked for is in Lidarr's list now, or nothing is monitored: the request fails with a reason.
                if (asked.Except(albums.Select(a => a.ForeignId), StringComparer.OrdinalIgnoreCase).Any())
                {
                    throw new BackendException("Lidarr hasn't listed every album asked for yet; try again in a minute");
                }

                var known = before.Select(a => a.Id).ToHashSet();
                var brought = albums.Where(a => !known.Contains(a.Id) && a.Monitored && !asked.Contains(a.ForeignId)).Select(a => a.Id).ToList();

                if (brought.Count > 0)
                {
                    await _lidarr.UnmonitorAlbumsAsync(instance.Config, brought);
                }
            }

            var wanted = request.AllSeasons ? albums : albums.Where(a => asked.Contains(a.ForeignId)).ToList();
            await _lidarr.MonitorAlbumsAsync(instance.Config, artistId, wanted.Select(a => a.Id).ToList(), request.AllSeasons);

            return artistId;
        }

        // The metadata profile the albums asked for need, when the artist's leaves some out: null when it takes them all.
        private async Task<int?> ProfileForAsync(BackendInstance instance, MediaLookupResult item, int profileId, IReadOnlyCollection<string> asked)
        {
            if (asked.Count == 0)
            {
                return null;
            }

            var profiles = await _lidarr.GetMetadataProfilesAsync(instance.Config);
            var profile = profiles.FirstOrDefault(p => p.Id == profileId);
            var albums = (await _catalog.AlbumsAsync(instance, item.MusicBrainzId)).Where(a => asked.Contains(a.ForeignId)).ToList();
            var missing = profile == null ? null : ReleaseKinds.Missing(profile, albums);

            if (missing == null || missing.IsEmpty)
            {
                return null;
            }

            var wanted = ReleaseKinds.Widen(profile, missing);

            return profiles.FirstOrDefault(p => ReleaseKinds.Same(p, wanted))?.Id
                ?? await _lidarr.WidenMetadataProfileAsync(instance.Config, profileId, Unique(wanted.Name, profiles), missing);
        }

        // Lidarr refuses a second profile by a name it has.
        private static string Unique(string name, IReadOnlyCollection<MetadataProfileInfo> profiles)
        {
            var taken = profiles.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var unique = name;

            for (var n = 2; taken.Contains(unique); n++)
            {
                unique = $"{name} ({n})";
            }

            return unique;
        }
    }
}
