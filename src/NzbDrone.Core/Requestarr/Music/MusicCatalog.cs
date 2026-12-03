using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Backends;

namespace Requestarr.Core.Music
{
    // What a music request is made from: an artist's albums, in the order the album picker lists them, and the server's
    // default kinds (the metadata profile chosen on the Lidarr's connection). Discographies are read from the metadata server
    // Lidarr uses and kept for a while, so paging through the picker doesn't ask again on every click.
    public interface IMusicCatalog
    {
        // The artist's albums grouped by kind (the default kinds first), oldest first within a kind. The picker's choices
        // are positions in this list.
        Task<IReadOnlyList<MusicAlbum>> AlbumsAsync(BackendInstance instance, string musicBrainzId);

        // The kinds members get without approval.
        Task<MetadataProfileInfo> DefaultKindsAsync(BackendInstance instance);
    }

    public class MusicCatalog : IMusicCatalog
    {
        private static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(30);

        private readonly ILidarrApi _lidarr;
        private readonly ConcurrentDictionary<string, (DateTime Read, IReadOnlyList<MusicAlbum> Albums)> _albums = new();

        public MusicCatalog(ILidarrApi lidarr)
        {
            _lidarr = lidarr;
        }

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        public async Task<IReadOnlyList<MusicAlbum>> AlbumsAsync(BackendInstance instance, string musicBrainzId)
        {
            var key = $"{instance.Id}:{musicBrainzId}";

            if (_albums.TryGetValue(key, out var kept) && Clock() - kept.Read < KeepFor)
            {
                return kept.Albums;
            }

            var profile = await DefaultKindsAsync(instance);
            var albums = Ordered(await _lidarr.GetDiscographyAsync(instance.Config, musicBrainzId), profile);
            _albums[key] = (Clock(), albums);

            return albums;
        }

        public async Task<MetadataProfileInfo> DefaultKindsAsync(BackendInstance instance) =>
            BackendService.ResolveMetadataProfile(await _lidarr.GetMetadataProfilesAsync(instance.Config), instance.Config.MetadataProfile)
            ?? throw new BackendException($"its metadata profile '{instance.Config.MetadataProfile}' isn't there any more");

        // A number for the album list as the picker shows it (its albums in order): picks are positions in it, so a list
        // that changed since they were made, even to one as long, has another stamp. FNV-1a, kept to 24 bits.
        public static int Stamp(IReadOnlyList<MusicAlbum> albums)
        {
            const uint Offset = 2166136261;
            const uint Prime = 16777619;
            const uint Bits24 = 0xFFFFFF;
            var hash = Offset;

            foreach (var c in string.Join(",", albums.Select(a => a.ForeignId)))
            {
                hash = unchecked((hash ^ c) * Prime);
            }

            return (int)(hash & Bits24);
        }

        // Grouped by kind, the default kinds first and then the kinds with the most albums, oldest first within each.
        public static IReadOnlyList<MusicAlbum> Ordered(IEnumerable<MusicAlbum> albums, MetadataProfileInfo profile)
        {
            var all = albums.GroupBy(a => a.ForeignId).Select(g => g.First()).ToList();
            var kinds = Kinds(all, profile);

            return all
                .OrderBy(a => kinds.IndexOf(ReleaseKinds.KindOf(a)))
                .ThenBy(a => a.Released ?? DateTime.MaxValue)
                .ThenBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(a => a.ForeignId, StringComparer.Ordinal)
                .ToList();
        }

        // The kinds the albums have, in the picker's order: those the default lets in first, then by how many albums.
        public static List<string> Kinds(IEnumerable<MusicAlbum> albums, MetadataProfileInfo profile) =>
            albums.GroupBy(ReleaseKinds.KindOf)
                .OrderByDescending(g => g.Any(a => ReleaseKinds.Allows(profile, a)))
                .ThenByDescending(g => g.Count())
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.Key)
                .ToList();
    }
}
