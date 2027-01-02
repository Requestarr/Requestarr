using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NzbDrone.Common.Http;
using NzbDrone.Common.Serializer;

namespace Requestarr.Core.Backends
{
    public record BackendStatus(string AppName, Version Version);

    public record NamedItem(int Id, string Name);

    // A library title's ID and its tags, as its Sonarr or Radarr holds them now.
    public record ItemTags(int Id, IReadOnlyList<int> Tags);

    // A Sonarr or Radarr release profile (required / ignored are lists of terms).
    public class ReleaseProfile
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public bool Enabled { get; set; } = true;
        public List<string> Required { get; set; } = new();
        public List<string> Ignored { get; set; } = new();
        public int IndexerId { get; set; }
        public List<int> Tags { get; set; } = new();
    }

    // One entry in Sonarr's / Radarr's download queue for a title. SeasonNumber is TV only.
    public record QueueEntry(int? SeasonNumber, string Title, string Status, string TrackedStatus, string TrackedState, long Size, long SizeLeft, string Message)
    {
        // The episode or album it's for, by its number in the app.
        public int? PartId { get; init; }
        public string DownloadId { get; init; }
    }

    // A download in the app's queue, for whichever title the app took it for (none when it knows none). IsStuck: it finished,
    // and the app won't bring it in without a person.
    public record QueuedDownload(int QueueId, int? ItemId, int? SeasonNumber, string DownloadId, bool IsStuck);

    // One episode as Sonarr keeps it. Id, Title and EpisodeFileId name it for replacing a bad copy (BadEpisodes).
    public record EpisodeInfo(int SeasonNumber, int EpisodeNumber, DateTime? AirDateUtc, bool HasFile, bool Monitored)
    {
        public int Id { get; init; }
        public string Title { get; init; }
        public int? EpisodeFileId { get; init; }

        // How long it plays, when that's known.
        public TimeSpan? Runtime { get; init; }
    }

    // One event in Sonarr's history of an episode: a grab, an import (FileId: the episode file it brought in), a failure.
    // EventType is Sonarr's own name for it (EpisodeHistoryEvents).
    public record EpisodeHistoryEvent(int Id, int EpisodeId, string EventType, string DownloadId, string SourceTitle, int? FileId)
    {
        public DateTime? Date { get; init; }

        // Why it failed, in the app's words.
        public string Message { get; init; }
    }

    public static class EpisodeHistoryEvents
    {
        public const string Grabbed = "grabbed";
        public const string Imported = "downloadFolderImported";
        public const string Failed = "downloadFailed";

        // Lidarr's import of one track file (its grab is of the whole album).
        public const string TrackImported = "trackFileImported";
    }

    // A command Sonarr, Radarr or Lidarr runs (a search), as far as it has got: Done once it ended, Failed when it ended without
    // working (failed, aborted, cancelled).
    public record CommandState(bool Done, bool Failed);

    // A title in an instance's library, for removals (search it, and see what is on disk).
    // TV: Seasons are the show's seasons, SeasonsWithFiles those with at least one episode file.
    public record LibraryTitle(int Id, string Title, int? Year, int? TmdbId, int? TvdbId, bool HasFile, IReadOnlyList<int> Seasons, IReadOnlyList<int> SeasonsWithFiles, string PosterUrl)
    {
        // Music: the artist's MusicBrainz ID, and Requestarr's number for it where it's needed (the import).
        public string MusicBrainzId { get; init; }
        public int? ArtistKey { get; init; }

        public string ImdbId { get; init; }

        // Music, read for a removal: the artist's albums in Lidarr by Requestarr's numbers for them, named; Seasons and
        // SeasonsWithFiles then hold those numbers, as a show's hold its seasons.
        public IReadOnlyDictionary<int, string> AlbumNames { get; init; }

        // The quality profile it's on.
        public int? QualityProfileId { get; init; }

        // When it came into the library, and how much of it is on disk, in bytes.
        public DateTime? Added { get; init; }
        public long Size { get; init; }
    }

    // A library title's file, and its quality as the app describes it (id, name, resolution, source).
    public record LibraryFile(int Id, Newtonsoft.Json.Linq.JObject Quality)
    {
        // The release it came from, or what the file is called when the app didn't keep that; when it was imported; and a
        // show's season.
        public string Release { get; init; }
        public DateTime? Added { get; init; }
        public int? SeasonNumber { get; init; }

        // A song's album.
        public int? AlbumId { get; init; }

        // Where the app has it.
        public string Path { get; init; }
        public long Size { get; init; }

        // What it was called before the app took it in; null when the app didn't keep that.
        public string OriginalName { get; init; }

        // That, or what the file is called now: one put there by hand still has its own name.
        public string CameAs => OriginalName ?? Path?.Split('/', '\\')[^1];

        // What's in it, as the app read it: how long it plays, and its picture's width and height ("1920x1080").
        public TimeSpan? Runtime { get; init; }
        public string Picture { get; init; }
    }

    // Where a library title is on the app's disk: its folder, and how many files it has there with their size in all.
    public record LibraryPlace(LibraryTitle Title, string Path, int FileCount, long Size)
    {
        // A movie's file, which its app lists with it; null for a show or an artist (GetFilesAsync has theirs).
        public LibraryFile OnlyFile { get; init; }

        // The other names its app knows it by.
        public IReadOnlyList<string> OtherTitles { get; init; } = Array.Empty<string>();
    }

    // What EnsureWebhookAsync did to Requestarr's webhook connection on an instance.
    public enum WebhookChange
    {
        Unchanged,
        Created,
        Updated
    }

    // A title as returned by a backend's own lookup (Radarr / Sonarr metadata; no third-party keys).
    public class MediaLookupResult
    {
        public string Title { get; set; }
        public int? Year { get; set; }
        public string Overview { get; set; }
        public string PosterUrl { get; set; }

        // The title's address in Sonarr's or Radarr's own web app (/series/{slug}, /movie/{slug}).
        public string TitleSlug { get; set; }

        // Movies: the request ID. TV: Sonarr's link to The Movie Database (cast lookups only).
        public int? TmdbId { get; set; }
        public int? TvdbId { get; set; }
        public string ImdbId { get; set; }

        // Music: the artist's MusicBrainz ID, which Lidarr calls its foreign ID, and Requestarr's number for it (the
        // request ID, as a TMDB ID is a movie's).
        public string MusicBrainzId { get; set; }
        public int? ArtistKey { get; set; }

        // Music, an artist in the library: the quality and metadata profiles it has there.
        public int? QualityProfileId { get; set; }
        public int? MetadataProfileId { get; set; }

        // A library title read from its app: whether the app looks for it (a movie the app unmonitors when its file is
        // deleted would never be downloaded again).
        public bool Monitored { get; set; }

        // A library title read from its app: its folder there.
        public string Path { get; set; }

        // The other names the app knows it by.
        public List<string> OtherTitles { get; set; } = new();

        // Set when the title is already in the instance's library.
        public int? LibraryId { get; set; }
        public bool HasFile { get; set; }

        // Regular seasons (1 and up); season 0 is specials, only monitored when picked explicitly.
        public List<int> Seasons { get; set; } = new();
        public bool HasSpecials { get; set; }
        public bool Continuing { get; set; }

        // Card details, as the backend returns them.
        public List<string> Genres { get; set; } = new();
        public string Certification { get; set; }
        public int? Runtime { get; set; }
        public string Studio { get; set; }
        public string Network { get; set; }
        public string Status { get; set; }
        public List<(string Source, double Value)> Ratings { get; set; } = new();
        public long? Votes { get; set; }
        public DateTime? FirstAired { get; set; }
        public DateTime? LastAired { get; set; }
        public DateTime? InCinemas { get; set; }
        public DateTime? DigitalRelease { get; set; }
        public DateTime? PhysicalRelease { get; set; }

        // From The Movie Database when a key is configured; otherwise empty / null.
        public List<string> Cast { get; set; } = new();
        public int? EpisodeCount { get; set; }

        // The title's tags on the instance, and a series' type (when it is in the library).
        public List<int> TagIds { get; set; } = new();
        public string SeriesType { get; set; }

        // Sonarr's metadata marks anime with the genre "Anime".
        public bool IsAnime => Genres.Any(g => string.Equals(g, "Anime", StringComparison.OrdinalIgnoreCase));

        // Studio for movies, network for TV.
        public string Maker => Studio ?? Network;

        // Raw lookup JSON, posted back when adding (backends expect their own lookup shape).
        public string Raw { get; set; }
    }

    public class BackendException : Exception
    {
        public BackendException(string message, Exception inner = null)
            : base(message, inner)
        {
        }
    }

    // Another Requestarr (production, when this is a beta left on Production) already has a connection by the name this
    // one would use. Nothing is changed; the message says what to check.
    public class WebhookNameTakenException : BackendException
    {
        public WebhookNameTakenException(string message)
            : base(message)
        {
        }
    }

    public interface IBackendApi
    {
        // Titles by name, or by ID ("tvdb:.."), whether or not they're in the library.
        Task<List<MediaLookupResult>> LookupAsync(BackendSettings settings, string term);

        Task<BackendStatus> GetStatusAsync(BackendSettings settings);
        Task<List<NamedItem>> GetQualityProfilesAsync(BackendSettings settings);
        Task<List<string>> GetRootFoldersAsync(BackendSettings settings);

        // The download queue for one library item (movie or series).
        Task<List<QueueEntry>> GetQueueAsync(BackendSettings settings, int itemId);

        // The title's history, newest first; each event's EpisodeId is the movie's, episode's or album's.
        Task<List<EpisodeHistoryEvent>> GetHistoryAsync(BackendSettings settings, int itemId);

        // Requestarr's own webhook connection, found by this Requestarr's own address or token, never by its name alone:
        // beta and production share a Sonarr and Radarr, and neither may touch the other's (nor the owner's connections).
        // Ensure creates or updates it; Test asks the instance to call it and returns the instance's error, or null when
        // the call got through.
        // name: the connection's name in Sonarr or Radarr, which says which Requestarr it is (ArrApiBase.WebhookNameFor).
        // token: this Requestarr's token for the instance (Requestarr.Core.Availability.WebhookTokens.For).
        Task<WebhookChange> EnsureWebhookAsync(BackendSettings settings, string name, string url);
        Task<bool> RemoveWebhookAsync(BackendSettings settings, string token);
        Task<string> TestWebhookAsync(BackendSettings settings, string token);

        // Sonarr's or Radarr's own Connect test of a webhook to this address, saving nothing: the problem it reports,
        // or null when it got through.
        Task<string> TestWebhookAtAsync(BackendSettings settings, string name, string url);

        // Stops (or resumes) searching for a library item. Nothing is deleted.
        Task SetMonitoredAsync(BackendSettings settings, int itemId, bool monitored);

        // Asks the instance to search for a library item's missing files now.
        Task SearchAsync(BackendSettings settings, int itemId);

        // Every title in the instance's library.
        Task<List<LibraryTitle>> GetLibraryAsync(BackendSettings settings);

        // The same titles with where each is, in one read of the whole library.
        Task<List<LibraryPlace>> GetPlacesAsync(BackendSettings settings);

        // One title in it, as the instance describes it; null when it's no longer there.
        Task<MediaLookupResult> GetItemAsync(BackendSettings settings, int itemId);

        // Removes a title and its files. Never adds it to the exclusion list, so it can be requested again.
        Task DeleteItemAsync(BackendSettings settings, int itemId);

        // Every quality profile as the app returns it, with its qualities and cutoff, so each can be told a tier (Upgrades).
        Task<List<Newtonsoft.Json.Linq.JObject>> GetQualityProfileDetailsAsync(BackendSettings settings);

        // Moves a library title to another quality profile; the rest of it is sent back unchanged.
        Task SetQualityProfileAsync(BackendSettings settings, int itemId, int qualityProfileId);

        // A new quality profile (its ID back), and removing one; the app refuses to remove one a title is on.
        Task<int> CreateQualityProfileAsync(BackendSettings settings, Newtonsoft.Json.Linq.JObject profile);
        Task DeleteQualityProfileAsync(BackendSettings settings, int profileId);

        // A library title's files.
        Task<List<LibraryFile>> GetFilesAsync(BackendSettings settings, int itemId);

        // The app's own Mark as failed on a grab: it blocklists that release, so it isn't picked again.
        Task MarkFailedAsync(BackendSettings settings, int historyId);

        // The app's own Remove and blocklist on a title's download that's still in its queue, taken out of the download client
        // too; the app searches again for all it covered, as after Mark as failed. False when the queue doesn't have it.
        Task<bool> BlockDownloadAsync(BackendSettings settings, int itemId, string downloadId);

        // Every download in the app's queue, whatever title it's for.
        Task<List<QueuedDownload>> GetDownloadsAsync(BackendSettings settings);

        // The app's own Remove and blocklist on one of them. Its release is blocked for the title the app grabbed it for, and
        // that one is searched for again.
        Task BlockQueuedAsync(BackendSettings settings, int queueId);

        // Where a command (a search) is; null when the app no longer has it.
        Task<CommandState> GetCommandAsync(BackendSettings settings, int commandId);
    }

    // Tags and release profiles, which Sonarr and Radarr keep alike: what anime languages and series fixes are built with.
    public interface IReleaseProfileApi
    {
        Task<List<NamedItem>> GetTagsAsync(BackendSettings settings);
        Task<NamedItem> CreateTagAsync(BackendSettings settings, string label);

        // The tag's ID, made when the app doesn't have it.
        Task<int> EnsureTagAsync(BackendSettings settings, string label);
        Task<List<ReleaseProfile>> GetReleaseProfilesAsync(BackendSettings settings);
        Task<ReleaseProfile> SaveReleaseProfileAsync(BackendSettings settings, ReleaseProfile profile);

        // A library title by its TheTVDB ID (Sonarr) or TMDB ID (Radarr), read from the app now; null when it hasn't it.
        Task<ItemTags> FindTaggedAsync(BackendSettings settings, int externalId);

        // Replaces a library title's tags (the rest of it is sent back unchanged).
        Task SetTagsAsync(BackendSettings settings, int itemId, IReadOnlyCollection<int> tags);
    }

    public interface IRadarrApi : IBackendApi, IEditionApi
    {
        Task<MediaLookupResult> LookupTmdbAsync(BackendSettings settings, int tmdbId);
        Task<int> AddMovieAsync(BackendSettings settings, MediaLookupResult movie, int qualityProfileId, string rootFolder, IReadOnlyCollection<int> tags = null, string folderEnding = null);

        // Whether the library movie has a file; null when it is no longer in the library.
        Task<bool?> MovieHasFileAsync(BackendSettings settings, int movieId);

        // The library movie's file; null when it has none or is no longer in the library.
        Task<int?> MovieFileIdAsync(BackendSettings settings, int movieId);

        // Deletes the movie's file; the movie stays.
        Task DeleteMovieFileAsync(BackendSettings settings, int movieFileId);

        // Asks Radarr to search for the movie now: the search command's ID.
        Task<int> SearchMovieAsync(BackendSettings settings, int movieId);

        // Radarr names its movie files, with this in the name. False when it did already.
        Task<bool> NameFilesWithAsync(BackendSettings settings, string token);
    }

    public interface ISonarrApi : IBackendApi, IEditionApi
    {
        Task<MediaLookupResult> LookupTvdbAsync(BackendSettings settings, int tvdbId);
        Task<int> AddSeriesAsync(BackendSettings settings, MediaLookupResult series, int qualityProfileId, string rootFolder, string seriesType, IReadOnlyCollection<int> seasons, bool monitorFuture, IReadOnlyCollection<int> tags = null, string folderEnding = null);

        // Every episode of a library series; null when it is no longer in the library.
        Task<List<EpisodeInfo>> GetEpisodesAsync(BackendSettings settings, int seriesId);

        // Monitors more seasons of a library series (and optionally new ones as they air), then
        // searches for each added season. Seasons already monitored are left as they are.
        Task AddSeasonsAsync(BackendSettings settings, int seriesId, IReadOnlyCollection<int> seasons, bool monitorFuture);

        // Monitors these seasons of a library series and searches for each of them again, the ones it has files of too.
        Task SearchSeasonsAsync(BackendSettings settings, int seriesId, IReadOnlyCollection<int> seasons, bool monitorFuture);

        // Deletes those seasons' episode files and unmonitors the seasons; the show stays.
        Task DeleteSeasonsAsync(BackendSettings settings, int seriesId, IReadOnlyCollection<int> seasons);

        // What a library series is set to look for, to put back later.
        Task<ShowMonitoring> GetMonitoringAsync(BackendSettings settings, int seriesId);

        // Puts it back: the series' own settings, and these seasons where they weren't monitored then. A series that's gone
        // has nothing to put back.
        Task RestoreMonitoringAsync(BackendSettings settings, int seriesId, ShowMonitoring before, IReadOnlyCollection<int> seasons);

        // A season's history, or the whole show's without one, newest first: what Sonarr grabbed, imported and marked failed.
        Task<List<EpisodeHistoryEvent>> GetSeasonHistoryAsync(BackendSettings settings, int seriesId, int? seasonNumber);

        // Deletes one episode file; the episode stays.
        Task DeleteEpisodeFileAsync(BackendSettings settings, int episodeFileId);

        Task SetEpisodeMonitoredAsync(BackendSettings settings, int episodeId, bool monitored);

        // Asks Sonarr to search for these episodes now: the search command's ID.
        Task<int> SearchEpisodesAsync(BackendSettings settings, IReadOnlyCollection<int> episodeIds);
    }

    // Shared API plumbing: Sonarr 4 and Radarr 5 use /api/v3, Lidarr /api/v1 (ApiVersion).
    public abstract class ArrApiBase : IBackendApi
    {
        private readonly IHttpClient _httpClient;

        protected ArrApiBase(IHttpClient httpClient)
        {
            _httpClient = httpClient;
        }

        public abstract Task<List<MediaLookupResult>> LookupAsync(BackendSettings settings, string term);

        public async Task<BackendStatus> GetStatusAsync(BackendSettings settings)
        {
            var status = await GetAsync<StatusResource>(settings, "system/status");
            return new BackendStatus(status.AppName, Version.TryParse(status.Version, out var v) ? v : new Version(0, 0));
        }

        public async Task<List<NamedItem>> GetQualityProfilesAsync(BackendSettings settings)
        {
            return (await GetAsync<List<NamedItem>>(settings, "qualityprofile")) ?? new List<NamedItem>();
        }

        public async Task<List<string>> GetRootFoldersAsync(BackendSettings settings)
        {
            return ((await GetAsync<List<RootFolderResource>>(settings, "rootfolder")) ?? new List<RootFolderResource>()).Select(r => r.Path).ToList();
        }

        // Production's connection, and the name every Requestarr used before each environment had its own.
        public const string WebhookName = "Requestarr (availability)";
        private const string WebhookPrefix = "Requestarr";

        // Each environment's own connection, so two Requestarrs sharing a Sonarr or Radarr (beta and production) can be
        // told apart there: "Requestarr Beta (availability)". By the web app's icon set (IReleaseEnvironment.IconSet).
        public static string WebhookNameFor(string iconSet) => iconSet switch
        {
            "beta" => "Requestarr Beta (availability)",
            "qa" => "Requestarr QA (availability)",
            "dev" => "Requestarr Dev (availability)",
            _ => WebhookName
        };

        // The events that can change a request: grabbed, imported, upgraded, and a download that
        // needs a person ("manual interaction required"); and a title deleted, which goes from the title lists. Flags an
        // instance's version lacks are skipped.
        private static readonly string[] DownloadEvents = { "onGrab", "onDownload", "onUpgrade", "onImportComplete", "onManualInteractionRequired", "onSeriesDelete", "onMovieDelete" };

        protected virtual string ApiVersion => "v3";

        protected virtual IReadOnlyCollection<string> WebhookEvents => DownloadEvents;

        protected abstract string ItemResource { get; }

        protected abstract string QueueItemParameter { get; }

        // What each queue entry includes about the part of the title it's for: Sonarr's episode, Lidarr's album.
        protected virtual (string Key, object Value) QueueDetail => ("includeEpisode", true);

        // Which part of the title a queue entry or a history event is for.
        protected virtual string PartKey => "episodeId";

        public async Task<List<QueueEntry>> GetQueueAsync(BackendSettings settings, int itemId)
        {
            var records = await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, "queue/details", (QueueItemParameter, itemId), QueueDetail);

            return (records ?? new List<Newtonsoft.Json.Linq.JObject>()).Select(r => new QueueEntry(
                SeasonOf(r),
                (string)r["title"],
                Text(r["status"]),
                Text(r["trackedDownloadStatus"]),
                Text(r["trackedDownloadState"]),
                (long?)r["size"] ?? 0,
                (long?)r["sizeleft"] ?? 0,
                QueueMessage(r)) { PartId = (int?)r[PartKey], DownloadId = Text(r["downloadId"]) }).ToList();
        }

        public async Task<WebhookChange> EnsureWebhookAsync(BackendSettings settings, string name, string url)
        {
            var webhooks = await WebhooksAsync(settings);
            var ours = webhooks.FirstOrDefault(n => IsOurs(n, TokenOf(url))) ?? webhooks.FirstOrDefault(n => IsRequestarrNamed(n) && AddressOf(UrlOf(n)) == AddressOf(url));

            if (webhooks.Any(n => n != ours && (string)n["name"] == name))
            {
                throw new WebhookNameTakenException($"{settings.Url}: another Requestarr's connection is already named \"{name}\" there. If you no longer run that one, delete its connection there. If this Requestarr is the beta, install it from the beta image.");
            }

            var body = ours ?? (await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, "notification/schema"))?.FirstOrDefault(n => (string)n["implementation"] == "Webhook")
                       ?? throw new BackendException($"{settings.Url}: no Webhook connection type");
            var changed = ours == null || (string)ours["name"] != name;

            body["name"] = name;
            changed |= SetField(body, "url", url);
            changed |= SetField(body, "method", 1);

            foreach (var flag in body.Properties().Where(p => p.Name.StartsWith("on") && p.Value.Type == Newtonsoft.Json.Linq.JTokenType.Boolean).ToList())
            {
                var wanted = WebhookEvents.Contains(flag.Name);

                if ((bool)flag.Value != wanted)
                {
                    body[flag.Name] = wanted;
                    changed = true;
                }
            }

            if (!changed)
            {
                return WebhookChange.Unchanged;
            }

            // forceSave keeps a changed one the app can't reach. A new one it tries first anyway, and saves nothing then.
            if (ours == null)
            {
                body.Remove("id");
                body["tags"] = new Newtonsoft.Json.Linq.JArray();
                await PostAsync(settings, "notification", body, ("forceSave", true));
                return WebhookChange.Created;
            }

            await PutAsync(settings, $"notification/{(int)ours["id"]}", body, ("forceSave", true));
            return WebhookChange.Updated;
        }

        public async Task<bool> RemoveWebhookAsync(BackendSettings settings, string token)
        {
            var ours = (await WebhooksAsync(settings)).FirstOrDefault(n => IsOurs(n, token));

            if (ours == null)
            {
                return false;
            }

            await DeleteAsync(settings, $"notification/{(int)ours["id"]}");
            return true;
        }

        public async Task<string> TestWebhookAsync(BackendSettings settings, string token)
        {
            var ours = (await WebhooksAsync(settings)).FirstOrDefault(n => IsOurs(n, token)) ?? throw new BackendException($"{settings.Url}: Requestarr's webhook connection is missing");

            try
            {
                await PostAsync(settings, "notification/test", ours);
                return null;
            }
            catch (BackendException ex)
            {
                return AppsReason(ex);
            }
        }

        public async Task<string> TestWebhookAtAsync(BackendSettings settings, string name, string url)
        {
            var body = (await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, "notification/schema"))?.FirstOrDefault(n => (string)n["implementation"] == "Webhook")
                       ?? throw new BackendException($"{settings.Url}: no Webhook connection type");

            // Nothing is saved, and the app refuses a name that one of its connections already has.
            body.Remove("id");
            body["name"] = $"{name} test";
            body["tags"] = new Newtonsoft.Json.Linq.JArray();
            SetField(body, "url", url);
            SetField(body, "method", 1);

            try
            {
                await PostAsync(settings, "notification/test", body);
                return null;
            }
            catch (BackendException ex)
            {
                return AppsReason(ex);
            }
        }

        // The app's own sentence for a failed test ("Connection refused (requestarr:9797)"), without the code around it.
        private static string AppsReason(BackendException ex)
        {
            try
            {
                var answer = Newtonsoft.Json.Linq.JToken.Parse((ex.InnerException as HttpException)?.Response?.Content ?? "{}");
                var reason = answer.SelectToken("[0].errorMessage") ?? answer.SelectToken("message");

                return Text(reason) ?? ex.Message;
            }
            catch (Newtonsoft.Json.JsonException)
            {
                return ex.Message;
            }
        }

        public async Task SetMonitoredAsync(BackendSettings settings, int itemId, bool monitored)
        {
            var item = await GetAsync<Newtonsoft.Json.Linq.JObject>(settings, $"{ItemResource}/{itemId}");
            item["monitored"] = monitored;
            await PutAsync(settings, $"{ItemResource}/{itemId}", item);
        }

        public Task SearchAsync(BackendSettings settings, int itemId) => PostAsync(settings, "command", SearchCommand(itemId));

        protected abstract object SearchCommand(int itemId);

        public async Task<List<LibraryTitle>> GetLibraryAsync(BackendSettings settings) =>
            (await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, ItemResource) ?? new List<Newtonsoft.Json.Linq.JObject>())
            .Where(item => !IsHidden(settings, item))
            .Select(item => LibraryTitleOf(item) with
            {
                QualityProfileId = (int?)item["qualityProfileId"],
                Added = Date(item["added"]),
                Size = (long?)(item["sizeOnDisk"] ?? item["statistics"]?["sizeOnDisk"]) ?? 0
            }).ToList();

        public async Task<List<LibraryPlace>> GetPlacesAsync(BackendSettings settings) =>
            (await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, ItemResource) ?? new List<Newtonsoft.Json.Linq.JObject>())
            .Where(item => !IsHidden(settings, item))
            .Select(item => PlaceOf(item) with { OtherTitles = OtherTitles(item) }).ToList();

        protected virtual LibraryPlace PlaceOf(Newtonsoft.Json.Linq.JObject item) =>
            new(LibraryTitleOf(item), Text(item["path"]), (int?)item["statistics"]?[FileCountField] ?? 0, (long?)item["statistics"]?["sizeOnDisk"] ?? 0);

        // Where the app says how many files a title has: episodeFileCount or trackFileCount.
        protected virtual string FileCountField => null;

        // A title that's only there for a moment, for Requestarr itself (EditionApiBase), and so isn't in the library.
        protected virtual bool IsHidden(BackendSettings settings, Newtonsoft.Json.Linq.JObject item) => false;

        public async Task<MediaLookupResult> GetItemAsync(BackendSettings settings, int itemId)
        {
            try
            {
                var item = await GetAsync<Newtonsoft.Json.Linq.JObject>(settings, $"{ItemResource}/{itemId}");

                if ((int?)item?["id"] is not > 0)
                {
                    return null;
                }

                var title = ItemOf(item);
                title.QualityProfileId ??= (int?)item["qualityProfileId"];
                title.Monitored = (bool?)item["monitored"] ?? false;
                title.Path = Text(item["path"]);

                return title;
            }
            catch (BackendException ex) when (ex.InnerException is HttpException { Response.StatusCode: System.Net.HttpStatusCode.NotFound })
            {
                return null;
            }
        }

        protected abstract MediaLookupResult ItemOf(Newtonsoft.Json.Linq.JObject item);

        public async Task<List<Newtonsoft.Json.Linq.JObject>> GetQualityProfileDetailsAsync(BackendSettings settings) =>
            await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, "qualityprofile") ?? new List<Newtonsoft.Json.Linq.JObject>();

        public async Task SetQualityProfileAsync(BackendSettings settings, int itemId, int qualityProfileId)
        {
            var item = await GetAsync<Newtonsoft.Json.Linq.JObject>(settings, $"{ItemResource}/{itemId}");
            item["qualityProfileId"] = qualityProfileId;
            await PutAsync(settings, $"{ItemResource}/{itemId}", item);
        }

        public async Task<int> CreateQualityProfileAsync(BackendSettings settings, Newtonsoft.Json.Linq.JObject profile) =>
            (int)Newtonsoft.Json.Linq.JObject.Parse(await PostAsync(settings, "qualityprofile", profile))["id"];

        public Task DeleteQualityProfileAsync(BackendSettings settings, int profileId) => DeleteAsync(settings, $"qualityprofile/{profileId}");

        public async Task<List<LibraryFile>> GetFilesAsync(BackendSettings settings, int itemId) =>
            (await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, FileResource, (QueueItemParameter, itemId)) ?? new List<Newtonsoft.Json.Linq.JObject>())
            .Select(FileOf)
            .Where(f => f.Quality != null)
            .ToList();

        protected static LibraryFile FileOf(Newtonsoft.Json.Linq.JToken file) => new((int)file["id"], file["quality"]?["quality"] as Newtonsoft.Json.Linq.JObject)
        {
            Release = Text(file["sceneName"]) ?? Text(file["relativePath"]),
            Added = Date(file["dateAdded"]),
            SeasonNumber = (int?)file["seasonNumber"],
            AlbumId = (int?)file["albumId"],
            Path = Text(file["path"]),
            Size = (long?)file["size"] ?? 0,
            OriginalName = Text(file["sceneName"]) ?? Text(file["originalFilePath"]),
            Runtime = RuntimeOf(Text(file["mediaInfo"]?["runTime"])),
            Picture = Text(file["mediaInfo"]?["resolution"])
        };

        // "1:42:07", or "42:07" under an hour.
        private static TimeSpan? RuntimeOf(string text)
        {
            var parts = (text ?? string.Empty).Split(':');

            return parts.Length is 2 or 3 && Array.TrueForAll(parts, p => int.TryParse(p, out _))
                ? parts.Select(int.Parse).Aggregate(TimeSpan.Zero, (sum, part) => (sum * 60) + TimeSpan.FromSeconds(part))
                : null;
        }

        // The app's list of a title's files: moviefile, episodefile or trackfile.
        protected abstract string FileResource { get; }

        public Task MarkFailedAsync(BackendSettings settings, int historyId) => PostAsync(settings, $"history/failed/{historyId}", null);

        public async Task<bool> BlockDownloadAsync(BackendSettings settings, int itemId, string downloadId)
        {
            var queue = await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, "queue/details", (QueueItemParameter, itemId));

            if (queue?.FirstOrDefault(r => string.Equals((string)r["downloadId"], downloadId, StringComparison.OrdinalIgnoreCase)) is not { } entry)
            {
                return false;
            }

            await BlockQueuedAsync(settings, (int)entry["id"]);
            return true;
        }

        public async Task<List<QueuedDownload>> GetDownloadsAsync(BackendSettings settings) =>
            (await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, "queue/details", QueueDetail) ?? new List<Newtonsoft.Json.Linq.JObject>())
            .Select(r => new QueuedDownload((int)r["id"], (int?)r[QueueItemParameter], SeasonOf(r), Text(r["downloadId"]), IsStuck(r)))
            .ToList();

        public Task BlockQueuedAsync(BackendSettings settings, int queueId) =>
            SendAsync(settings, $"queue/{queueId}", null, System.Net.Http.HttpMethod.Delete, ("removeFromClient", true), ("blocklist", true), ("skipRedownload", false));

        private static int? SeasonOf(Newtonsoft.Json.Linq.JObject queued) => (int?)queued["seasonNumber"] ?? (int?)queued["episode"]?["seasonNumber"];

        // Sonarr and Radarr call it blocked, or leave it pending with a warning.
        private static bool IsStuck(Newtonsoft.Json.Linq.JObject queued) =>
            Text(queued["trackedDownloadState"]) == "importBlocked" ||
            (Text(queued["trackedDownloadState"]) == "importPending" && Text(queued["trackedDownloadStatus"]) is "warning" or "error");

        public async Task<CommandState> GetCommandAsync(BackendSettings settings, int commandId)
        {
            try
            {
                var status = Text((await GetAsync<Newtonsoft.Json.Linq.JObject>(settings, $"command/{commandId}"))?["status"]);

                return status switch
                {
                    null => null,
                    "queued" or "started" => new CommandState(false, false),
                    _ => new CommandState(true, status != "completed")
                };
            }
            catch (BackendException ex) when (ex.InnerException is HttpException { Response.StatusCode: System.Net.HttpStatusCode.NotFound })
            {
                return null;
            }
        }

        // Starts a command (a search) and answers its ID, to follow how it goes.
        protected async Task<int> StartCommandAsync(BackendSettings settings, object command)
        {
            var answer = await PostAsync(settings, "command", command);

            try
            {
                return (int)Newtonsoft.Json.Linq.JObject.Parse(answer)["id"];
            }
            catch (Exception ex) when (ex is Newtonsoft.Json.JsonException or ArgumentException or InvalidCastException or NullReferenceException)
            {
                throw new BackendException($"{settings.Url}: the search started with no command ID", ex);
            }
        }

        public async Task<List<EpisodeHistoryEvent>> GetHistoryAsync(BackendSettings settings, int itemId) =>
            (await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, $"history/{ItemResource}", (QueueItemParameter, itemId)) ?? new List<Newtonsoft.Json.Linq.JObject>())
            .Select(e => HistoryEventOf(e, PartKey))
            .OrderByDescending(e => e.Id)
            .ToList();

        // A history event as the app sends it; the episode, movie or track it's about is under idKey.
        protected static EpisodeHistoryEvent HistoryEventOf(Newtonsoft.Json.Linq.JObject historyEvent, string idKey) =>
            new((int)historyEvent["id"], (int?)historyEvent[idKey] ?? 0, Text(historyEvent["eventType"]), Text(historyEvent["downloadId"]), Text(historyEvent["sourceTitle"]), FileIdOf(historyEvent))
            {
                Date = ((DateTime?)historyEvent["date"])?.ToUniversalTime(),
                Message = Text(historyEvent["data"]?["message"])
            };

        // An import's file ID, in its data: Sonarr writes the key as FileId, and its API may send it camel-cased.
        protected static int? FileIdOf(Newtonsoft.Json.Linq.JObject historyEvent)
        {
            var value = (historyEvent["data"] as Newtonsoft.Json.Linq.JObject)?.Properties().FirstOrDefault(p => string.Equals(p.Name, "fileId", StringComparison.OrdinalIgnoreCase))?.Value;
            return int.TryParse(Text(value), out var id) ? id : null;
        }

        // Radarr: addImportExclusion, Sonarr and Lidarr: addImportListExclusion; always false.
        public Task DeleteItemAsync(BackendSettings settings, int itemId) =>
            SendAsync(settings, $"{ItemResource}/{itemId}", null, System.Net.Http.HttpMethod.Delete, ("deleteFiles", "true"), (ExclusionParameter, "false"));

        protected abstract string ExclusionParameter { get; }

        protected abstract LibraryTitle LibraryTitleOf(Newtonsoft.Json.Linq.JObject item);

        protected static string PosterOf(Newtonsoft.Json.Linq.JObject item) =>
            Poster(item["images"]?.ToObject<List<ImageResource>>(), (string)item["remotePoster"]);

        private async Task<List<Newtonsoft.Json.Linq.JObject>> WebhooksAsync(BackendSettings settings) =>
            (await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, "notification"))?.Where(n => (string)n["implementation"] == "Webhook").ToList()
            ?? new List<Newtonsoft.Json.Linq.JObject>();

        // Ours: it calls this Requestarr with this Requestarr's token (made from its own API key), whatever it's named.
        private static bool IsOurs(Newtonsoft.Json.Linq.JObject webhook, string token) => token != null && TokenOf(UrlOf(webhook)) == token;

        private static bool IsRequestarrNamed(Newtonsoft.Json.Linq.JObject webhook) =>
            ((string)webhook["name"])?.StartsWith(WebhookPrefix, StringComparison.Ordinal) == true;

        private static string UrlOf(Newtonsoft.Json.Linq.JObject webhook) =>
            (string)webhook["fields"]?.FirstOrDefault(f => (string)f["name"] == "url")?["value"];

        private static string TokenOf(string url) => url?.Split("?token=") is { Length: 2 } parts ? parts[1] : null;

        // The address without its token: the same one after this Requestarr's API key changed (its token with it).
        private static string AddressOf(string url) => url?.Split('?')[0];

        private static string QueueMessage(Newtonsoft.Json.Linq.JObject record)
        {
            var messages = record["statusMessages"]?.SelectMany(m => m["messages"]?.Select(x => (string)x) ?? Enumerable.Empty<string>());

            return Text(record["errorMessage"]) ?? messages?.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? Text(record["statusMessages"]?.FirstOrDefault()?["title"]);
        }

        private static bool SetField(Newtonsoft.Json.Linq.JObject body, string name, object value)
        {
            if (body["fields"]?.FirstOrDefault(f => (string)f["name"] == name) is not Newtonsoft.Json.Linq.JObject field)
            {
                return false;
            }

            var token = Newtonsoft.Json.Linq.JToken.FromObject(value);

            if (Newtonsoft.Json.Linq.JToken.DeepEquals(field["value"], token))
            {
                return false;
            }

            field["value"] = token;
            return true;
        }

        protected Task<T> GetAsync<T>(BackendSettings settings, string resource, params (string Key, object Value)[] query)
            where T : new() => GetAsync<T>(settings, resource, TimeSpan.Zero, query);

        // timeout: how long the answer may take; zero for the usual.
        protected async Task<T> GetAsync<T>(BackendSettings settings, string resource, TimeSpan timeout, params (string Key, object Value)[] query)
            where T : new()
        {
            var builder = Builder(settings, resource);

            foreach (var (key, value) in query)
            {
                builder.AddQueryParam(key, value);
            }

            try
            {
                var request = builder.Build();
                request.RequestTimeout = timeout;

                return (await _httpClient.GetAsync<T>(request)).Resource;
            }
            catch (Exception ex) when (ex is not BackendException)
            {
                throw new BackendException(Describe(settings, ex), ex);
            }
        }

        protected Task<string> PostAsync(BackendSettings settings, string resource, object body, params (string Key, object Value)[] query) => SendAsync(settings, resource, body, System.Net.Http.HttpMethod.Post, query);

        protected Task<string> PutAsync(BackendSettings settings, string resource, object body, params (string Key, object Value)[] query) => SendAsync(settings, resource, body, System.Net.Http.HttpMethod.Put, query);

        protected Task<string> DeleteAsync(BackendSettings settings, string resource) => SendAsync(settings, resource, null, System.Net.Http.HttpMethod.Delete);

        protected async Task<string> SendAsync(BackendSettings settings, string resource, object body, System.Net.Http.HttpMethod method, params (string Key, object Value)[] query)
        {
            var builder = Builder(settings, resource);

            foreach (var (key, value) in query)
            {
                builder.AddQueryParam(key, value);
            }

            var request = builder.Post().Build();
            request.Method = method;

            if (body != null)
            {
                request.Headers.ContentType = "application/json";
                request.SetContent(Json.ToJson(body));
            }

            try
            {
                var response = await _httpClient.ExecuteAsync(request);
                return response.Content;
            }
            catch (HttpException ex)
            {
                throw new BackendException($"{Describe(settings, ex)} {Truncate(ex.Response?.Content)}", ex);
            }
            catch (Exception ex) when (ex is not BackendException)
            {
                throw new BackendException(Describe(settings, ex), ex);
            }
        }

        private HttpRequestBuilder Builder(BackendSettings settings, string resource)
        {
            return new HttpRequestBuilder($"{settings.Url.TrimEnd('/')}/api/{ApiVersion}/")
                .Resource(resource)
                .SetHeader("X-Api-Key", settings.ApiKey)
                .Accept(HttpAccept.Json);
        }

        private static string Describe(BackendSettings settings, Exception ex) => $"{settings.Url}: {ex.Message}";

        private static string Truncate(string value) => value == null || value.Length <= 300 ? value : value.Substring(0, 300);

        protected static string Text(Newtonsoft.Json.Linq.JToken token)
        {
            var value = token?.Type == Newtonsoft.Json.Linq.JTokenType.String ? (string)token : null;
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        protected static DateTime? Date(Newtonsoft.Json.Linq.JToken token)
        {
            if (token != null && token.Type == Newtonsoft.Json.Linq.JTokenType.Date)
            {
                return ((DateTime)token).ToUniversalTime();
            }

            return DateTime.TryParse(Text(token), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed) ? parsed : null;
        }

        protected static List<string> OtherTitles(Newtonsoft.Json.Linq.JObject json) =>
            (json["alternateTitles"] ?? new Newtonsoft.Json.Linq.JArray()).Select(t => Text(t["title"])).Append(Text(json["originalTitle"])).Where(t => t != null).ToList();

        protected static List<string> Genres(Newtonsoft.Json.Linq.JObject json) =>
            json["genres"]?.Select(g => (string)g).Where(g => !string.IsNullOrWhiteSpace(g)).ToList() ?? new List<string>();

        protected static string Poster(List<ImageResource> images, string remotePoster = null)
        {
            // For an artist in its library, Lidarr says where its copy is on its own disk, which nobody else can open.
            return new[] { remotePoster, images?.FirstOrDefault(i => i.CoverType == "poster")?.RemoteUrl }
                .FirstOrDefault(p => p?.StartsWith("http", StringComparison.OrdinalIgnoreCase) == true);
        }

        private class StatusResource
        {
            [Newtonsoft.Json.JsonProperty]
            public string AppName { get; set; }

            [Newtonsoft.Json.JsonProperty]
            public string Version { get; set; }
        }

        private class RootFolderResource
        {
            [Newtonsoft.Json.JsonProperty]
            public string Path { get; set; }
        }

        protected class ImageResource
        {
            public string CoverType { get; set; }
            public string RemoteUrl { get; set; }
        }
    }

    // Sonarr and Radarr: tags and release profiles, kept alike by both.
    public abstract class ReleaseProfileApiBase : ArrApiBase, IReleaseProfileApi
    {
        // How long a tag change waits for the app to finish adding a title it was just sent: half a minute.
        private const int AddedTries = 60;
        private const int AddedWaitMilliseconds = 500;

        protected ReleaseProfileApiBase(IHttpClient httpClient)
            : base(httpClient)
        {
        }

        // The library's query parameter (and field) for a title's own ID: tvdbId in Sonarr, tmdbId in Radarr.
        protected abstract string ExternalIdParameter { get; }

        public async Task<List<NamedItem>> GetTagsAsync(BackendSettings settings) =>
            ((await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, "tag")) ?? new List<Newtonsoft.Json.Linq.JObject>())
                .Select(t => new NamedItem((int)t["id"], (string)t["label"])).ToList();

        public async Task<NamedItem> CreateTagAsync(BackendSettings settings, string label)
        {
            var created = Newtonsoft.Json.Linq.JObject.Parse(await PostAsync(settings, "tag", new { label }));
            return new NamedItem((int)created["id"], (string)created["label"]);
        }

        public async Task<int> EnsureTagAsync(BackendSettings settings, string label) =>
            ((await GetTagsAsync(settings)).FirstOrDefault(t => string.Equals(t.Name, label, StringComparison.OrdinalIgnoreCase)) ?? await CreateTagAsync(settings, label)).Id;

        public async Task<List<ReleaseProfile>> GetReleaseProfilesAsync(BackendSettings settings) =>
            ((await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, "releaseprofile")) ?? new List<Newtonsoft.Json.Linq.JObject>())
                .Select(p => new ReleaseProfile
                {
                    Id = (int)p["id"],
                    Name = (string)p["name"],
                    Enabled = (bool?)p["enabled"] ?? true,
                    Required = Terms(p["required"]),
                    Ignored = Terms(p["ignored"]),
                    IndexerId = (int?)p["indexerId"] ?? 0,
                    Tags = p["tags"]?.Select(t => (int)t).ToList() ?? new List<int>()
                }).ToList();

        public async Task<ReleaseProfile> SaveReleaseProfileAsync(BackendSettings settings, ReleaseProfile profile)
        {
            var body = new { id = profile.Id, name = profile.Name, enabled = profile.Enabled, required = profile.Required, ignored = profile.Ignored, indexerId = profile.IndexerId, tags = profile.Tags };
            var saved = Newtonsoft.Json.Linq.JObject.Parse(profile.Id > 0 ? await PutAsync(settings, $"releaseprofile/{profile.Id}", body) : await PostAsync(settings, "releaseprofile", body));

            profile.Id = (int)saved["id"];
            return profile;
        }

        public async Task<ItemTags> FindTaggedAsync(BackendSettings settings, int externalId)
        {
            var owned = (await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, ItemResource, (ExternalIdParameter, externalId)))?.FirstOrDefault(s => (int?)s[ExternalIdParameter] == externalId);

            if (owned == null || (int?)owned["id"] is not > 0 || IsHidden(settings, owned))
            {
                return null;
            }

            // Its tags as they'll stay: the caller works out the new ones from these.
            if (StillAdding(owned))
            {
                owned = await AddedItemAsync(settings, (int)owned["id"]);
            }

            return new ItemTags((int)owned["id"], owned["tags"]?.Select(t => (int)t).ToList() ?? new List<int>());
        }

        public async Task SetTagsAsync(BackendSettings settings, int itemId, IReadOnlyCollection<int> tags)
        {
            var item = await AddedItemAsync(settings, itemId);
            item["tags"] = new Newtonsoft.Json.Linq.JArray(tags);
            await PutAsync(settings, $"{ItemResource}/{itemId}", item);
        }

        // Until the app has finished adding a title (its add options are cleared then) it saves the title as it read it
        // when it was added, undoing a change made meanwhile: a language switched or a fix turned off the moment a show
        // is requested.
        private static bool StillAdding(Newtonsoft.Json.Linq.JObject item) =>
            item?["addOptions"] is not (null or { Type: Newtonsoft.Json.Linq.JTokenType.Null });

        protected async Task<Newtonsoft.Json.Linq.JObject> AddedItemAsync(BackendSettings settings, int itemId)
        {
            for (var tries = 0; tries < AddedTries; tries++)
            {
                var item = await GetAsync<Newtonsoft.Json.Linq.JObject>(settings, $"{ItemResource}/{itemId}");

                if (!StillAdding(item))
                {
                    return item;
                }

                await Task.Delay(AddedWaitMilliseconds);
            }

            throw new BackendException("still adding the title; try again in a minute");
        }

        // A title's folder with this at the end of its name, unless the app's own naming has it there already.
        protected static string FolderPath(string rootFolder, string folder, string ending)
        {
            var name = folder.Contains(ending, StringComparison.OrdinalIgnoreCase) ? folder : $"{folder} {ending}";

            return $"{rootFolder.TrimEnd('/', '\\')}/{name}";
        }

        // Sonarr 4 and Radarr return terms as a list; older payloads used one comma-separated string.
        private static List<string> Terms(Newtonsoft.Json.Linq.JToken token) => token?.Type switch
        {
            Newtonsoft.Json.Linq.JTokenType.Array => token.Select(t => (string)t).Where(t => !string.IsNullOrWhiteSpace(t)).ToList(),
            Newtonsoft.Json.Linq.JTokenType.String => ((string)token).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
            _ => new List<string>()
        };
    }

    public class RadarrApi : EditionApiBase, IRadarrApi
    {
        public RadarrApi(IHttpClient httpClient)
            : base(httpClient)
        {
        }

        protected override string ItemResource => "movie";

        protected override string FileResource => "moviefile";

        protected override string ExternalIdParameter => "tmdbId";

        protected override string QueueItemParameter => "movieId";

        protected override string PartKey => QueueItemParameter;

        protected override object SearchCommand(int itemId) => new { name = "MoviesSearch", movieIds = new[] { itemId } };

        protected override string ExclusionParameter => "addImportExclusion";

        protected override LibraryTitle LibraryTitleOf(Newtonsoft.Json.Linq.JObject movie)
        {
            var year = (int?)movie["year"] is > 0 ? (int?)movie["year"] : null;
            return new LibraryTitle((int)movie["id"], (string)movie["title"], year, (int?)movie["tmdbId"], null, (bool?)movie["hasFile"] ?? false, Array.Empty<int>(), Array.Empty<int>(), PosterOf(movie)) { ImdbId = Text(movie["imdbId"]) };
        }

        protected override LibraryPlace PlaceOf(Newtonsoft.Json.Linq.JObject movie)
        {
            var file = (int?)movie["movieFile"]?["id"] is > 0 ? FileOf(movie["movieFile"]) : null;

            return new LibraryPlace(LibraryTitleOf(movie), Text(movie["path"]), file == null ? 0 : 1, file?.Size ?? 0) { OnlyFile = file };
        }

        protected override MediaLookupResult ItemOf(Newtonsoft.Json.Linq.JObject item) => Map(item);

        public async Task<bool?> MovieHasFileAsync(BackendSettings settings, int movieId)
        {
            try
            {
                var movie = await GetAsync<Newtonsoft.Json.Linq.JObject>(settings, $"movie/{movieId}");
                return movie == null || (int?)movie["id"] is null or 0 ? null : (bool?)movie["hasFile"] ?? false;
            }
            catch (BackendException ex) when (ex.InnerException is HttpException { Response.StatusCode: System.Net.HttpStatusCode.NotFound })
            {
                return null;
            }
        }

        public async Task<int?> MovieFileIdAsync(BackendSettings settings, int movieId)
        {
            try
            {
                var movie = await GetAsync<Newtonsoft.Json.Linq.JObject>(settings, $"movie/{movieId}");
                return (int?)movie?["movieFile"]?["id"] is int fileId and > 0 ? fileId : null;
            }
            catch (BackendException ex) when (ex.InnerException is HttpException { Response.StatusCode: System.Net.HttpStatusCode.NotFound })
            {
                return null;
            }
        }

        public Task DeleteMovieFileAsync(BackendSettings settings, int movieFileId) => DeleteAsync(settings, $"moviefile/{movieFileId}");

        public Task<int> SearchMovieAsync(BackendSettings settings, int movieId) =>
            StartCommandAsync(settings, new { name = "MoviesSearch", movieIds = new[] { movieId } });

        protected override Newtonsoft.Json.Linq.JObject NoSearch => Newtonsoft.Json.Linq.JObject.FromObject(new { searchForMovie = false, monitor = "none" });

        public async Task<bool> NameFilesWithAsync(BackendSettings settings, string token)
        {
            var naming = await GetAsync<Newtonsoft.Json.Linq.JObject>(settings, "config/naming");
            var format = (string)naming["standardMovieFormat"] ?? string.Empty;
            var hasIt = format.Contains(token, StringComparison.OrdinalIgnoreCase);

            if (hasIt && (bool?)naming["renameMovies"] == true)
            {
                return false;
            }

            naming["renameMovies"] = true;
            naming["standardMovieFormat"] = hasIt ? format : $"{format} {token}";
            await PutAsync(settings, $"config/naming/{(int)naming["id"]}", naming);

            return true;
        }

        public override async Task<List<MediaLookupResult>> LookupAsync(BackendSettings settings, string term)
        {
            var results = await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, "movie/lookup", ("term", term));
            return (results ?? new List<Newtonsoft.Json.Linq.JObject>()).Select(r => Seen(settings, Map(r))).ToList();
        }

        public async Task<MediaLookupResult> LookupTmdbAsync(BackendSettings settings, int tmdbId)
        {
            var result = await GetAsync<Newtonsoft.Json.Linq.JObject>(settings, "movie/lookup/tmdb", ("tmdbId", tmdbId));

            if (result == null || (int?)result["tmdbId"] is null or 0)
            {
                return null;
            }

            // Radarr's lookup by TMDB ID doesn't say whether the movie is in the library; ask it.
            var movie = Seen(settings, Map(result));
            var owned = (await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, "movie", ("tmdbId", tmdbId)))?.FirstOrDefault();

            if (owned != null && (int?)owned["id"] is > 0 && !IsHidden(settings, owned))
            {
                movie.LibraryId = (int)owned["id"];
                movie.HasFile = (bool?)owned["hasFile"] ?? false;
                movie.TagIds = owned["tags"]?.Select(t => (int)t).ToList() ?? new List<int>();
            }

            return movie;
        }

        public async Task<int> AddMovieAsync(BackendSettings settings, MediaLookupResult movie, int qualityProfileId, string rootFolder, IReadOnlyCollection<int> tags = null, string folderEnding = null)
        {
            var body = Newtonsoft.Json.Linq.JObject.Parse(movie.Raw);
            body["tags"] = new Newtonsoft.Json.Linq.JArray(tags ?? Array.Empty<int>());
            body["qualityProfileId"] = qualityProfileId;
            body["rootFolderPath"] = rootFolder;
            body["monitored"] = true;
            body["minimumAvailability"] = "released";
            body["addOptions"] = Newtonsoft.Json.Linq.JObject.FromObject(new { searchForMovie = true, monitor = "movieOnly" });

            if (folderEnding != null)
            {
                var folder = Text(body["folder"]) ?? await SearchedFolderAsync(settings, movie) ?? movie.TitleSlug;
                body["path"] = FolderPath(rootFolder, folder, folderEnding);
            }

            var response = Newtonsoft.Json.Linq.JObject.Parse(await PostAsync(settings, "movie", body));
            return (int)response["id"];
        }

        // Only a search says what Radarr would call the movie's folder; a lookup by ID doesn't.
        private async Task<string> SearchedFolderAsync(BackendSettings settings, MediaLookupResult movie)
        {
            var found = await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, "movie/lookup", ("term", $"tmdb:{movie.TmdbId}"));

            return found?.Select(m => Text(m["folder"])).FirstOrDefault();
        }

        private static MediaLookupResult Map(Newtonsoft.Json.Linq.JObject json)
        {
            var images = json["images"]?.ToObject<List<ImageResource>>();
            var id = (int?)json["id"];

            return new MediaLookupResult
            {
                Title = (string)json["title"],
                Year = (int?)json["year"] is > 0 ? (int?)json["year"] : null,
                OtherTitles = OtherTitles(json),
                Overview = (string)json["overview"],
                TitleSlug = Text(json["titleSlug"]),
                PosterUrl = Poster(images, (string)json["remotePoster"]),
                TmdbId = (int?)json["tmdbId"],
                ImdbId = Text(json["imdbId"]),
                LibraryId = id is > 0 ? id : null,
                HasFile = (bool?)json["hasFile"] ?? false,
                Genres = Genres(json),
                Certification = Text(json["certification"]),
                Runtime = (int?)json["runtime"] is > 0 ? (int?)json["runtime"] : null,
                Studio = Text(json["studio"]),
                Status = Text(json["status"]),
                Ratings = new[] { ("IMDb", json["ratings"]?["imdb"]?["value"]), ("TMDB", json["ratings"]?["tmdb"]?["value"]), ("Rotten Tomatoes", json["ratings"]?["rottenTomatoes"]?["value"]) }
                    .Where(r => (double?)r.Item2 is > 0).Select(r => (r.Item1, (double)r.Item2)).ToList(),
                InCinemas = Date(json["inCinemas"]),
                DigitalRelease = Date(json["digitalRelease"]),
                PhysicalRelease = Date(json["physicalRelease"]),
                Raw = json.ToString(Newtonsoft.Json.Formatting.None)
            };
        }
    }

    public class SonarrApi : EditionApiBase, ISonarrApi
    {
        public SonarrApi(IHttpClient httpClient)
            : base(httpClient)
        {
        }

        protected override string ItemResource => "series";

        protected override string FileResource => "episodefile";

        protected override string ExternalIdParameter => "tvdbId";

        protected override string QueueItemParameter => "seriesId";

        protected override object SearchCommand(int itemId) => new { name = "SeriesSearch", seriesId = itemId };

        protected override Newtonsoft.Json.Linq.JObject NoSearch =>
            Newtonsoft.Json.Linq.JObject.FromObject(new { searchForMissingEpisodes = false, searchForCutoffUnmetEpisodes = false, monitor = "none" });

        protected override string ExclusionParameter => "addImportListExclusion";

        protected override string FileCountField => "episodeFileCount";

        protected override LibraryTitle LibraryTitleOf(Newtonsoft.Json.Linq.JObject series)
        {
            var seasons = series["seasons"]?.OfType<Newtonsoft.Json.Linq.JObject>().ToList() ?? new List<Newtonsoft.Json.Linq.JObject>();
            var withFiles = seasons.Where(s => (int?)s["statistics"]?["episodeFileCount"] is > 0).Select(s => (int)s["seasonNumber"]).ToList();

            var year = (int?)series["year"] is > 0 ? (int?)series["year"] : null;
            var numbers = seasons.Select(s => (int)s["seasonNumber"]).Where(n => n > 0).ToList();
            return new LibraryTitle((int)series["id"], (string)series["title"], year, (int?)series["tmdbId"], (int?)series["tvdbId"], withFiles.Any(), numbers, withFiles, PosterOf(series)) { ImdbId = Text(series["imdbId"]) };
        }

        protected override MediaLookupResult ItemOf(Newtonsoft.Json.Linq.JObject item) => Map(item);

        public async Task DeleteSeasonsAsync(BackendSettings settings, int seriesId, IReadOnlyCollection<int> seasons)
        {
            var files = await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, "episodefile", ("seriesId", seriesId)) ?? new List<Newtonsoft.Json.Linq.JObject>();
            var doomed = files.Where(f => seasons.Contains((int)f["seasonNumber"])).Select(f => (int)f["id"]).ToList();

            if (doomed.Any())
            {
                await SendAsync(settings, "episodefile/bulk", new { episodeFileIds = doomed }, System.Net.Http.HttpMethod.Delete);
            }

            // So nothing is downloaded again.
            await UnmonitorAsync(settings, await GetAsync<Newtonsoft.Json.Linq.JObject>(settings, $"series/{seriesId}"), seasons);
        }

        public async Task<ShowMonitoring> GetMonitoringAsync(BackendSettings settings, int seriesId)
        {
            var series = await GetAsync<Newtonsoft.Json.Linq.JObject>(settings, $"series/{seriesId}");

            return new ShowMonitoring
            {
                QualityProfileId = (int?)series["qualityProfileId"],
                Monitored = (bool?)series["monitored"] ?? false,
                NewItems = Text(series["monitorNewItems"]),
                Seasons = SeasonsOf(series).Where(s => (bool?)s["monitored"] ?? false).Select(s => (int)s["seasonNumber"]).ToList()
            };
        }

        public async Task RestoreMonitoringAsync(BackendSettings settings, int seriesId, ShowMonitoring before, IReadOnlyCollection<int> seasons)
        {
            try
            {
                var series = await GetAsync<Newtonsoft.Json.Linq.JObject>(settings, $"series/{seriesId}");
                series["qualityProfileId"] = before.QualityProfileId ?? series["qualityProfileId"];
                series["monitored"] = before.Monitored;
                series["monitorNewItems"] = before.NewItems ?? series["monitorNewItems"];
                await UnmonitorAsync(settings, series, seasons.Except(before.Seasons).ToList());
            }
            catch (BackendException ex) when (ex.InnerException is HttpException { Response.StatusCode: System.Net.HttpStatusCode.NotFound })
            {
                // Nothing left to put back.
            }
        }

        private static IEnumerable<Newtonsoft.Json.Linq.JObject> SeasonsOf(Newtonsoft.Json.Linq.JObject series) =>
            series["seasons"]?.OfType<Newtonsoft.Json.Linq.JObject>() ?? Enumerable.Empty<Newtonsoft.Json.Linq.JObject>();

        // Saves the series with these seasons and their episodes unmonitored: Sonarr keeps both.
        private async Task UnmonitorAsync(BackendSettings settings, Newtonsoft.Json.Linq.JObject series, IReadOnlyCollection<int> seasons)
        {
            var seriesId = (int)series["id"];

            foreach (var season in SeasonsOf(series))
            {
                if (seasons.Contains((int)season["seasonNumber"]))
                {
                    season["monitored"] = false;
                }
            }

            await PutAsync(settings, $"series/{seriesId}", series);

            var episodes = await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, "episode", ("seriesId", seriesId)) ?? new List<Newtonsoft.Json.Linq.JObject>();
            var unmonitor = episodes.Where(e => seasons.Contains((int)e["seasonNumber"])).Select(e => (int)e["id"]).ToList();

            if (unmonitor.Any())
            {
                await PutAsync(settings, "episode/monitor", new { episodeIds = unmonitor, monitored = false });
            }
        }

        public async Task<List<EpisodeInfo>> GetEpisodesAsync(BackendSettings settings, int seriesId)
        {
            try
            {
                var episodes = await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, "episode", ("seriesId", seriesId));

                return (episodes ?? new List<Newtonsoft.Json.Linq.JObject>())
                    .Select(e => new EpisodeInfo((int)e["seasonNumber"], (int)e["episodeNumber"], Date(e["airDateUtc"]), (bool?)e["hasFile"] ?? false, (bool?)e["monitored"] ?? false)
                    {
                        Id = (int?)e["id"] ?? 0,
                        Title = Text(e["title"]),
                        EpisodeFileId = (int?)e["episodeFileId"] is int fileId and > 0 ? fileId : null,
                        Runtime = (int?)e["runtime"] is int minutes and > 0 ? TimeSpan.FromMinutes(minutes) : null
                    })
                    .ToList();
            }
            catch (BackendException ex) when (ex.InnerException is HttpException { Response.StatusCode: System.Net.HttpStatusCode.NotFound })
            {
                return null;
            }
        }

        public async Task<List<EpisodeHistoryEvent>> GetSeasonHistoryAsync(BackendSettings settings, int seriesId, int? seasonNumber)
        {
            var query = new List<(string, object)> { ("seriesId", seriesId) };

            if (seasonNumber is { } season)
            {
                query.Add(("seasonNumber", season));
            }

            var events = await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, "history/series", query.ToArray());

            return (events ?? new List<Newtonsoft.Json.Linq.JObject>()).Select(e => HistoryEventOf(e, "episodeId")).ToList();
        }

        public Task DeleteEpisodeFileAsync(BackendSettings settings, int episodeFileId) => DeleteAsync(settings, $"episodefile/{episodeFileId}");

        public Task SetEpisodeMonitoredAsync(BackendSettings settings, int episodeId, bool monitored) =>
            PutAsync(settings, "episode/monitor", new { episodeIds = new[] { episodeId }, monitored });

        public Task<int> SearchEpisodesAsync(BackendSettings settings, IReadOnlyCollection<int> episodeIds) =>
            StartCommandAsync(settings, new { name = "EpisodeSearch", episodeIds });

        public async Task AddSeasonsAsync(BackendSettings settings, int seriesId, IReadOnlyCollection<int> seasons, bool monitorFuture) =>
            await SearchEachAsync(settings, seriesId, await MonitorAsync(settings, seriesId, seasons, monitorFuture));

        public async Task SearchSeasonsAsync(BackendSettings settings, int seriesId, IReadOnlyCollection<int> seasons, bool monitorFuture)
        {
            await MonitorAsync(settings, seriesId, seasons, monitorFuture);
            await SearchEachAsync(settings, seriesId, seasons);
        }

        private async Task SearchEachAsync(BackendSettings settings, int seriesId, IEnumerable<int> seasons)
        {
            foreach (var season in seasons)
            {
                await PostAsync(settings, "command", new { name = "SeasonSearch", seriesId, seasonNumber = season });
            }
        }

        // Monitors the show and these seasons of it: the ones that weren't before.
        private async Task<List<int>> MonitorAsync(BackendSettings settings, int seriesId, IReadOnlyCollection<int> seasons, bool monitorFuture)
        {
            var series = await GetAsync<Newtonsoft.Json.Linq.JObject>(settings, $"series/{seriesId}");
            var added = new List<int>();

            foreach (var season in SeasonsOf(series))
            {
                if (seasons.Contains((int)season["seasonNumber"]) && !((bool?)season["monitored"] ?? false))
                {
                    season["monitored"] = true;
                    added.Add((int)season["seasonNumber"]);
                }
            }

            series["monitored"] = true;

            if (monitorFuture)
            {
                series["monitorNewItems"] = "all";
            }

            await PutAsync(settings, $"series/{seriesId}", series);

            return added;
        }

        public override async Task<List<MediaLookupResult>> LookupAsync(BackendSettings settings, string term)
        {
            var results = await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, "series/lookup", ("term", term));
            return (results ?? new List<Newtonsoft.Json.Linq.JObject>()).Select(r => Seen(settings, Map(r))).ToList();
        }

        public async Task<MediaLookupResult> LookupTvdbAsync(BackendSettings settings, int tvdbId)
        {
            var series = (await LookupAsync(settings, $"tvdb:{tvdbId}")).FirstOrDefault(r => r.TvdbId == tvdbId);

            // A series already in the library: its id, tags and series type come from the library.
            if (series != null)
            {
                var owned = (await GetAsync<List<Newtonsoft.Json.Linq.JObject>>(settings, "series", ("tvdbId", tvdbId)))?.FirstOrDefault(s => (int?)s["tvdbId"] == tvdbId);

                if (owned != null && (int?)owned["id"] is > 0 && !IsHidden(settings, owned))
                {
                    series.LibraryId = (int)owned["id"];
                    series.TagIds = owned["tags"]?.Select(t => (int)t).ToList() ?? new List<int>();
                    series.SeriesType = Text(owned["seriesType"]);
                    series.QualityProfileId = (int?)owned["qualityProfileId"];
                }
            }

            return series;
        }

        public async Task<int> AddSeriesAsync(BackendSettings settings, MediaLookupResult series, int qualityProfileId, string rootFolder, string seriesType, IReadOnlyCollection<int> seasons, bool monitorFuture, IReadOnlyCollection<int> tags = null, string folderEnding = null)
        {
            var body = Newtonsoft.Json.Linq.JObject.Parse(series.Raw);
            body["qualityProfileId"] = qualityProfileId;
            body["rootFolderPath"] = rootFolder;
            body["seriesType"] = string.IsNullOrWhiteSpace(seriesType) ? "standard" : seriesType.ToLowerInvariant();
            body["monitored"] = true;
            body["seasonFolder"] = true;
            body["monitorNewItems"] = monitorFuture ? "all" : "none";

            var seasonArray = new Newtonsoft.Json.Linq.JArray();

            foreach (var number in (series.HasSpecials ? new[] { 0 } : Array.Empty<int>()).Concat(series.Seasons))
            {
                seasonArray.Add(Newtonsoft.Json.Linq.JObject.FromObject(new { seasonNumber = number, monitored = seasons.Contains(number) }));
            }

            body["seasons"] = seasonArray;
            body["tags"] = new Newtonsoft.Json.Linq.JArray(tags ?? Array.Empty<int>());

            // Sonarr's lookup says what it would call the show's folder.
            if (folderEnding != null)
            {
                body["path"] = FolderPath(rootFolder, Text(body["folder"]) ?? series.TitleSlug, folderEnding);
            }

            // No "monitor" preset: Sonarr then keeps the per-season flags above.
            body["addOptions"] = Newtonsoft.Json.Linq.JObject.FromObject(new { searchForMissingEpisodes = true, searchForCutoffUnmetEpisodes = false, ignoreEpisodesWithFiles = true });

            var response = Newtonsoft.Json.Linq.JObject.Parse(await PostAsync(settings, "series", body));
            return (int)response["id"];
        }

        private static MediaLookupResult Map(Newtonsoft.Json.Linq.JObject json)
        {
            var images = json["images"]?.ToObject<List<ImageResource>>();
            var id = (int?)json["id"];
            var numbers = json["seasons"]?.Select(s => (int)s["seasonNumber"]).ToList() ?? new List<int>();
            var seasons = numbers.Where(n => n > 0).OrderBy(n => n).ToList();
            var tmdbId = (int?)json["tmdbId"];

            return new MediaLookupResult
            {
                Title = (string)json["title"],
                Year = (int?)json["year"] is > 0 ? (int?)json["year"] : null,
                OtherTitles = OtherTitles(json),
                Overview = (string)json["overview"],
                TitleSlug = Text(json["titleSlug"]),
                PosterUrl = Poster(images, (string)json["remotePoster"]),
                TvdbId = (int?)json["tvdbId"],
                TmdbId = tmdbId is > 0 ? tmdbId : null,
                ImdbId = Text(json["imdbId"]),
                LibraryId = id is > 0 ? id : null,
                Seasons = seasons,
                HasSpecials = numbers.Contains(0),
                Continuing = string.Equals((string)json["status"], "continuing", StringComparison.OrdinalIgnoreCase),
                Genres = Genres(json),
                Certification = Text(json["certification"]),
                Runtime = (int?)json["runtime"] is > 0 ? (int?)json["runtime"] : null,
                Network = Text(json["network"]),
                Status = Text(json["status"]),
                Ratings = (double?)json["ratings"]?["value"] is > 0 ? new List<(string, double)> { ("Rating", (double)json["ratings"]["value"]) } : new List<(string, double)>(),
                Votes = (long?)json["ratings"]?["votes"] is > 0 ? (long?)json["ratings"]["votes"] : null,
                FirstAired = Date(json["firstAired"]),
                LastAired = Date(json["lastAired"]),
                EpisodeCount = (int?)json["statistics"]?["totalEpisodeCount"] is > 0 ? (int?)json["statistics"]["totalEpisodeCount"] : null,
                Raw = json.ToString(Newtonsoft.Json.Formatting.None)
            };
        }
    }
}
