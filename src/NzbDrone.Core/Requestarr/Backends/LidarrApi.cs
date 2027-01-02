using System;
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

        // One artist by its MusicBrainz ID, with its library ID and profiles when Lidarr has it; null when MusicBrainz
        // doesn't know it.
        Task<MediaLookupResult> LookupArtistAsync(BackendSettings settings, string musicBrainzId);

        // Every release of the artist MusicBrainz knows, whatever its kind, from the metadata server Lidarr uses: an
        // artist's album list in Lidarr holds only the kinds its metadata profile lets in.
        Task<List<MusicAlbum>> GetDiscographyAsync(BackendSettings settings, string musicBrainzId);

        // The artist's picture where Lidarr gets it from. For an artist in its library it only says where its own copy is, on
        // its disk.
        Task<string> GetPictureAsync(BackendSettings settings, string musicBrainzId);

        // The albums of an artist in the library, as Lidarr has them.
        Task<List<LibraryAlbum>> GetAlbumsAsync(BackendSettings settings, int artistId);

        // Adds the artist, monitored, with every album its metadata profile lets in and new ones as they're released
        // (allAlbums), or only the albums named (MusicBrainz IDs), then searches for them. Returns its library ID.
        Task<int> AddArtistAsync(BackendSettings settings, MediaLookupResult artist, ArtistOptions options);

        // The artist monitored, the albums monitored (Lidarr's IDs), and a search for them; with newReleases, the artist's
        // new releases monitored too.
        Task MonitorAlbumsAsync(BackendSettings settings, int artistId, IReadOnlyCollection<int> albumIds, bool newReleases);

        Task UnmonitorAlbumsAsync(BackendSettings settings, IReadOnlyCollection<int> albumIds);

        Task SearchAlbumsAsync(BackendSettings settings, IReadOnlyCollection<int> albumIds);

        // Its quality profiles, ranked so a switch can be told higher or lower (MusicQuality).
        Task<List<QualityRank>> GetQualityRanksAsync(BackendSettings settings);

        // A copy of a metadata profile that lets these kinds in too, under the name given; returns its ID.
        Task<int> WidenMetadataProfileAsync(BackendSettings settings, int profileId, string name, ReleaseKindSet kinds);

        // The artist's quality and metadata profiles; a null one is left as it is.
        Task SetArtistProfilesAsync(BackendSettings settings, int artistId, int? qualityProfileId, int? metadataProfileId);

        // Reads the artist's album list again from the metadata server, and waits for Lidarr to finish.
        Task RefreshArtistAsync(BackendSettings settings, int artistId);

        // Deletes every track file Lidarr has of the artist, freeing their space.
        Task DeleteTrackFilesAsync(BackendSettings settings, int artistId);

        // A removal of some albums (MusicBrainz IDs): unmonitored, and their track files deleted. The artist and its other
        // albums stay, as a show does when some of its seasons go.
        Task DeleteAlbumsAsync(BackendSettings settings, int artistId, IReadOnlyCollection<string> albums);

        // An album's tracks, in order, each with its file when it has one.
        Task<List<TrackInfo>> GetTracksAsync(BackendSettings settings, int albumId);

        // An album's history, newest first (each event's EpisodeId is the track's ID, 0 for the album's grab).
        Task<List<EpisodeHistoryEvent>> GetAlbumHistoryAsync(BackendSettings settings, int artistId, int albumId);

        // Deletes these track files; the tracks stay.
        Task DeleteTrackFilesAsync(BackendSettings settings, IReadOnlyCollection<int> trackFileIds);

        // Asks Lidarr to search for the album now: the search command's ID.
        Task<int> SearchAlbumAsync(BackendSettings settings, int albumId);
    }

    // A track of an album in Lidarr: its ID there, number on the album, title, and file when it has one.
    public record TrackInfo(int Id, int Number, string Title, int? TrackFileId);

    // How an artist goes into Lidarr: its profiles and folder, and every album or only the ones named (MusicBrainz IDs).
    public record ArtistOptions(int QualityProfileId, int MetadataProfileId, string RootFolder, bool AllAlbums, IReadOnlyCollection<string> Albums);

    // An album of an artist in Lidarr: its ID there, MusicBrainz ID, title, whether it's monitored, and its tracks with a
    // file out of all its tracks.
    public record LibraryAlbum(int Id, string ForeignId, bool Monitored, int TrackFiles, int Tracks)
    {
        public bool Complete => Tracks > 0 && TrackFiles >= Tracks;

        public string Title { get; init; }
        public int? Year { get; init; }

        public string Label => Year.HasValue ? $"{Title} ({Year})" : Title;
    }

    // Lidarr's API (v1): artists are its library items, as series are Sonarr's. The plumbing is shared (ArrApiBase).
    public class LidarrApi : ArrApiBase, ILidarrApi
    {
        // Lidarr's own metadata server, used when its settings name no other.
        private const string DefaultMetadataSource = "https://api.lidarr.audio/api/v0.4/";

        // A refresh of one artist takes seconds; past this, its albums are read as they are.
        private const int RefreshTries = 30;
        private const int RefreshWaitMilliseconds = 1000;

        // Lidarr's webhook events that can change a request: grabbed, imported, upgraded, and a download or import that
        // failed; and an artist deleted, which goes from the title lists. Lidarr has no "manual interaction required" event.
        private static readonly string[] Events = { "onGrab", "onReleaseImport", "onUpgrade", "onDownloadFailure", "onImportFailure", "onArtistDelete" };

        private readonly IHttpClient _http;

        public LidarrApi(IHttpClient httpClient)
            : base(httpClient)
        {
            _http = httpClient;
        }

        protected override string ApiVersion => "v1";

        protected override string ItemResource => "artist";

        protected override string FileResource => "trackfile";

        protected override string QueueItemParameter => "artistId";

        protected override (string Key, object Value) QueueDetail => ("includeAlbum", true);

        protected override string PartKey => "albumId";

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

        public override async Task<List<MediaLookupResult>> LookupAsync(BackendSettings settings, string term)
        {
            var results = await GetAsync<List<JObject>>(settings, "artist/lookup", ("term", term));
            return (results ?? new List<JObject>()).Select(ItemOf).ToList();
        }

        public async Task<MediaLookupResult> LookupArtistAsync(BackendSettings settings, string musicBrainzId)
        {
            var artist = (await LookupAsync(settings, $"lidarr:{musicBrainzId}")).FirstOrDefault(a => string.Equals(a.MusicBrainzId, musicBrainzId, StringComparison.OrdinalIgnoreCase));

            // Lidarr's lookup gives no profiles: an artist in the library has its own there.
            if (artist?.LibraryId is { } id)
            {
                var owned = await GetAsync<JObject>(settings, $"artist/{id}");
                artist.QualityProfileId = (int?)owned?["qualityProfileId"];
                artist.MetadataProfileId = (int?)owned?["metadataProfileId"];
            }

            return artist;
        }

        public async Task<List<MusicAlbum>> GetDiscographyAsync(BackendSettings settings, string musicBrainzId)
        {
            var albums = (await ArtistAtSourceAsync(settings, musicBrainzId))["Albums"]?.OfType<JObject>() ?? Enumerable.Empty<JObject>();

            return albums.Select(a => new MusicAlbum(
                    Text(a["Id"]),
                    Text(a["Title"]),
                    Date(a["ReleaseDate"]),
                    Text(a["Type"]),
                    Names(a["SecondaryTypes"]),
                    Names(a["ReleaseStatuses"])))
                .Where(a => a.ForeignId != null && a.Title != null)
                .ToList();
        }

        public async Task<string> GetPictureAsync(BackendSettings settings, string musicBrainzId)
        {
            var images = (await ArtistAtSourceAsync(settings, musicBrainzId))["images"]?.OfType<JObject>() ?? Enumerable.Empty<JObject>();

            return Text(images.FirstOrDefault(i => Text(i["CoverType"]) == "Poster")?["Url"]);
        }

        // As the metadata server Lidarr uses has it.
        private async Task<JObject> ArtistAtSourceAsync(BackendSettings settings, string musicBrainzId)
        {
            var source = Text((await GetAsync<JObject>(settings, "config/metadataProvider"))?["metadataSource"]);
            var root = string.IsNullOrWhiteSpace(source) ? DefaultMetadataSource : source.TrimEnd('/') + "/";
            var url = $"{root}artist/{musicBrainzId}";

            try
            {
                var response = await _http.GetAsync(new HttpRequestBuilder(url).Accept(HttpAccept.Json).Build());

                return JObject.Parse(response.Content);
            }
            catch (Exception ex) when (ex is HttpException or Newtonsoft.Json.JsonException or System.Net.WebException or System.Net.Http.HttpRequestException)
            {
                throw new BackendException($"{url}: {ex.Message}", ex);
            }
        }

        public async Task<List<LibraryAlbum>> GetAlbumsAsync(BackendSettings settings, int artistId)
        {
            var albums = await GetAsync<List<JObject>>(settings, "album", ("artistId", artistId)) ?? new List<JObject>();

            return albums.Select(a => new LibraryAlbum(
                    (int)a["id"],
                    Text(a["foreignAlbumId"]),
                    (bool?)a["monitored"] ?? false,
                    (int?)a["statistics"]?["trackFileCount"] ?? 0,
                    (int?)a["statistics"]?["totalTrackCount"] ?? 0)
                {
                    Title = Text(a["title"]),
                    Year = ((DateTime?)a["releaseDate"])?.Year
                })
                .ToList();
        }

        public async Task<int> AddArtistAsync(BackendSettings settings, MediaLookupResult artist, ArtistOptions options)
        {
            var body = JObject.Parse(artist.Raw);
            body["qualityProfileId"] = options.QualityProfileId;
            body["metadataProfileId"] = options.MetadataProfileId;
            body["rootFolderPath"] = options.RootFolder;
            body["monitored"] = true;
            body["monitorNewItems"] = options.AllAlbums ? "all" : "none";

            // Albums named are the ones Lidarr monitors, whatever monitor says; but "none" would leave the artist itself
            // unmonitored, so nothing would be searched for. "existing" monitors nothing more on a new artist.
            body["addOptions"] = options.AllAlbums
                ? JObject.FromObject(new { monitor = "all", searchForMissingAlbums = true })
                : JObject.FromObject(new { monitor = "existing", albumsToMonitor = options.Albums, searchForMissingAlbums = true });

            return (int)JObject.Parse(await PostAsync(settings, "artist", body))["id"];
        }

        public async Task MonitorAlbumsAsync(BackendSettings settings, int artistId, IReadOnlyCollection<int> albumIds, bool newReleases)
        {
            var artist = await GetAsync<JObject>(settings, $"artist/{artistId}");
            artist["monitored"] = true;

            if (newReleases)
            {
                artist["monitorNewItems"] = "all";
            }

            await PutAsync(settings, $"artist/{artistId}", artist);

            if (albumIds.Count > 0)
            {
                await PutAsync(settings, "album/monitor", new { albumIds, monitored = true });
                await PostAsync(settings, "command", new { name = "AlbumSearch", albumIds });
            }
        }

        public Task UnmonitorAlbumsAsync(BackendSettings settings, IReadOnlyCollection<int> albumIds) =>
            PutAsync(settings, "album/monitor", new { albumIds, monitored = false });

        public Task SearchAlbumsAsync(BackendSettings settings, IReadOnlyCollection<int> albumIds) =>
            PostAsync(settings, "command", new { name = "AlbumSearch", albumIds });

        public async Task<List<QualityRank>> GetQualityRanksAsync(BackendSettings settings) =>
            MusicQuality.Rank(await GetAsync<List<JObject>>(settings, "qualityprofile") ?? new List<JObject>());

        public async Task<int> WidenMetadataProfileAsync(BackendSettings settings, int profileId, string name, ReleaseKindSet kinds)
        {
            var profile = await GetAsync<JObject>(settings, $"metadataprofile/{profileId}");
            profile.Remove("id");
            profile["name"] = name;
            Allow(profile["primaryAlbumTypes"], "albumType", kinds.PrimaryTypes);
            Allow(profile["secondaryAlbumTypes"], "albumType", kinds.SecondaryTypes);
            Allow(profile["releaseStatuses"], "releaseStatus", kinds.Statuses);

            return (int)JObject.Parse(await PostAsync(settings, "metadataprofile", profile))["id"];
        }

        private static void Allow(JToken entries, string key, IReadOnlyCollection<string> names)
        {
            foreach (var entry in (entries as JArray ?? new JArray()).OfType<JObject>().Where(e => names.Contains((string)e[key]?["name"], StringComparer.OrdinalIgnoreCase)))
            {
                entry["allowed"] = true;
            }
        }

        public async Task SetArtistProfilesAsync(BackendSettings settings, int artistId, int? qualityProfileId, int? metadataProfileId)
        {
            var artist = await GetAsync<JObject>(settings, $"artist/{artistId}");
            artist["qualityProfileId"] = qualityProfileId ?? (int)artist["qualityProfileId"];
            artist["metadataProfileId"] = metadataProfileId ?? (int)artist["metadataProfileId"];
            await PutAsync(settings, $"artist/{artistId}", artist);
        }

        public async Task RefreshArtistAsync(BackendSettings settings, int artistId)
        {
            var command = JObject.Parse(await PostAsync(settings, "command", new { name = "RefreshArtist", artistId }));

            for (var tries = 0; tries < RefreshTries; tries++)
            {
                var status = (string)(await GetAsync<JObject>(settings, $"command/{(int)command["id"]}"))?["status"];

                if (status is "completed" or "failed" or "aborted" or "cancelled" or "orphaned")
                {
                    return;
                }

                await Task.Delay(RefreshWaitMilliseconds);
            }

            // Reading the albums now would miss the ones the refresh is still adding: the request fails, and Retry works.
            throw new BackendException("Lidarr is still refreshing the artist; try again in a minute");
        }

        public async Task<List<TrackInfo>> GetTracksAsync(BackendSettings settings, int albumId) =>
            (await GetAsync<List<JObject>>(settings, "track", ("albumId", albumId)) ?? new List<JObject>())
            .Select(t => new TrackInfo((int)t["id"], (int?)t["absoluteTrackNumber"] ?? 0, Text(t["title"]), (int?)t["trackFileId"] is int file and > 0 ? file : null))
            .OrderBy(t => t.Number)
            .ToList();

        public async Task<List<EpisodeHistoryEvent>> GetAlbumHistoryAsync(BackendSettings settings, int artistId, int albumId) =>
            (await GetAsync<List<JObject>>(settings, "history/artist", ("artistId", artistId), ("albumId", albumId)) ?? new List<JObject>())
            .Select(e => HistoryEventOf(e, "trackId"))
            .OrderByDescending(e => e.Id)
            .ToList();

        public Task DeleteTrackFilesAsync(BackendSettings settings, IReadOnlyCollection<int> trackFileIds) =>
            trackFileIds.Count == 0 ? Task.CompletedTask : SendAsync(settings, "trackfile/bulk", new { trackFileIds }, System.Net.Http.HttpMethod.Delete);

        public Task<int> SearchAlbumAsync(BackendSettings settings, int albumId) =>
            StartCommandAsync(settings, new { name = "AlbumSearch", albumIds = new[] { albumId } });

        public async Task DeleteTrackFilesAsync(BackendSettings settings, int artistId) =>
            await DeleteFilesAsync(settings, await GetAsync<List<JObject>>(settings, "trackfile", ("artistId", artistId)));

        public async Task DeleteAlbumsAsync(BackendSettings settings, int artistId, IReadOnlyCollection<string> albums)
        {
            var ids = (await GetAlbumsAsync(settings, artistId)).Where(a => albums.Contains(a.ForeignId, StringComparer.OrdinalIgnoreCase)).Select(a => a.Id).ToList();

            if (ids.Count == 0)
            {
                return;
            }

            await UnmonitorAlbumsAsync(settings, ids);
            await DeleteFilesAsync(settings, await GetAsync<List<JObject>>(settings, "trackfile", ids.Select(id => ("albumId", (object)id)).ToArray()));
        }

        private async Task DeleteFilesAsync(BackendSettings settings, List<JObject> files)
        {
            if (files?.Count > 0)
            {
                await SendAsync(settings, "trackfile/bulk", new { trackFileIds = files.Select(f => (int)f["id"]).ToList() }, System.Net.Http.HttpMethod.Delete);
            }
        }

        protected override string FileCountField => "trackFileCount";

        protected override LibraryTitle LibraryTitleOf(JObject artist) =>
            new((int)artist["id"], (string)artist["artistName"], null, null, null, (int?)artist["statistics"]?["trackFileCount"] is > 0, new List<int>(), new List<int>(), PosterOf(artist))
            {
                MusicBrainzId = Text(artist["foreignArtistId"])
            };

        protected override MediaLookupResult ItemOf(JObject artist)
        {
            var id = (int?)artist["id"];
            var musicBrainzId = Text(artist["foreignArtistId"]);

            return new MediaLookupResult
            {
                Title = (string)artist["artistName"],
                Overview = (string)artist["overview"],

                // Lidarr's own page for an artist is /artist/{its MusicBrainz ID}.
                TitleSlug = musicBrainzId,
                MusicBrainzId = musicBrainzId,
                PosterUrl = PosterOf(artist),
                LibraryId = id is > 0 ? id : null,
                HasFile = (int?)artist["statistics"]?["trackFileCount"] is > 0,
                Genres = Genres(artist),
                Status = Text(artist["status"]),
                Raw = artist.ToString(Newtonsoft.Json.Formatting.None)
            };
        }

        private static List<string> Names(JToken values) => values?.Select(v => (string)v).Where(v => !string.IsNullOrWhiteSpace(v)).ToList() ?? new List<string>();

        // The names of a profile's allowed entries: each entry holds the kind under its key and whether it's allowed.
        private static List<string> Allowed(JToken entries, string key) =>
            entries?.Where(e => (bool?)e["allowed"] == true).Select(e => (string)e[key]?["name"]).Where(n => !string.IsNullOrWhiteSpace(n)).ToList() ?? new List<string>();
    }
}
