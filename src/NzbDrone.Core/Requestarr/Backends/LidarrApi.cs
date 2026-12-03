using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NzbDrone.Common.Http;
using Requestarr.Core.Music;

namespace Requestarr.Core.Backends
{
    public interface ILidarrApi : IBackendApi
    {
        // Every metadata profile, with the release kinds each allows.
        Task<List<MetadataProfileInfo>> GetMetadataProfilesAsync(BackendSettings settings);
    }

    // Lidarr's API (v1): artists are its library items, as series are Sonarr's. The plumbing is shared (ArrApiBase).
    public class LidarrApi : ArrApiBase, ILidarrApi
    {
        // Lidarr's webhook events that can change a request: grabbed, imported, upgraded, and a download or import that
        // failed. Lidarr has no "manual interaction required" event.
        private static readonly string[] Events = { "onGrab", "onReleaseImport", "onUpgrade", "onDownloadFailure", "onImportFailure" };

        public LidarrApi(IHttpClient httpClient)
            : base(httpClient)
        {
        }

        protected override string ApiVersion => "v1";

        protected override string ItemResource => "artist";

        protected override string QueueItemParameter => "artistId";

        protected override (string Key, object Value) QueueDetail => ("includeAlbum", true);

        protected override IReadOnlyCollection<string> WebhookEvents => Events;

        protected override string ExclusionParameter => "addImportListExclusion";

        protected override object SearchCommand(int itemId) => new { name = "ArtistSearch", artistId = itemId };

        public async Task<List<MetadataProfileInfo>> GetMetadataProfilesAsync(BackendSettings settings)
        {
            var profiles = await GetAsync<List<JObject>>(settings, "metadataprofile") ?? new List<JObject>();

            return profiles.Select(p => new MetadataProfileInfo(
                (int)p["id"],
                (string)p["name"],
                Allowed(p["primaryAlbumTypes"], "albumType"),
                Allowed(p["secondaryAlbumTypes"], "albumType"),
                Allowed(p["releaseStatuses"], "releaseStatus"))).ToList();
        }

        protected override LibraryTitle LibraryTitleOf(JObject artist) =>
            new((int)artist["id"], (string)artist["artistName"], null, null, null, (int?)artist["statistics"]?["trackFileCount"] is > 0, new List<int>(), new List<int>(), PosterOf(artist))
            {
                MusicBrainzId = Text(artist["foreignArtistId"])
            };

        protected override MediaLookupResult ItemOf(JObject item) => Map(item);

        // The names of a profile's allowed entries: each entry holds the kind under its key and whether it's allowed.
        private static List<string> Allowed(JToken entries, string key) =>
            entries?.Where(e => (bool?)e["allowed"] == true).Select(e => (string)e[key]?["name"]).Where(n => !string.IsNullOrWhiteSpace(n)).ToList() ?? new List<string>();

        private static MediaLookupResult Map(JObject json)
        {
            var id = (int?)json["id"];

            return new MediaLookupResult
            {
                Title = (string)json["artistName"],
                Overview = (string)json["overview"],

                // Lidarr's own page for an artist is /artist/{its MusicBrainz ID}.
                TitleSlug = Text(json["foreignArtistId"]),
                MusicBrainzId = Text(json["foreignArtistId"]),
                PosterUrl = PosterOf(json),
                LibraryId = id is > 0 ? id : null,
                HasFile = (int?)json["statistics"]?["trackFileCount"] is > 0,
                Genres = Genres(json),
                Status = Text(json["status"]),
                Raw = json.ToString(Newtonsoft.Json.Formatting.None)
            };
        }
    }
}
