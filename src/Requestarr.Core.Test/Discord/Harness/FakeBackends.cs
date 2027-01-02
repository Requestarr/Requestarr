using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Requestarr.Core.Backends;
using Requestarr.Core.Metadata;
using Requestarr.Core.Music;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Discord.Harness
{
    // In-memory Radarr / Sonarr: a lookup catalog, a library, profiles and root folders, and
    // a record of what was added, per instance URL.
    public abstract class FakeArr : IBackendApi
    {
        public record Added(string Url, MediaLookupResult Item, int QualityProfileId, string RootFolder, string SeriesType, IReadOnlyCollection<int> Seasons, bool MonitorFuture, IReadOnlyCollection<int> Tags = null)
        {
            public string FolderEnding { get; init; }
        }

        public string AppName { get; set; }
        public Version Version { get; set; }
        public bool Unreachable { get; set; }
        public bool FailAdds { get; set; }

        // The instance already has the title (added outside Requestarr since the lookup).
        public bool AlreadyAdded { get; set; }

        // What makes the title show up in the library as such an add is refused.
        public Action ShowsUp { get; set; }
        public List<NamedItem> Profiles { get; } = new() { new(1, "Any"), new(4, "HD-1080p") };
        public List<string> RootFolders { get; } = new() { "/data/media" };
        public List<MediaLookupResult> Catalog { get; } = new();
        public List<Added> Adds { get; } = new();

        public Task<BackendStatus> GetStatusAsync(BackendSettings settings) => Run(() => new BackendStatus(AppName, Version));

        public Task<List<NamedItem>> GetQualityProfilesAsync(BackendSettings settings) => Run(() => Profiles.ToList());

        // Upgrades: each profile's qualities and cutoff as the app sends them, each library title's profile, and the
        // profiles titles were moved to.
        public List<Newtonsoft.Json.Linq.JObject> ProfileDetails { get; } = new();
        public Dictionary<int, int> ProfileOf { get; } = new();
        public List<(int ItemId, int ProfileId)> ProfileChanges { get; } = new();

        public Task<List<Newtonsoft.Json.Linq.JObject>> GetQualityProfileDetailsAsync(BackendSettings settings) => Run(() => ProfileDetails.ToList());

        public Task SetQualityProfileAsync(BackendSettings settings, int itemId, int qualityProfileId) => Run(() =>
        {
            ProfileChanges.Add((itemId, qualityProfileId));
            ProfileOf[itemId] = qualityProfileId;
            return true;
        });

        // Upgrades' own profiles: the ones made and removed here (as the apps do, one with a title on it can't be removed), and
        // each library title's files.
        public List<Newtonsoft.Json.Linq.JObject> ProfilesMade { get; } = new();
        public List<int> ProfilesRemoved { get; } = new();
        public Dictionary<int, List<LibraryFile>> FilesOf { get; } = new();
        public bool FailSearches { get; set; }

        public Task<int> CreateQualityProfileAsync(BackendSettings settings, Newtonsoft.Json.Linq.JObject profile) => Run(() =>
        {
            var id = 900 + ProfilesMade.Count;
            var made = (Newtonsoft.Json.Linq.JObject)profile.DeepClone();
            made["id"] = id;
            ProfilesMade.Add(made);
            ProfileDetails.Add(made);
            Profiles.Add(new NamedItem(id, (string)made["name"]));
            return id;
        });

        public Task DeleteQualityProfileAsync(BackendSettings settings, int profileId) => Run(() =>
        {
            if (ProfileOf.ContainsValue(profileId))
            {
                throw new BackendException("500 InternalServerError: the profile is in use");
            }

            ProfilesRemoved.Add(profileId);
            ProfileDetails.RemoveAll(p => (int)p["id"] == profileId);
            Profiles.RemoveAll(p => p.Id == profileId);
            return true;
        });

        public Task<List<LibraryFile>> GetFilesAsync(BackendSettings settings, int itemId) => Run(() =>
        {
            FilesRead.Add(itemId);
            return (FilesOf.GetValueOrDefault(itemId) ?? new List<LibraryFile>()).Select(f => f.OriginalName == null ? f with { OriginalName = ReleaseOf(settings, itemId) } : f).ToList();
        });

        // Files came in as releases of their title, unless a scenario says otherwise.
        private string ReleaseOf(BackendSettings settings, int itemId) =>
            Catalog.Find(c => (c.LibraryId ?? Library.GetValueOrDefault((settings.Url, Key(c)))) == itemId) is { } title ? $"{title.Title}.{title.Year}.1080p.WEB-GROUP".Replace(' ', '.') : null;

        // A profile with one quality as its cutoff: resolution and source as Sonarr and Radarr describe it.
        public static Newtonsoft.Json.Linq.JObject VideoProfile(int id, string name, int resolution, string source, string modifier = null) =>
            Newtonsoft.Json.Linq.JObject.FromObject(new
            {
                id,
                name,
                cutoff = id * 10,
                items = new[] { new { allowed = true, quality = new { id = id * 10, name, resolution, source, modifier } } }
            });

        // Replacing: grabs marked failed, and how each search command stands.
        public List<int> MarkedFailed { get; } = new();
        public bool FailsToBlock { get; set; }
        public bool FailsToDelete { get; set; }
        public Dictionary<int, CommandState> Commands { get; } = new();

        public Task MarkFailedAsync(BackendSettings settings, int historyId) => Run(() =>
        {
            MarkedFailed.Add(historyId);
            return FailsToBlock ? throw new BackendException("The release could not be blocked") : true;
        });

        // Downloads still in the queue, by download ID, and the ones removed and blocked there.
        public HashSet<string> InQueue { get; } = new();
        public List<string> BlockedDownloads { get; } = new();

        public Task<bool> BlockDownloadAsync(BackendSettings settings, int itemId, string downloadId) => Run(() =>
        {
            if (!InQueue.Remove(downloadId))
            {
                return false;
            }

            BlockedDownloads.Add(downloadId);
            return true;
        });

        // Every download in the queue, whichever title it's listed under, and the ones removed and blocked by their queue ID.
        public List<QueuedDownload> Downloads { get; } = new();
        public List<int> BlockedQueued { get; } = new();

        public Task<List<QueuedDownload>> GetDownloadsAsync(BackendSettings settings) => Run(() => Downloads.ToList());

        public Task BlockQueuedAsync(BackendSettings settings, int queueId) => Run(() =>
        {
            Downloads.RemoveAll(d => d.QueueId == queueId);
            BlockedQueued.Add(queueId);
            return true;
        });

        // As the apps' own lookups find titles: by the words, with a year after them or not.
        public Task<List<MediaLookupResult>> LookupAsync(BackendSettings settings, string term) =>
            Run(() => Catalog.Where(c => c.Title.Contains(Regex.Replace(term, @"\s+\d{4}$", string.Empty), StringComparison.OrdinalIgnoreCase)).Select(c => CopyFor(settings, c)).ToList());

        public Task<CommandState> GetCommandAsync(BackendSettings settings, int commandId) => Run(() => Commands.GetValueOrDefault(commandId));

        public Task<List<string>> GetRootFoldersAsync(BackendSettings settings) => Run(() => RootFolders.ToList());

        // Download queue per library item, Requestarr's webhook per instance URL, and monitoring.
        public Dictionary<int, List<QueueEntry>> Queues { get; } = new();
        public Dictionary<string, string> Webhooks { get; } = new();
        public List<string> OwnerConnections { get; } = new() { "Owner's Discord", "Owner's webhook" };
        public bool WebhookUnreachable { get; set; }
        public int WebhookWrites { get; private set; }
        public Dictionary<int, bool> Monitored { get; } = new();
        public bool FailMonitor { get; set; }

        public Task<List<QueueEntry>> GetQueueAsync(BackendSettings settings, int itemId) => Run(() => Queues.GetValueOrDefault(itemId)?.ToList() ?? new List<QueueEntry>());

        public Task<WebhookChange> EnsureWebhookAsync(BackendSettings settings, string name, string url) => Run(() =>
        {
            if (Webhooks.TryGetValue(settings.Url, out var current) && current == url)
            {
                return WebhookChange.Unchanged;
            }

            // The apps try a new connection before they save it.
            if (WebhookUnreachable && !Webhooks.ContainsKey(settings.Url))
            {
                throw new BackendException("Connection refused");
            }

            var change = Webhooks.ContainsKey(settings.Url) ? WebhookChange.Updated : WebhookChange.Created;
            Webhooks[settings.Url] = url;
            WebhookWrites++;
            return change;
        });

        public Task<bool> RemoveWebhookAsync(BackendSettings settings, string name) => Run(() =>
        {
            var removed = Webhooks.Remove(settings.Url);
            WebhookWrites += removed ? 1 : 0;
            return removed;
        });

        public Task<string> TestWebhookAsync(BackendSettings settings, string name) =>
            Run(() => WebhookUnreachable ? $"Unable to send test message: Connection refused ({Webhooks.GetValueOrDefault(settings.Url)})" : null);

        public Task<string> TestWebhookAtAsync(BackendSettings settings, string name, string url) =>
            Run(() => WebhookUnreachable ? $"Unable to send test message: Connection refused ({url})" : null);

        public Task SetMonitoredAsync(BackendSettings settings, int itemId, bool monitored) => Run(() =>
        {
            if (FailMonitor)
            {
                throw new BackendException("Connection refused");
            }

            Monitored[itemId] = monitored;
            return true;
        });

        // Searches the admin asked for (search again), by library item.
        public List<int> Searches { get; } = new();

        public Task SearchAsync(BackendSettings settings, int itemId) => Run(() =>
        {
            if (FailSearches)
            {
                throw new BackendException("Connection refused");
            }

            Searches.Add(itemId);
            return true;
        });

        // What happened to a title's downloads, newest first; each event is for a movie, an episode or an album.
        public Dictionary<int, List<EpisodeHistoryEvent>> TitleHistory { get; } = new();
        public int HistoryReads { get; private set; }

        public Task<List<EpisodeHistoryEvent>> GetHistoryAsync(BackendSettings settings, int itemId) => Run(() =>
        {
            HistoryReads++;
            return HistoryOf(itemId).ToList();
        });

        protected virtual IEnumerable<EpisodeHistoryEvent> HistoryOf(int itemId) => TitleHistory.GetValueOrDefault(itemId) ?? new List<EpisodeHistoryEvent>();

        // A download that failed and left the queue, as the app's history has it.
        public void FailedBefore(int itemId, int partId, DateTime at, string message)
        {
            var events = TitleHistory.TryGetValue(itemId, out var existing) ? existing : TitleHistory[itemId] = new List<EpisodeHistoryEvent>();
            events.Insert(0, new EpisodeHistoryEvent(events.Count + 1, partId, EpisodeHistoryEvents.Failed, $"failed-{events.Count}", "Release", null) { Date = at, Message = message });
        }

        // One download of one part, added to whatever the queue has.
        public void Queue(int itemId, int partId, string downloadId, string trackedStatus = "ok", string trackedState = "downloading", string status = "downloading", long left = 600, string message = null)
        {
            var queue = Queues.TryGetValue(itemId, out var existing) ? existing : Queues[itemId] = new List<QueueEntry>();
            queue.RemoveAll(q => q.PartId == partId && q.DownloadId == downloadId);
            queue.Add(new QueueEntry(null, "Release", status, trackedStatus, trackedState, 1000, left, message) { PartId = partId, DownloadId = downloadId });
        }

        public void Downloading(int itemId, long size = 1000, long left = 600, int? season = null) =>
            Queues[itemId] = new List<QueueEntry> { new(season, "Release", "downloading", "ok", "downloading", size, left, null) };

        public void QueueIssue(int itemId, string status, string trackedStatus, string trackedState, string message, int? season = null) =>
            Queues[itemId] = new List<QueueEntry> { new(season, "Release", status, trackedStatus, trackedState, 1000, 500, message) };

        protected Task<T> Run<T>(Func<T> action)
        {
            if (Unreachable)
            {
                throw new BackendException("Connection refused");
            }

            return Task.FromResult(action());
        }

        protected int Add(BackendSettings settings, MediaLookupResult item, int profile, string root, string seriesType, IReadOnlyCollection<int> seasons, bool future, IReadOnlyCollection<int> tags = null)
        {
            if (FailAdds)
            {
                throw new BackendException("400 BadRequest: validation failed");
            }

            if (AlreadyAdded)
            {
                ShowsUp?.Invoke();
                throw new BackendException("http://radarr-test:7878: HTTP request failed: [400:BadRequest] [POST] [{\"errorMessage\": \"This movie has already been added\"}]");
            }

            Adds.Add(new Added(settings.Url, item, profile, root, seriesType, seasons?.ToList(), future, tags?.ToList() ?? new List<int>()));
            var libraryId = Adds.Count + 100;
            OnAdded(libraryId, seriesType, tags);
            Library[(settings.Url, Key(item))] = libraryId;
            return libraryId;
        }

        // Titles added through an instance are in that instance's library only (a catalog LibraryId
        // means the owner has it everywhere).
        protected Dictionary<(string Url, string Key), int> Library { get; } = new();

        protected MediaLookupResult CopyFor(BackendSettings settings, MediaLookupResult item)
        {
            var copy = Copy(item);

            if (copy != null && !copy.LibraryId.HasValue && Library.TryGetValue((settings.Url, Key(copy)), out var id))
            {
                copy.LibraryId = id;
            }

            return copy;
        }

        private static string Key(MediaLookupResult item) => item switch
        {
            { TvdbId: { } tvdbId } => $"tv{tvdbId}",
            { MusicBrainzId: { } musicBrainzId } => $"music{musicBrainzId}",
            _ => $"movie{item.TmdbId}"
        };

        protected virtual void OnAdded(int libraryId, string seriesType, IReadOnlyCollection<int> tags)
        {
        }

        // Removals: titles deleted (with their files; the fake, like Requestarr, never excludes them).
        public List<(string Url, int Id)> Deletes { get; } = new();
        public bool FailDeletes { get; set; }

        public Task<List<LibraryTitle>> GetLibraryAsync(BackendSettings settings) => Run(() =>
        {
            var library = Catalog.Select(c => (Item: c, Id: c.LibraryId ?? (Library.TryGetValue((settings.Url, Key(c)), out var id) ? id : (int?)null)))
                .Where(x => x.Id.HasValue)
                .Select(x => TitleOf(x.Item, x.Id.Value))
                .ToList();

            return library.Concat(OutsideCatalog(library.Select(t => t.Id).ToHashSet()))
                .Select(t => t with { QualityProfileId = ProfileOf.TryGetValue(t.Id, out var profile) ? profile : null }).ToList();
        });

        // How many times each title's files were read one title at a time.
        public List<int> FilesRead { get; } = new();

        public async Task<List<LibraryPlace>> GetPlacesAsync(BackendSettings settings) => (await GetLibraryAsync(settings))
            .Select(title => (Title: title, Files: FilesOf.GetValueOrDefault(title.Id) ?? new List<LibraryFile>(), Item: Catalog.Find(c => (c.LibraryId ?? Library.GetValueOrDefault((settings.Url, Key(c)))) == title.Id)))
            .Select(t => new LibraryPlace(t.Title, t.Item?.Path, t.Files.Count, t.Files.Sum(f => f.Size))
            {
                OtherTitles = t.Item?.OtherTitles ?? new List<string>(),
                OnlyFile = this is IRadarrApi && t.Files.Count == 1 ? t.Files[0] : null
            }).ToList();

        // Library titles a scenario made up without a catalog entry (a movie only said to be imported).
        protected virtual IEnumerable<LibraryTitle> OutsideCatalog(ISet<int> listed) => Enumerable.Empty<LibraryTitle>();

        public Task<MediaLookupResult> GetItemAsync(BackendSettings settings, int itemId) => Run(() =>
        {
            var item = Catalog.FirstOrDefault(c => (c.LibraryId ?? (Library.TryGetValue((settings.Url, Key(c)), out var id) ? id : null)) == itemId);

            if (item != null && ProfileOf.TryGetValue(itemId, out var profile))
            {
                item.QualityProfileId = profile;
            }

            if (item != null)
            {
                item.Monitored = Monitored.GetValueOrDefault(itemId, true);
            }

            return item;
        });

        public Task DeleteItemAsync(BackendSettings settings, int itemId) => Run(() =>
        {
            if (FailDeletes)
            {
                throw new BackendException("500 InternalServerError: disk is read-only");
            }

            Deletes.Add((settings.Url, itemId));

            foreach (var key in Library.Where(l => l.Key.Url == settings.Url && l.Value == itemId).Select(l => l.Key).ToList())
            {
                Library.Remove(key);
            }

            Catalog.Where(c => c.LibraryId == itemId).ToList().ForEach(c => c.LibraryId = null);
            OnDeleted(itemId);
            return true;
        });

        protected abstract LibraryTitle TitleOf(MediaLookupResult item, int libraryId);

        protected virtual void OnDeleted(int libraryId)
        {
        }

        protected static MediaLookupResult Copy(MediaLookupResult item) => item == null ? null : new MediaLookupResult
        {
            Title = item.Title,
            OtherTitles = item.OtherTitles,
            Year = item.Year,
            Overview = item.Overview,
            PosterUrl = item.PosterUrl,
            TmdbId = item.TmdbId,
            TvdbId = item.TvdbId,
            ImdbId = item.ImdbId,
            MusicBrainzId = item.MusicBrainzId,
            LibraryId = item.LibraryId,
            Seasons = item.Seasons.ToList(),
            HasSpecials = item.HasSpecials,
            Continuing = item.Continuing,
            Genres = item.Genres.ToList(),
            Certification = item.Certification,
            Runtime = item.Runtime,
            Studio = item.Studio,
            Network = item.Network,
            Status = item.Status,
            Ratings = item.Ratings.ToList(),
            Votes = item.Votes,
            FirstAired = item.FirstAired,
            LastAired = item.LastAired,
            InCinemas = item.InCinemas,
            DigitalRelease = item.DigitalRelease,
            PhysicalRelease = item.PhysicalRelease,
            EpisodeCount = item.EpisodeCount,
            Raw = "{}"
        };
    }

    // Sonarr and Radarr: tags, release profiles and each library title's tags, as both keep them, and what versions of a
    // title need: releases to find, titles added only to search for them, and custom formats.
    public abstract class FakeTaggedArr : FakeArr, IEditionApi
    {
        // The releases a search finds, by the title's own ID and season (none for a movie).
        public Dictionary<(int ExternalId, int? Season), List<string>> Releases { get; } = new();
        public List<(string Url, int ItemId, int? Season)> ReleaseSearches { get; } = new();

        // Held until a test lets the search finish; it's done at once otherwise.
        public TaskCompletionSource SearchGate { get; set; }

        // Titles in the app only for a search: added, still there, and taken out again.
        public Dictionary<int, (string Url, int ExternalId, int TagId)> Searched { get; } = new();
        public List<int> SearchedRemoved { get; } = new();
        public Dictionary<string, (int Id, string Pattern)> CustomFormats { get; } = new();

        public Task<int> AddForSearchAsync(BackendSettings settings, MediaLookupResult item, int qualityProfileId, string rootFolder, int tagId) => Run(() =>
        {
            var id = 7000 + Searched.Count + SearchedRemoved.Count;
            Searched[id] = (settings.Url, ExternalIdOf(item).Value, tagId);
            return id;
        });

        // Set to have the app refuse to let such a title go.
        public bool KeepsSearched { get; set; }

        public Task RemoveSearchedAsync(BackendSettings settings, int itemId, int tagId) => Run(() =>
        {
            if (KeepsSearched)
            {
                throw new BackendException("it didn't answer");
            }

            Searched.Remove(itemId);
            SearchedRemoved.Add(itemId);
            return true;
        });

        public async Task<List<string>> SearchReleasesAsync(BackendSettings settings, int itemId, int? season)
        {
            var externalId = Searched.TryGetValue(itemId, out var searched)
                ? searched.ExternalId
                : Catalog.Select(c => CopyFor(settings, c)).Where(c => c.LibraryId == itemId).Select(ExternalIdOf).First().Value;

            ReleaseSearches.Add((settings.Url, itemId, season));

            if (SearchGate != null)
            {
                await SearchGate.Task;
            }

            return await Run(() => Releases.GetValueOrDefault((externalId, season))?.ToList() ?? new List<string>());
        }

        public Task<List<int>> TaggedAsync(BackendSettings settings, int tagId) =>
            Run(() => Searched.Where(s => s.Value.Url == settings.Url && s.Value.TagId == tagId).Select(s => s.Key).ToList());

        public Task<int> EnsureCustomFormatAsync(BackendSettings settings, string name, string pattern) => Run(() =>
        {
            var id = CustomFormats.TryGetValue(name, out var there) ? there.Id : CustomFormats.Count + 1;
            CustomFormats[name] = (id, pattern);
            return id;
        });

        public Task SaveQualityProfileAsync(BackendSettings settings, Newtonsoft.Json.Linq.JObject profile) => Run(() =>
        {
            ProfileDetails.RemoveAll(p => (int)p["id"] == (int)profile["id"]);
            ProfileDetails.Add(profile);
            return true;
        });

        public List<NamedItem> Tags { get; } = new();
        public List<ReleaseProfile> ReleaseProfiles { get; } = new();

        // Each library title's tags, by its library ID.
        public Dictionary<int, List<int>> SeriesTags { get; } = new();
        public int Writes { get; private set; }

        public Task<List<NamedItem>> GetTagsAsync(BackendSettings settings) => Run(() => Tags.ToList());

        public Task<NamedItem> CreateTagAsync(BackendSettings settings, string label) => Run(() =>
        {
            var tag = new NamedItem(Tags.Select(t => t.Id).DefaultIfEmpty(0).Max() + 1, label);
            Tags.Add(tag);
            Writes++;
            return tag;
        });

        public async Task<int> EnsureTagAsync(BackendSettings settings, string label) =>
            ((await GetTagsAsync(settings)).FirstOrDefault(t => t.Name == label) ?? await CreateTagAsync(settings, label)).Id;

        public Task<List<ReleaseProfile>> GetReleaseProfilesAsync(BackendSettings settings) => Run(() => ReleaseProfiles.Select(Clone).ToList());

        public Task<ReleaseProfile> SaveReleaseProfileAsync(BackendSettings settings, ReleaseProfile profile) => Run(() =>
        {
            var saved = Clone(profile);

            if (saved.Id == 0)
            {
                saved.Id = ReleaseProfiles.Select(p => p.Id).DefaultIfEmpty(0).Max() + 1;
            }

            ReleaseProfiles.RemoveAll(p => p.Id == saved.Id);
            ReleaseProfiles.Add(saved);
            Writes++;
            profile.Id = saved.Id;
            return profile;
        });

        public Task<ItemTags> FindTaggedAsync(BackendSettings settings, int externalId) => Run(() =>
        {
            var id = CopyFor(settings, Catalog.FirstOrDefault(c => ExternalIdOf(c) == externalId))?.LibraryId;

            return id.HasValue ? new ItemTags(id.Value, SeriesTags.GetValueOrDefault(id.Value)?.ToList() ?? new List<int>()) : null;
        });

        public Task SetTagsAsync(BackendSettings settings, int itemId, IReadOnlyCollection<int> tags) => Run(() =>
        {
            SeriesTags[itemId] = tags.ToList();
            Writes++;
            return true;
        });

        // The title's own ID in this app: its TheTVDB ID in Sonarr, its TMDB ID in Radarr.
        protected abstract int? ExternalIdOf(MediaLookupResult item);

        protected override void OnAdded(int libraryId, string seriesType, IReadOnlyCollection<int> tags)
        {
            SeriesTags[libraryId] = tags?.ToList() ?? new List<int>();
        }

        // A library title's tags on the lookup's answer, as Sonarr and Radarr give them.
        protected MediaLookupResult WithTags(MediaLookupResult copy)
        {
            if (copy?.LibraryId != null)
            {
                copy.TagIds = SeriesTags.GetValueOrDefault(copy.LibraryId.Value)?.ToList() ?? new List<int>();
            }

            return copy;
        }

        private static ReleaseProfile Clone(ReleaseProfile p) => new()
        {
            Id = p.Id, Name = p.Name, Enabled = p.Enabled, Required = p.Required.ToList(), Ignored = p.Ignored.ToList(), IndexerId = p.IndexerId, Tags = p.Tags.ToList()
        };
    }

    public class FakeRadarr : FakeTaggedArr, IRadarrApi
    {
        // The instances whose file names carry the edition, and the token each got.
        public Dictionary<string, string> NamedWith { get; } = new();

        public Task<bool> NameFilesWithAsync(BackendSettings settings, string token) => Run(() => NamedWith.TryAdd(settings.Url, token));

        // Replacing a movie: each movie's file, its history (newest first), files deleted and movie searches.
        public Dictionary<int, int> MovieFiles { get; } = new();
        public Dictionary<int, List<EpisodeHistoryEvent>> MovieHistory => TitleHistory;
        public List<int> DeletedMovieFiles { get; } = new();
        public List<int> MovieSearches { get; } = new();

        public Task<int?> MovieFileIdAsync(BackendSettings settings, int movieId) => Run(() => MovieFiles.TryGetValue(movieId, out var file) ? file : (int?)null);

        public Task DeleteMovieFileAsync(BackendSettings settings, int movieFileId) => Run(() =>
        {
            if (FailsToDelete)
            {
                throw new BackendException("The file could not be deleted in time");
            }

            DeletedMovieFiles.Add(movieFileId);

            foreach (var movie in MovieFiles.Where(m => m.Value == movieFileId).Select(m => m.Key).ToList())
            {
                MovieFiles.Remove(movie);
            }

            foreach (var (movie, _) in FilesOf.Where(m => m.Value.RemoveAll(f => f.Id == movieFileId) > 0 && m.Value.Count == 0).ToList())
            {
                Files.Remove(movie);
            }

            return true;
        });

        public Task<int> SearchMovieAsync(BackendSettings settings, int movieId) => Run(() =>
        {
            MovieSearches.Add(movieId);
            var id = 800 + MovieSearches.Count;
            Commands[id] = new CommandState(false, false);
            return id;
        });

        public FakeRadarr()
        {
            AppName = "Radarr";
            Version = new Version(5, 20, 0);
            Catalog.Add(new MediaLookupResult
            {
                Title = "Dune", Year = 2021, Overview = "Paul Atreides...", TmdbId = 438631, ImdbId = "tt1160419", PosterUrl = "https://image.example/dune.jpg",
                Genres = new() { "Science Fiction", "Adventure" }, Certification = "PG-13", Runtime = 155, Studio = "Legendary Pictures", Status = "released",
                Ratings = new() { ("IMDb", 8.0), ("TMDB", 7.785), ("Rotten Tomatoes", 83) },
                InCinemas = new DateTime(2021, 9, 15, 0, 0, 0, DateTimeKind.Utc), DigitalRelease = new DateTime(2021, 10, 21, 0, 0, 0, DateTimeKind.Utc), PhysicalRelease = new DateTime(2021, 12, 22, 0, 0, 0, DateTimeKind.Utc)
            });
            Catalog.Add(new MediaLookupResult { Title = "Dune: Part Two", Year = 2024, Overview = "Paul joins the Fremen.", TmdbId = 693134 });
            Catalog.Add(new MediaLookupResult { Title = "Arrival", Year = 2016, Overview = "Linguist.", TmdbId = 329865, LibraryId = 7, HasFile = true });
        }

        public Task<MediaLookupResult> LookupTmdbAsync(BackendSettings settings, int tmdbId) => Run(() => WithTags(CopyFor(settings, Catalog.FirstOrDefault(c => c.TmdbId == tmdbId))));

        public Task<int> AddMovieAsync(BackendSettings settings, MediaLookupResult movie, int qualityProfileId, string rootFolder, IReadOnlyCollection<int> tags = null, string folderEnding = null) =>
            Run(() =>
            {
                var id = Add(settings, movie, qualityProfileId, rootFolder, null, null, false, tags);
                Adds[^1] = Adds[^1] with { FolderEnding = folderEnding };
                return id;
            });

        protected override int? ExternalIdOf(MediaLookupResult item) => item?.TmdbId;

        // Library movies that have a file (imported), and ones removed from the library.
        public HashSet<int> Files { get; } = new();
        public HashSet<int> Gone { get; } = new();

        public Task<bool?> MovieHasFileAsync(BackendSettings settings, int movieId) =>
            Run(() => Gone.Contains(movieId) ? (bool?)null : Files.Contains(movieId));

        protected override LibraryTitle TitleOf(MediaLookupResult item, int libraryId) =>
            new(libraryId, item.Title, item.Year, item.TmdbId, null, item.HasFile || Files.Contains(libraryId), Array.Empty<int>(), Array.Empty<int>(), item.PosterUrl);

        protected override void OnDeleted(int libraryId)
        {
            Files.Remove(libraryId);
            Gone.Add(libraryId);
        }

        // A movie with a file is in the library, as in Radarr, even one a scenario made up without a catalog entry.
        protected override IEnumerable<LibraryTitle> OutsideCatalog(ISet<int> listed) =>
            Files.Where(id => !listed.Contains(id)).Select(id => new LibraryTitle(id, $"Movie {id}", null, null, null, true, Array.Empty<int>(), Array.Empty<int>(), null));

        // Radarr imported it: the file is there and the queue is empty.
        public void Imported(int movieId)
        {
            Files.Add(movieId);
            Queues.Remove(movieId);
        }
    }

    // In-memory Lidarr: artists, Lidarr's own quality profiles and root folder, and its metadata profiles (Standard lets in
    // studio albums only, as Lidarr's does).
    public class FakeLidarr : FakeArr, ILidarrApi
    {
        // Replacing music: each album's tracks, its history (newest first), track files deleted and the albums searched for.
        public Dictionary<int, List<TrackInfo>> Tracks { get; } = new();
        public Dictionary<int, List<EpisodeHistoryEvent>> AlbumHistory { get; } = new();
        public List<int> DeletedTrackFiles { get; } = new();
        public List<int> ReplaceSearches { get; } = new();

        public Task<List<TrackInfo>> GetTracksAsync(BackendSettings settings, int albumId) => Run(() => Tracks.GetValueOrDefault(albumId)?.ToList() ?? new List<TrackInfo>());

        public Task<List<EpisodeHistoryEvent>> GetAlbumHistoryAsync(BackendSettings settings, int artistId, int albumId) =>
            Run(() => AlbumHistory.GetValueOrDefault(albumId)?.ToList() ?? new List<EpisodeHistoryEvent>());

        public Task DeleteTrackFilesAsync(BackendSettings settings, IReadOnlyCollection<int> trackFileIds) => Run(() =>
        {
            DeletedTrackFiles.AddRange(trackFileIds);

            foreach (var album in Tracks.Keys.ToList())
            {
                Tracks[album] = Tracks[album].Select(t => t.TrackFileId is { } file && trackFileIds.Contains(file) ? t with { TrackFileId = null } : t).ToList();
            }

            return true;
        });

        public Task<int> SearchAlbumAsync(BackendSettings settings, int albumId) => Run(() =>
        {
            ReplaceSearches.Add(albumId);
            var id = 900 + ReplaceSearches.Count;
            Commands[id] = new CommandState(false, false);
            return id;
        });

        public FakeLidarr()
        {
            AppName = "Lidarr";
            Version = new Version(3, 1, 6);
            Profiles.Clear();
            Profiles.AddRange(new NamedItem[] { new(1, "Any"), new(2, "Lossless"), new(3, "Standard") });
            RootFolders.Clear();
            RootFolders.Add("/data/music");
        }

        public List<MetadataProfileInfo> MetadataProfiles { get; } = new()
        {
            new(1, "Standard", new[] { "Album" }, new[] { ReleaseKinds.Studio }, new[] { ReleaseKinds.Official }),
            new(2, "None", Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>())
        };

        public Task<List<MetadataProfileInfo>> GetMetadataProfilesAsync(BackendSettings settings) => Run(() => MetadataProfiles.ToList());

        // Every release of each artist (by MusicBrainz ID), as the metadata server lists them.
        public Dictionary<string, List<MusicAlbum>> Discographies { get; } = new();

        // The albums each artist in the library has (by its library ID): what its metadata profile let in.
        public Dictionary<int, List<LibraryAlbum>> Albums { get; } = new();

        // Each artist added and each change of monitored albums, as Requestarr asked for them.
        public List<(int ArtistId, ArtistOptions Options)> ArtistAdds { get; } = new();
        public List<(int ArtistId, IReadOnlyCollection<int> AlbumIds, bool NewReleases)> AlbumMonitors { get; } = new();

        // The quality profile and the metadata profile each artist in the library has, and whether it takes new releases.
        public Dictionary<int, int> ArtistProfiles { get; } = new();
        public Dictionary<int, int> ArtistMetadata { get; } = new();
        public HashSet<int> TakesNewReleases { get; } = new();

        // The MusicBrainz ID of each artist added through Requestarr, by its library ID.
        private readonly Dictionary<int, string> _added = new();

        // Lidarr's quality profiles ranked: Any stops at the lowest quality, Standard at a lossy one, Lossless at lossless.
        public List<QualityRank> QualityRanks { get; } = new() { new(1, "Any", 0, 30), new(2, "Lossless", 30, 30), new(3, "Standard", 10, 25) };

        // Each artist whose files were all deleted, and each artist refreshed.
        public List<int> FilesDeleted { get; } = new();
        public List<int> Refreshed { get; } = new();

        // Each removal of some albums: the artist and the albums' MusicBrainz IDs.
        public List<(int ArtistId, IReadOnlyCollection<string> Albums)> AlbumsDeleted { get; } = new();

        public Task<MediaLookupResult> LookupArtistAsync(BackendSettings settings, string musicBrainzId) => Run(() =>
        {
            var artist = CopyFor(settings, Catalog.FirstOrDefault(c => c.MusicBrainzId == musicBrainzId));

            if (artist?.LibraryId is { } id && ArtistProfiles.TryGetValue(id, out var profile))
            {
                artist.QualityProfileId = profile;
                artist.MetadataProfileId = ArtistMetadata.GetValueOrDefault(id, MetadataProfiles[0].Id);
            }

            return artist;
        });

        public Task<List<MusicAlbum>> GetDiscographyAsync(BackendSettings settings, string musicBrainzId) =>
            Run(() => Discographies.GetValueOrDefault(musicBrainzId)?.ToList() ?? new List<MusicAlbum>());

        public Dictionary<string, string> Pictures { get; } = new();

        public Task<string> GetPictureAsync(BackendSettings settings, string musicBrainzId) => Run(() => Pictures.GetValueOrDefault(musicBrainzId));

        public Task<List<LibraryAlbum>> GetAlbumsAsync(BackendSettings settings, int artistId) =>
            Run(() => Albums.GetValueOrDefault(artistId)?.ToList() ?? new List<LibraryAlbum>());

        // As Lidarr does: the artist's albums are the ones its metadata profile lets in, monitored as asked.
        public Task<int> AddArtistAsync(BackendSettings settings, MediaLookupResult artist, ArtistOptions options) => Run(() =>
        {
            var id = Add(settings, artist, options.QualityProfileId, options.RootFolder, null, null, options.AllAlbums);
            var profile = MetadataProfiles.First(p => p.Id == options.MetadataProfileId);
            var albums = Discographies.GetValueOrDefault(artist.MusicBrainzId) ?? new List<MusicAlbum>();

            ArtistAdds.Add((id, options));
            ArtistProfiles[id] = options.QualityProfileId;
            ArtistMetadata[id] = options.MetadataProfileId;
            _added[id] = artist.MusicBrainzId;

            if (options.AllAlbums)
            {
                TakesNewReleases.Add(id);
            }

            Albums[id] = albums.Where(a => ReleaseKinds.Allows(profile, a))
                .Select((a, i) => new LibraryAlbum((id * 100) + i, a.ForeignId, options.AllAlbums || options.Albums.Contains(a.ForeignId), 0, 10) { Title = a.Title, Year = a.Year })
                .ToList();

            return id;
        });

        public Task MonitorAlbumsAsync(BackendSettings settings, int artistId, IReadOnlyCollection<int> albumIds, bool newReleases) => Run(() =>
        {
            AlbumMonitors.Add((artistId, albumIds.ToList(), newReleases));
            SetMonitored(artistId, albumIds, true);

            if (newReleases)
            {
                TakesNewReleases.Add(artistId);
            }

            return true;
        });

        public Task UnmonitorAlbumsAsync(BackendSettings settings, IReadOnlyCollection<int> albumIds) => Run(() =>
        {
            foreach (var artistId in Albums.Keys.ToList())
            {
                SetMonitored(artistId, albumIds, false);
            }

            return true;
        });

        private void SetMonitored(int artistId, IReadOnlyCollection<int> albumIds, bool monitored) =>
            Albums[artistId] = Albums.GetValueOrDefault(artistId, new List<LibraryAlbum>()).Select(a => albumIds.Contains(a.Id) ? a with { Monitored = monitored } : a).ToList();

        public Task<List<QualityRank>> GetQualityRanksAsync(BackendSettings settings) => Run(() => QualityRanks.ToList());

        public Task<int> WidenMetadataProfileAsync(BackendSettings settings, int profileId, string name, ReleaseKindSet kinds) => Run(() =>
        {
            var from = MetadataProfiles.First(p => p.Id == profileId);
            var id = MetadataProfiles.Max(p => p.Id) + 1;
            MetadataProfiles.Add(new MetadataProfileInfo(id,
                name,
                from.PrimaryTypes.Concat(kinds.PrimaryTypes).ToList(),
                from.SecondaryTypes.Concat(kinds.SecondaryTypes).ToList(),
                from.Statuses.Concat(kinds.Statuses).ToList()));

            return id;
        });

        public Task SetArtistProfilesAsync(BackendSettings settings, int artistId, int? qualityProfileId, int? metadataProfileId) => Run(() =>
        {
            ArtistProfiles[artistId] = qualityProfileId ?? ArtistProfiles.GetValueOrDefault(artistId);
            ArtistMetadata[artistId] = metadataProfileId ?? ArtistMetadata.GetValueOrDefault(artistId, MetadataProfiles[0].Id);
            return true;
        });

        // As Lidarr does: albums its metadata profile now lets in join the list, monitored when it takes new releases.
        public Task RefreshArtistAsync(BackendSettings settings, int artistId) => Run(() =>
        {
            Refreshed.Add(artistId);
            var musicBrainzId = _added.GetValueOrDefault(artistId) ?? Catalog.First(c => c.LibraryId == artistId).MusicBrainzId;
            var profile = MetadataProfiles.First(p => p.Id == ArtistMetadata.GetValueOrDefault(artistId, MetadataProfiles[0].Id));
            var albums = Albums.GetValueOrDefault(artistId, new List<LibraryAlbum>());
            var next = (artistId * 100) + albums.Count;

            foreach (var album in Discographies[musicBrainzId].Where(a => ReleaseKinds.Allows(profile, a) && albums.All(l => l.ForeignId != a.ForeignId)))
            {
                albums.Add(new LibraryAlbum(next++, album.ForeignId, TakesNewReleases.Contains(artistId), 0, 10));
            }

            Albums[artistId] = albums;
            return true;
        });

        // As Lidarr does: the albums unmonitored and their files deleted; the artist and its other albums stay.
        public Task DeleteAlbumsAsync(BackendSettings settings, int artistId, IReadOnlyCollection<string> albums) => Run(() =>
        {
            AlbumsDeleted.Add((artistId, albums));
            Albums[artistId] = Albums.GetValueOrDefault(artistId, new List<LibraryAlbum>())
                .Select(a => albums.Contains(a.ForeignId) ? a with { Monitored = false, TrackFiles = 0 } : a)
                .ToList();
            return true;
        });

        public Task DeleteTrackFilesAsync(BackendSettings settings, int artistId) => Run(() =>
        {
            FilesDeleted.Add(artistId);
            Albums[artistId] = Albums.GetValueOrDefault(artistId, new List<LibraryAlbum>()).Select(a => a with { TrackFiles = 0 }).ToList();
            return true;
        });

        // Each album search, by Lidarr's album IDs.
        public List<IReadOnlyCollection<int>> AlbumSearches { get; } = new();

        public Task SearchAlbumsAsync(BackendSettings settings, IReadOnlyCollection<int> albumIds) => Run(() =>
        {
            AlbumSearches.Add(albumIds.ToList());
            return true;
        });

        // Lidarr imported every track of the album.
        public void AlbumImported(int artistId, string albumId) =>
            Albums[artistId] = Albums[artistId].Select(a => a.ForeignId == albumId ? a with { TrackFiles = a.Tracks } : a).ToList();

        protected override LibraryTitle TitleOf(MediaLookupResult item, int libraryId) =>
            new(libraryId, item.Title, null, null, null, item.HasFile, Array.Empty<int>(), Array.Empty<int>(), item.PosterUrl) { MusicBrainzId = item.MusicBrainzId };
    }

    // The Movie Database stand-in: cast per (type, TMDB ID), and a record of calls.
    public class FakeTmdb : ITmdbClient
    {
        public Dictionary<(ContentType Type, int Id), TmdbDetails> Titles { get; } = new()
        {
            [(ContentType.Tv, 196322)] = new TmdbDetails(new[] { "Joel Edgerton", "Jennifer Connelly", "Alice Braga" }, 9),
            [(ContentType.Tv, 62425)] = new TmdbDetails(new[] { "Marc Bendavid", "Melissa O'Neil", "Anthony Lemke" }, 39),
            [(ContentType.Movie, 438631)] = new TmdbDetails(new[] { "Timothée Chalamet", "Rebecca Ferguson", "Oscar Isaac" }, null)
        };

        public bool Fail { get; set; }
        public int Calls { get; private set; }

        public Task<TmdbDetails> GetAsync(ContentType type, int tmdbId, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Fail ? null : Titles.GetValueOrDefault((type, tmdbId)));
        }

        // No dates here: a title's year comes from the scenario's library.
        public Task<int?> YearAsync(ContentType type, int? tmdbId, int? tvdbId, CancellationToken cancellationToken) => Task.FromResult<int?>(null);
    }

    public class FakeSonarr : FakeTaggedArr, ISonarrApi
    {
        public FakeSonarr()
        {
            AppName = "Sonarr";
            Version = new Version(4, 0, 20);
            Catalog.Add(new MediaLookupResult { Title = "Severance", Year = 2022, Overview = "Work-life balance.", TvdbId = 371980, Seasons = new() { 1, 2 }, Continuing = true });
            Catalog.Add(new MediaLookupResult { Title = "The Long Show", Year = 1990, Overview = "Many seasons.", TvdbId = 100000, Seasons = Enumerable.Range(1, 40).ToList() });

            // A 36-season show and a 1,000-plus-episode anime, for paging through Choose seasons.
            Catalog.Add(new MediaLookupResult { Title = "Thirty Six", Year = 1989, Overview = "Runs forever.", TvdbId = 500036, Seasons = Enumerable.Range(1, 36).ToList(), HasSpecials = true, Continuing = true });
            Catalog.Add(new MediaLookupResult
            {
                Title = "One Piece", Year = 1999, Overview = "Pirates.", TvdbId = 81797, Seasons = Enumerable.Range(1, 22).ToList(), HasSpecials = true, Continuing = true,
                Genres = new() { "Animation", "Anime" }, EpisodeCount = 1122
            });

            // Two shows with the same name; Sonarr already puts the year in the newer one's title.
            Catalog.Add(new MediaLookupResult
            {
                Title = "Dark Matter (2024)", Year = 2024, Overview = "A physicist is abducted into an alternate version of his life.", TvdbId = 425409, TmdbId = 196322, ImdbId = "tt14866304",
                PosterUrl = "https://image.example/dark-matter-2024.jpg", Seasons = new() { 1, 2 }, HasSpecials = true, Continuing = true, Network = "Apple TV",
                Genres = new() { "Drama", "Mystery", "Science Fiction" }, Certification = "TV-MA", Runtime = 54, Status = "continuing",
                Ratings = new() { ("Rating", 7.6) }, Votes = 83949, FirstAired = new DateTime(2024, 5, 8, 0, 0, 0, DateTimeKind.Utc)
            });
            Catalog.Add(new MediaLookupResult
            {
                Title = "Dark Matter", Year = 2015, Overview = "Six people wake up on a derelict spaceship.", TvdbId = 292174, TmdbId = 62425, Seasons = new() { 1, 2, 3 },
                Network = "SYFY", Genres = new() { "Adventure", "Drama" }, Status = "ended", FirstAired = new DateTime(2015, 6, 12, 0, 0, 0, DateTimeKind.Utc), LastAired = new DateTime(2017, 8, 25, 0, 0, 0, DateTimeKind.Utc)
            });
        }

        // Lookups that don't yet show a series added moments ago as in the library, as a switch right after the request
        // that added it once met.
        public bool LookupMissesLibrary { get; set; }

        public Task<MediaLookupResult> LookupTvdbAsync(BackendSettings settings, int tvdbId) => Run(() =>
        {
            var copy = CopyFor(settings, Catalog.FirstOrDefault(c => c.TvdbId == tvdbId));

            if (copy != null && LookupMissesLibrary)
            {
                copy.LibraryId = null;
            }

            if (WithTags(copy)?.LibraryId != null)
            {
                copy.SeriesType = SeriesTypes.GetValueOrDefault(copy.LibraryId.Value);
                copy.QualityProfileId = ProfileOf.TryGetValue(copy.LibraryId.Value, out var profile) ? profile : null;
            }

            return copy;
        });

        public Task<int> AddSeriesAsync(BackendSettings settings, MediaLookupResult series, int qualityProfileId, string rootFolder, string seriesType, IReadOnlyCollection<int> seasons, bool monitorFuture, IReadOnlyCollection<int> tags = null, string folderEnding = null) =>
            Run(() =>
            {
                var id = Add(settings, series, qualityProfileId, rootFolder, seriesType, seasons, monitorFuture, tags);
                Adds[^1] = Adds[^1] with { FolderEnding = folderEnding };
                return id;
            });

        // Library shows whose seasons were searched for again.
        public List<(int SeriesId, List<int> Seasons, bool Future)> SeasonSearches { get; } = new();

        // The seasons of any show nothing looked for until a request asked for them.
        public List<int> UnmonitoredSeasons { get; } = new();
        public List<(int SeriesId, ShowMonitoring Before, List<int> Unmonitored)> Restored { get; } = new();

        // Set to have season searches fail, with the show changed already.
        public bool RefusesSeasonSearch { get; set; }

        public Task SearchSeasonsAsync(BackendSettings settings, int seriesId, IReadOnlyCollection<int> seasons, bool monitorFuture) => Run(() =>
        {
            if (RefusesSeasonSearch)
            {
                throw new BackendException("the search didn't start");
            }

            SeasonSearches.Add((seriesId, seasons.ToList(), monitorFuture));
            return true;
        });

        public Task<ShowMonitoring> GetMonitoringAsync(BackendSettings settings, int seriesId) => Run(() => new ShowMonitoring
        {
            QualityProfileId = ProfileOf.TryGetValue(seriesId, out var profile) ? profile : null,
            Monitored = true,
            Seasons = Catalog.Single(c => c.LibraryId == seriesId).Seasons.Except(UnmonitoredSeasons).ToList()
        });

        public Task RestoreMonitoringAsync(BackendSettings settings, int seriesId, ShowMonitoring before, IReadOnlyCollection<int> seasons) => Run(() =>
        {
            Restored.Add((seriesId, before, seasons.Except(before.Seasons).ToList()));
            return true;
        });

        // Each series' type, as Sonarr keeps it.
        public Dictionary<int, string> SeriesTypes { get; } = new();

        protected override int? ExternalIdOf(MediaLookupResult item) => item?.TvdbId;

        // Episodes per library series (aired or not, with a file or not), and seasons added later.
        public Dictionary<int, List<EpisodeInfo>> Episodes { get; } = new();
        public List<(int SeriesId, List<int> Seasons, bool Future)> SeasonAdds { get; } = new();
        public bool FailSeasonAdds { get; set; }

        public Task<List<EpisodeInfo>> GetEpisodesAsync(BackendSettings settings, int seriesId) =>
            Run(() => Episodes.GetValueOrDefault(seriesId)?.ToList() ?? new List<EpisodeInfo>());

        // Seasons removed: their episode files deleted and the seasons unmonitored.
        public List<(int SeriesId, List<int> Seasons)> SeasonDeletes { get; } = new();

        public Task DeleteSeasonsAsync(BackendSettings settings, int seriesId, IReadOnlyCollection<int> seasons) => Run(() =>
        {
            if (FailDeletes)
            {
                throw new BackendException("500 InternalServerError: disk is read-only");
            }

            SeasonDeletes.Add((seriesId, seasons.ToList()));

            if (Episodes.TryGetValue(seriesId, out var episodes))
            {
                Episodes[seriesId] = episodes.Select(e => seasons.Contains(e.SeasonNumber) ? e with { HasFile = false, Monitored = false, EpisodeFileId = null } : e).ToList();
            }

            return true;
        });

        protected override LibraryTitle TitleOf(MediaLookupResult item, int libraryId)
        {
            var withFiles = Episodes.GetValueOrDefault(libraryId)?.Where(e => e.HasFile).Select(e => e.SeasonNumber).Distinct().OrderBy(n => n).ToList() ?? new List<int>();
            return new LibraryTitle(libraryId, item.Title, item.Year, item.TmdbId, item.TvdbId, withFiles.Any(), item.Seasons.ToList(), withFiles, item.PosterUrl);
        }

        protected override void OnDeleted(int libraryId) => Episodes.Remove(libraryId);

        public Task AddSeasonsAsync(BackendSettings settings, int seriesId, IReadOnlyCollection<int> seasons, bool monitorFuture) => Run(() =>
        {
            if (FailSeasonAdds)
            {
                throw new BackendException("Connection refused");
            }

            SeasonAdds.Add((seriesId, seasons.ToList(), monitorFuture));
            return true;
        });

        // When episodes air, relative to: a test that fixes Requestarr's clock sets the same one here, or episodes
        // "already aired" would be in its future once the real date moves past it.
        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        // A season of a library series: `aired` episodes already aired (the first `withFiles` of them
        // downloaded), plus `upcoming` episodes still to air.
        public void Season(int seriesId, int season, int aired, int withFiles, int upcoming = 0)
        {
            var list = Episodes.TryGetValue(seriesId, out var existing) ? existing : Episodes[seriesId] = new List<EpisodeInfo>();
            list.RemoveAll(e => e.SeasonNumber == season);
            var now = Clock();

            for (var i = 1; i <= aired + upcoming; i++)
            {
                var airs = i <= aired ? now.AddDays(-30 + i) : now.AddDays(i);
                var hasFile = i <= withFiles && i <= aired;
                var id = ++_lastEpisodeId;
                list.Add(new EpisodeInfo(season, i, airs, hasFile, true) { Id = id, Title = $"Chapter {i}", EpisodeFileId = hasFile ? FileIdFor(id) : null });
            }
        }

        // An episode's first file is numbered from its own ID; files Sonarr imports later count on from FirstNewFileId.
        private const int FileIdOffset = 100000;
        private const int FirstNewFileId = 900000;

        private int _lastEpisodeId;
        private int _lastFileId = FirstNewFileId;

        public static int FileIdFor(int episodeId) => episodeId + FileIdOffset;

        // Bad episodes: each season's history (newest first), grabs marked failed, files deleted, episode searches and
        // how their commands stand.
        public Dictionary<(int SeriesId, int Season), List<EpisodeHistoryEvent>> History { get; } = new();
        public List<int> DeletedFiles { get; } = new();
        public List<List<int>> EpisodeSearches { get; } = new();

        protected override IEnumerable<EpisodeHistoryEvent> HistoryOf(int itemId) =>
            base.HistoryOf(itemId).Concat(History.Where(h => h.Key.SeriesId == itemId).SelectMany(h => h.Value));

        public Task<List<EpisodeHistoryEvent>> GetSeasonHistoryAsync(BackendSettings settings, int seriesId, int? seasonNumber) =>
            Run(() => History.Where(h => h.Key.SeriesId == seriesId && (seasonNumber == null || h.Key.Season == seasonNumber)).SelectMany(h => h.Value).ToList());

        // Files that can't be deleted, as one in use.
        public HashSet<int> StuckFiles { get; } = new();

        public Task DeleteEpisodeFileAsync(BackendSettings settings, int episodeFileId) => Run(() =>
        {
            if (FailDeletes || StuckFiles.Contains(episodeFileId))
            {
                throw new BackendException("500 InternalServerError: disk is read-only");
            }

            DeletedFiles.Add(episodeFileId);
            ReplaceEpisode(e => e.EpisodeFileId == episodeFileId, e => e with { HasFile = false, EpisodeFileId = null });
            return true;
        });

        public Task<int> SearchEpisodesAsync(BackendSettings settings, IReadOnlyCollection<int> episodeIds) => Run(() =>
        {
            if (FailSearches)
            {
                throw new BackendException("500 InternalServerError: no indexers available");
            }

            EpisodeSearches.Add(episodeIds.ToList());
            var id = 700 + EpisodeSearches.Count;
            Commands[id] = new CommandState(false, false);
            return id;
        });

        public Task SetEpisodeMonitoredAsync(BackendSettings settings, int episodeId, bool monitored) => Run(() =>
        {
            ReplaceEpisode(e => e.Id == episodeId, e => e with { Monitored = monitored });
            return true;
        });

        // Sonarr stopped monitoring an episode (its "unmonitor deleted episodes" setting).
        public void Unmonitor(int episodeId) => ReplaceEpisode(e => e.Id == episodeId, e => e with { Monitored = false });

        // Sonarr grabbed a release for the episode (a history event after everything before it).
        public void Grab(int seriesId, int season, int episodeId, string release, string downloadId) =>
            AddHistory(seriesId, season, episodeId, EpisodeHistoryEvents.Grabbed, downloadId, release, null);

        // Sonarr imported that download as the episode's file it has now.
        public void Import(int seriesId, int season, int episodeId, string release, string downloadId) =>
            AddHistory(seriesId, season, episodeId, EpisodeHistoryEvents.Imported, downloadId, release, Episodes[seriesId].Single(e => e.Id == episodeId).EpisodeFileId);

        // Newest first, as Sonarr sends it.
        private void AddHistory(int seriesId, int season, int episodeId, string eventType, string downloadId, string release, int? fileId)
        {
            var events = History.TryGetValue((seriesId, season), out var existing) ? existing : History[(seriesId, season)] = new List<EpisodeHistoryEvent>();
            events.Insert(0, new EpisodeHistoryEvent(events.Select(e => e.Id).DefaultIfEmpty(0).Max() + 1, episodeId, eventType, downloadId, release, fileId));
        }

        // A new file for the episode came in.
        public void NewFile(int episodeId) => ReplaceEpisode(e => e.Id == episodeId, e => e with { HasFile = true, EpisodeFileId = ++_lastFileId });

        private void ReplaceEpisode(Func<EpisodeInfo, bool> which, Func<EpisodeInfo, EpisodeInfo> change)
        {
            foreach (var (seriesId, episodes) in Episodes.ToList())
            {
                Episodes[seriesId] = episodes.Select(e => which(e) ? change(e) : e).ToList();
            }
        }

        // Puts a catalog title in the library as if the owner had added it.
        public int AddToLibrary(int tvdbId, string seriesType = "standard", params int[] tags)
        {
            var item = Catalog.Single(c => c.TvdbId == tvdbId);
            item.LibraryId = 900 + (tvdbId % 100);
            SeriesTags[item.LibraryId.Value] = tags.ToList();
            SeriesTypes[item.LibraryId.Value] = seriesType;
            return item.LibraryId.Value;
        }

        protected override void OnAdded(int libraryId, string seriesType, IReadOnlyCollection<int> tags)
        {
            base.OnAdded(libraryId, seriesType, tags);
            SeriesTypes[libraryId] = seriesType;
        }
    }
}
