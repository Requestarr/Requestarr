using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Instrumentation;
using NzbDrone.Common.Messaging;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.HealthCheck;
using NzbDrone.Core.Localization;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Editions;
using Requestarr.Core.Lookalikes;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Music;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Availability
{
    // What Sonarr / Radarr say about a sent request right now. Complete: everything requested is
    // there (TV: every requested season whose aired episodes all have files). SizeLeft is the
    // bytes still to download, to spot a download that stopped moving.
    public record ProgressSnapshot(bool Complete, IReadOnlyList<int> AvailableSeasons, DownloadProgress Progress, string Detail, long? SizeLeft)
    {
        // How many of the episodes (aired, in the seasons asked for) or albums asked for are there.
        public int Have { get; init; }
        public int Total { get; init; }

        // A show's episodes with a file, in every season (specials when they were asked for), each by its Request.EpisodeKey.
        public IReadOnlyList<int> Episodes { get; init; } = Array.Empty<int>();

        // The parts still missing, and how each one's downloads go.
        public IReadOnlyList<PartWatch> Watched { get; init; } = Array.Empty<PartWatch>();

        // The seasons with more episodes on their way right now.
        public IReadOnlyList<int> SeasonsArriving { get; init; } = Array.Empty<int>();
    }

    public enum WebhookOutcome
    {
        Accepted,
        Ignored,
        Unauthorized,
        UnknownInstance
    }

    // Runs every few minutes; the service decides whether the backup poll is due.
    public class AvailabilityCheckCommand : Command
    {
        public override bool SendUpdatesToClient => false;
    }

    public class AvailabilityWebhooksCheckedEvent : IEvent
    {
    }

    // Why an instance tells Requestarr about downloads the way it does: right away through its webhook, or on the
    // timer because Requestarr's address is empty, the instance can't reach it, the provisioning file says so, or the
    // webhook hasn't been tested yet.
    public static class UpdatesReasons
    {
        public const string RightAway = "rightAway";
        public const string NoAddress = "noAddress";
        public const string Unreachable = "unreachable";
        public const string SetByFile = "setByFile";
        public const string NotChecked = "notChecked";
    }

    public record InstanceUpdates(bool RightAway, string Reason, int PollMinutes);

    // One instance's Connect test of an address for Requestarr: the problem it reported, or none when it got through.
    public record WebhookReach(int Id, string Name, string Implementation, string Problem);

    public interface IAvailabilityService
    {
        // A call from an instance's webhook. The payload only says which title to look at: the
        // state always comes from the instance itself, so a webhook and the poll agree.
        Task<WebhookOutcome> HandleWebhookAsync(int backendId, string token, string eventType, int? tvdbId, int? tmdbId, string musicBrainzId = null);

        Task CheckAllAsync();
        Task CheckAsync(int requestId);

        // Creates, updates or removes Requestarr's webhook on each instance and tests it.
        Task SetUpWebhooksAsync();

        // Instance name -> why its webhook can't be used (polling still covers it).
        IReadOnlyDictionary<string, string> WebhookProblems { get; }

        InstanceUpdates UpdatesFor(BackendInstance instance);

        // Each Sonarr and Radarr that's turned on runs its own Connect test of a webhook to this address, saving
        // nothing, so the admin sees which ones reach it before saving it.
        Task<IReadOnlyList<WebhookReach>> TestAddressAsync(string baseUrl);
    }

    public class AvailabilityService : IAvailabilityService, IExecute<AvailabilityCheckCommand>, IHandleAsync<BackendsCheckedEvent>
    {
        private readonly IRequestRepository _requests;
        private readonly IBackendService _backends;
        private readonly IRadarrApi _radarr;
        private readonly ISonarrApi _sonarr;
        private readonly ILidarrApi _lidarr;
        private readonly IMusicKeyService _musicKeys;
        private readonly IRequestService _requestService;
        private readonly IRequestFeed _feed;
        private readonly IAvailabilitySettingsStore _settings;
        private readonly IConfigFileProvider _config;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IEventAggregator _events;
        private readonly Announcements.IReleaseEnvironment _environment;
        private readonly IBackendRepository _repository;
        private readonly Provisioning.IProvisioningService _provisioning;
        private readonly Imports.IImportSummary _importSummary;
        private readonly Removals.IRemovalProposalRepository _removals;
        private readonly ILookalikeService _lookalikes;
        private readonly IArrivalCheck _arrivals;
        private readonly IMatchCheck _matches;
        private readonly Logger _logger;

        // One check at a time, so a webhook and the poll arriving together report a change once.
        private readonly SemaphoreSlim _lock = new(1, 1);
        private readonly ConcurrentDictionary<string, string> _problems = new();

        // Instance ID -> whether its webhook's last test got through.
        private readonly ConcurrentDictionary<int, bool> _reached = new();
        private DateTime _lastPoll = DateTime.MinValue;

        public AvailabilityService(IRequestRepository requests,
                                   IBackendService backends,
                                   IRadarrApi radarr,
                                   ISonarrApi sonarr,
                                   ILidarrApi lidarr,
                                   IMusicKeyService musicKeys,
                                   IRequestService requestService,
                                   IRequestFeed feed,
                                   IAvailabilitySettingsStore settings,
                                   IConfigFileProvider config,
                                   IDiscordGuildGateway gateway,
                                   IEventAggregator events,
                                   Announcements.IReleaseEnvironment environment,
                                   IBackendRepository repository,
                                   Provisioning.IProvisioningService provisioning,
                                   Imports.IImportSummary importSummary,
                                   Removals.IRemovalProposalRepository removals,
                                   ILookalikeService lookalikes,
                                   IArrivalCheck arrivals,
                                   IMatchCheck matches,
                                   Logger logger)
        {
            _requests = requests;
            _backends = backends;
            _radarr = radarr;
            _sonarr = sonarr;
            _lidarr = lidarr;
            _musicKeys = musicKeys;
            _requestService = requestService;
            _feed = feed;
            _settings = settings;
            _config = config;
            _gateway = gateway;
            _events = events;
            _environment = environment;
            _repository = repository;
            _provisioning = provisioning;
            _importSummary = importSummary;
            _removals = removals;
            _lookalikes = lookalikes;
            _arrivals = arrivals;
            _matches = matches;
            _logger = logger;
        }

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        public IReadOnlyDictionary<string, string> WebhookProblems => _problems;

        public InstanceUpdates UpdatesFor(BackendInstance instance)
        {
            var reason = UpdatesReason(instance);

            return new InstanceUpdates(reason == UpdatesReasons.RightAway, reason, _settings.PollMinutes);
        }

        private string UpdatesReason(BackendInstance instance)
        {
            if (_settings.WebhookUrl == null)
            {
                return UpdatesReasons.NoAddress;
            }

            if (instance.Config.PollingOnly && _provisioning.UsesFile)
            {
                return UpdatesReasons.SetByFile;
            }

            if (!_reached.TryGetValue(instance.Id, out var reached))
            {
                return UpdatesReasons.NotChecked;
            }

            return reached ? UpdatesReasons.RightAway : UpdatesReasons.Unreachable;
        }

        public async Task<IReadOnlyList<WebhookReach>> TestAddressAsync(string baseUrl)
        {
            var results = new List<WebhookReach>();

            foreach (var instance in WebhookInstances())
            {
                string problem;

                try
                {
                    problem = await _backends.ApiFor(instance).TestWebhookAtAsync(instance.Config, WebhookName, WebhookTokens.Url(baseUrl, _config.ApiKey, instance.Id));
                }
                catch (BackendException ex)
                {
                    problem = ex.Message;
                }

                results.Add(new WebhookReach(instance.Id, instance.Name, instance.Implementation, problem == null ? null : CleanseLogMessage.Cleanse(problem)));
            }

            return results;
        }

        private IEnumerable<BackendInstance> WebhookInstances() =>
            _backends.All().Where(b => b.Enable && _backends.ApiFor(b) != null);

        public async Task<WebhookOutcome> HandleWebhookAsync(int backendId, string token, string eventType, int? tvdbId, int? tmdbId, string musicBrainzId = null)
        {
            var instance = _backends.Find(backendId);

            if (instance == null)
            {
                return WebhookOutcome.UnknownInstance;
            }

            if (!WebhookTokens.Matches(_config.ApiKey, backendId, token))
            {
                _logger.Warn("Webhook call for {0} with a wrong token was refused", instance.Name);
                return WebhookOutcome.Unauthorized;
            }

            if (string.Equals(eventType, "Test", StringComparison.OrdinalIgnoreCase))
            {
                _logger.Info("Webhook test from {0} received", instance.Name);
                return WebhookOutcome.Accepted;
            }

            _events.PublishEvent(new Library.AppNewsEvent(instance));

            var (type, id) = instance.Implementation switch
            {
                BackendImplementations.Sonarr => (ContentType.Tv, tvdbId),
                BackendImplementations.Lidarr => (ContentType.Music, ArtistKeyOf(musicBrainzId)),
                _ => (ContentType.Movie, tmdbId)
            };
            var tracked = id.HasValue ? _requests.ForTitle(type, id.Value).Where(r => r.BackendId == backendId && IsChecked(r)).ToList() : new List<Request>();

            if (!tracked.Any())
            {
                return WebhookOutcome.Ignored;
            }

            _logger.Debug("Webhook {0} from {1}: checking {2} request(s)", eventType.ForLog(), instance.Name, tracked.Count);

            foreach (var request in tracked)
            {
                await CheckAsync(request.Id);
            }

            return WebhookOutcome.Accepted;
        }

        private bool IsChecked(Request request) => IsFollowed(request) || (request.Status == RequestStatus.Available && _arrivals.IsWatched(request));

        // Its progress is news for somebody.
        private static bool IsFollowed(Request request) => request.IsTracked || request.IsWatchedForEpisodes;

        // Requestarr's number for the artist a Lidarr webhook names; null when it names none.
        private int? ArtistKeyOf(string musicBrainzId) => string.IsNullOrWhiteSpace(musicBrainzId) ? null : _musicKeys.KeyFor(musicBrainzId);

        public void Execute(AvailabilityCheckCommand message)
        {
            if (Clock() - _lastPoll >= TimeSpan.FromMinutes(_settings.PollMinutes))
            {
                CheckAllAsync().GetAwaiter().GetResult();
            }
        }

        public async Task CheckAllAsync()
        {
            // Without Discord nobody could be told; the next poll picks the change up.
            if (!_gateway.IsConnected)
            {
                return;
            }

            _lastPoll = Clock();

            try
            {
                foreach (var request in _requests.WithStatus(RequestStatus.Approved).Concat(_requests.WithStatus(RequestStatus.Available)).Where(IsChecked))
                {
                    await CheckAsync(request.Id);
                }

                await CheckLibrariesAsync();
                await _matches.CheckAsync();
                await _feed.CatchUpAsync();
            }
            finally
            {
                await SumUpImportsAsync();
            }
        }

        // The library check, the same for every app: an Available title its instance no longer has (deleted there by hand,
        // or moved by hand to another instance of the app) ends as removed, so a later request for it is a new one, sent
        // where requests for it go now. Only the instance's own list of its titles closes anything: one that can't be
        // reached, or answers with no titles at all (an app set up again, or a proxy's empty answer), closes nothing, and
        // the next poll looks again. A title with a removal under way is left to that removal, which may be waiting for an
        // admin to delete it by hand. An app type is checked once its connection is there (IBackendService.ApiFor), since
        // every connection lists its library. The same list tells which titles there can be mistaken for each other, for the
        // ones still on their way too (KeepApartAsync).
        private async Task CheckLibrariesAsync()
        {
            var sent = _requests.WithStatus(RequestStatus.Available).Concat(_requests.WithStatus(RequestStatus.Approved)).Where(r => r.BackendId.HasValue);

            foreach (var onInstance in sent.GroupBy(r => r.BackendId.Value).ToList())
            {
                var instance = _backends.Find(onInstance.Key);

                if (instance is { IsDeleted: false, Enable: true } && _backends.ApiFor(instance) is { } api)
                {
                    await CheckLibraryAsync(instance, api, onInstance.Select(r => r.Id).ToList());
                }
            }
        }

        private async Task CheckLibraryAsync(BackendInstance instance, IBackendApi api, IReadOnlyList<int> requestIds)
        {
            await _lock.WaitAsync();

            try
            {
                var library = await api.GetLibraryAsync(instance.Config);

                if (library.Count == 0)
                {
                    _logger.Debug("{0} answered with no titles; nothing is closed", instance.Name);
                    return;
                }

                // Read again under the lock: a webhook's check may have changed one meanwhile.
                foreach (var request in requestIds.Select(_requests.Find).Where(r => r?.Status == RequestStatus.Available && !InLibrary(r, library) && !BeingRemoved(r)))
                {
                    _logger.Info("{0} is no longer in {1}: request {2} ends as removed", request.Label, instance.Name, request.Id);
                    await _requestService.CloseGoneFromLibraryAsync(request, instance.Name);
                }

                await _lookalikes.KeepApartAsync(instance, library);
            }
            catch (BackendException ex)
            {
                _logger.Debug(ex, "Reading {0}'s titles failed; the next poll looks again", instance.Name);
            }
            finally
            {
                _lock.Release();
            }
        }

        // By the title's own ID (TheTVDB's for a show, The Movie Database's for a movie, MusicBrainz's for an artist: a title
        // deleted and added again by hand has a new number in its app) or by its number there (a show TheTVDB merged into
        // another keeps its number). One with neither can't be told apart, so it's never closed.
        private static bool InLibrary(Request request, IReadOnlyCollection<LibraryTitle> library)
        {
            if (request.ContentType == ContentType.Music)
            {
                return request.MusicBrainzId == null
                    ? !request.ExternalItemId.HasValue || library.Any(t => t.Id == request.ExternalItemId)
                    : library.Any(t => t.Id == request.ExternalItemId || string.Equals(t.MusicBrainzId, request.MusicBrainzId, StringComparison.OrdinalIgnoreCase));
            }

            var ownId = OwnId(request.ContentType, request.TvdbId, request.TmdbId);

            if (!ownId.HasValue && !request.ExternalItemId.HasValue)
            {
                return true;
            }

            return library.Any(t => t.Id == request.ExternalItemId || (ownId.HasValue && OwnId(request.ContentType, t.TvdbId, t.TmdbId) == ownId));
        }

        // A type without an ID of its own here is matched by its number in its app only.
        private static int? OwnId(ContentType type, int? tvdbId, int? tmdbId) => type switch
        {
            ContentType.Tv => tvdbId,
            ContentType.Movie => tmdbId,
            _ => null
        };

        private bool BeingRemoved(Request request) => _removals.ForRequest(request.Id).Any(p => p.IsOpen);

        private async Task SumUpImportsAsync()
        {
            await _lock.WaitAsync();

            try
            {
                await _importSummary.PostAsync();
            }
            finally
            {
                _lock.Release();
            }
        }

        public async Task CheckAsync(int requestId)
        {
            await _lock.WaitAsync();

            try
            {
                var request = _requests.Find(requestId);
                var instance = request == null ? null : _backends.Find(request.BackendId ?? 0);

                if (request == null || !IsChecked(request) || instance == null || !instance.Enable || !_gateway.IsConnected)
                {
                    return;
                }

                var isTakenOut = await _arrivals.CheckAsync(request, instance);

                if (!isTakenOut && !IsFollowed(request))
                {
                    return;
                }

                if (await EvaluateAsync(request, instance) is not { } snapshot)
                {
                    return;
                }

                if (isTakenOut && !snapshot.Complete)
                {
                    await _requestService.ReopenAsync(request, snapshot);
                }
                else
                {
                    await _requestService.ApplyProgressAsync(request, snapshot);
                }

                if (isTakenOut)
                {
                    _arrivals.Settled(request);
                }
            }
            catch (BackendException ex)
            {
                _logger.Debug(ex, "Availability check for request {0} failed; the next poll tries again", requestId);
            }
            finally
            {
                _lock.Release();
            }
        }

        public async Task<ProgressSnapshot> EvaluateAsync(Request request, BackendInstance instance)
        {
            var itemId = request.ExternalItemId.Value;
            var queue = await _backends.ApiFor(instance).GetQueueAsync(instance.Config, itemId);

            if (request.ContentType == ContentType.Movie)
            {
                var hasFile = await _radarr.MovieHasFileAsync(instance.Config, itemId);

                if (hasFile == null)
                {
                    return null;
                }

                return hasFile.Value
                    ? new ProgressSnapshot(true, Array.Empty<int>(), DownloadProgress.Imported, null, null)
                    : await JudgeAsync(request, instance, new[] { new MissingPart(itemId, request.Label) }, queue, Array.Empty<int>());
            }

            if (request.ContentType == ContentType.Music)
            {
                return await EvaluateMusicAsync(request, instance, itemId, queue);
            }

            return await EvaluateShowAsync(request, instance, itemId, queue);
        }

        private async Task<ProgressSnapshot> EvaluateShowAsync(Request request, BackendInstance instance, int itemId, List<QueueEntry> queue)
        {
            var episodes = await _sonarr.GetEpisodesAsync(instance.Config, itemId);

            if (episodes == null)
            {
                return null;
            }

            var now = Clock();
            var aired = request.Seasons
                .Select(s => (Season: s, Episodes: episodes.Where(e => e.SeasonNumber == s && e.AirDateUtc.HasValue && e.AirDateUtc <= now).ToList()))
                .Where(s => s.Episodes.Any())
                .ToList();
            var available = aired.Where(s => s.Episodes.All(e => e.HasFile)).Select(s => s.Season).OrderBy(s => s).ToList();

            var asked = episodes.Where(e => request.Seasons.Contains(e.SeasonNumber)).ToList();
            var have = asked.Count(e => e.AirDateUtc <= now && e.HasFile);
            var total = asked.Count(e => e.AirDateUtc <= now);

            // A version that takes the place of what the show has: a season's files from before it don't count, nor while
            // more of the season is on its way. Which of its episodes are the new version isn't known, so there's no count.
            var isReplacing = EditionReplacement.IsAsked(instance, request.ContentType, request.Edition);

            var missing = asked.Where(e => !e.HasFile);

            if (isReplacing)
            {
                var files = await _backends.ApiFor(instance).GetFilesAsync(instance.Config, itemId);
                available = available.Where(s => !queue.Any(q => q.SeasonNumber == null || q.SeasonNumber == s) && EditionReplacement.HasArrived(request, s, files)).ToList();
                missing = asked.Where(e => !available.Contains(e.SeasonNumber) && !EditionReplacement.HasArrived(request, e, files));
                (have, total) = (0, 0);
            }

            // Seasons that haven't aired yet don't hold a request back; it needs something aired.
            var isComplete = aired.Any() && available.Count == aired.Count;
            var snapshot = isComplete
                ? new ProgressSnapshot(true, available, DownloadProgress.Imported, null, null)
                : await JudgeAsync(request, instance, MissingEpisodes(missing, queue, now), queue, available);
            var withFiles = episodes.Where(e => e.HasFile).ToList();

            return snapshot with
            {
                Have = have,
                Total = total,
                Episodes = withFiles.Where(e => e.SeasonNumber > 0 || request.Seasons.Contains(0)).Select(e => Request.EpisodeKey(e.SeasonNumber, e.EpisodeNumber)).ToList(),
                SeasonsArriving = queue.Where(q => DownloadJudge.IsOnItsWay(q) && withFiles.All(e => e.Id != q.PartId)).Select(q => q.SeasonNumber).OfType<int>().Distinct().ToList()
            };
        }

        // An artist's request is there when every album it asked for (every monitored album, for all albums) has all its
        // tracks; the albums complete so far are its available part, by their numbers.
        private async Task<ProgressSnapshot> EvaluateMusicAsync(Request request, BackendInstance instance, int artistId, List<QueueEntry> queue)
        {
            var albums = await _lidarr.GetAlbumsAsync(instance.Config, artistId);
            var complete = new HashSet<string>(albums.Where(a => a.Complete).Select(a => a.ForeignId), StringComparer.OrdinalIgnoreCase);

            // An album asked for that Lidarr doesn't hold yet counts as missing, not as done.
            var wanted = request.AllSeasons ? albums.Where(a => a.Monitored).Select(a => a.ForeignId).ToList() : request.Albums.Select(a => a.ForeignId).ToList();
            var available = wanted.Where(complete.Contains).Select(_musicKeys.KeyFor).OrderBy(k => k).ToList();

            var snapshot = wanted.Any() && available.Count == wanted.Count
                ? new ProgressSnapshot(true, available, DownloadProgress.Imported, null, null)
                : await JudgeAsync(request, instance, MissingAlbums(albums, wanted), queue, available);

            return snapshot with { Have = available.Count, Total = wanted.Count };
        }

        // Of the episodes that aren't there yet, those Sonarr looks for, as they're out, or is downloading already.
        private static List<MissingPart> MissingEpisodes(IEnumerable<EpisodeInfo> notThere, IReadOnlyCollection<QueueEntry> queue, DateTime now)
        {
            var downloading = queue.Select(q => q.PartId).ToHashSet();

            return notThere
                .Where(e => (e.Monitored && e.AirDateUtc <= now) || downloading.Contains(e.Id))
                .Select(e => new MissingPart(e.Id, $"S{e.SeasonNumber}E{e.EpisodeNumber}", e.SeasonNumber))
                .ToList();
        }

        // One Lidarr doesn't hold yet has no number there, and no downloads either.
        private static List<MissingPart> MissingAlbums(IEnumerable<LibraryAlbum> albums, IReadOnlyCollection<string> wanted) =>
            albums.Where(a => !a.Complete && wanted.Contains(a.ForeignId, StringComparer.OrdinalIgnoreCase)).Select(a => new MissingPart(a.Id, a.Label)).ToList();

        private async Task<ProgressSnapshot> JudgeAsync(Request request, BackendInstance instance, IReadOnlyList<MissingPart> missing, IReadOnlyList<QueueEntry> queue, IReadOnlyList<int> available)
        {
            var now = Clock();
            var history = new List<EpisodeHistoryEvent>();

            if (request.IsTracked && DownloadJudge.AsksHistory(request, missing, queue, now))
            {
                history = await HistoryAsync(request, instance);
                request.HistoryAsked = now;
            }

            return DownloadJudge.Judge(request, missing, queue, history, available, now);
        }

        // Only says more about a failure: without it, the rest of the check still counts.
        private async Task<List<EpisodeHistoryEvent>> HistoryAsync(Request request, BackendInstance instance)
        {
            try
            {
                return await _backends.ApiFor(instance).GetHistoryAsync(instance.Config, request.ExternalItemId.Value);
            }
            catch (BackendException ex)
            {
                _logger.Debug(ex, "Request {0}: its history on {1} could not be read", request.Id, instance.Name);
                return new List<EpisodeHistoryEvent>();
            }
        }

        public async Task SetUpWebhooksAsync()
        {
            var baseUrl = _settings.WebhookUrl;
            var instances = WebhookInstances().ToList();

            // One that was removed, renamed or turned off since has nothing to warn about.
            foreach (var gone in _problems.Keys.Except(instances.Select(i => i.Name)).ToList())
            {
                _problems.TryRemove(gone, out _);
            }

            foreach (var instance in instances)
            {
                try
                {
                    await SetUpWebhookAsync(instance, baseUrl);
                }
                catch (WebhookNameTakenException ex)
                {
                    _problems[instance.Name] = ex.Message;
                }
                catch (BackendException ex)
                {
                    _logger.Debug(ex, "Webhook setup on {0} failed", instance.Name);
                }
            }

            _events.PublishEvent(new AvailabilityWebhooksCheckedEvent());
        }

        // This Requestarr's connection in Sonarr and Radarr: "Requestarr Beta (availability)" on beta.
        private string WebhookName => ArrApiBase.WebhookNameFor(_environment.IconSet);

        // One instance: polling only (or no address for Requestarr) removes the webhook; otherwise
        // it's created or updated and tested, and a failed test is recorded as a problem.
        private async Task SetUpWebhookAsync(BackendInstance instance, string baseUrl)
        {
            var api = _backends.ApiFor(instance);

            if (baseUrl == null || (instance.Config.PollingOnly && !await LeavesPollingAsync(instance, api, baseUrl)))
            {
                _problems.TryRemove(instance.Name, out _);

                // Saved as timer only and still can't reach Requestarr: that's why it's on the timer.
                if (baseUrl != null && !_provisioning.UsesFile)
                {
                    _reached[instance.Id] = false;
                }
                else
                {
                    _reached.TryRemove(instance.Id, out _);
                }

                if (await api.RemoveWebhookAsync(instance.Config, WebhookTokens.For(_config.ApiKey, instance.Id)))
                {
                    _logger.Info("Removed Requestarr's webhook from {0} (polling only)", instance.Name);
                }

                return;
            }

            var error = await SaveWebhookAsync(instance, api, WebhookTokens.Url(baseUrl, _config.ApiKey, instance.Id));
            _reached[instance.Id] = error == null;

            if (error == null)
            {
                _problems.TryRemove(instance.Name, out _);
                return;
            }

            _problems[instance.Name] = Requestarr.Core.Discord.DiscordText.WebhookUnreachable(baseUrl, CleanseLogMessage.Cleanse(error), _settings.PollMinutes);
            _logger.Warn("{0} can't reach Requestarr at {1}; polling every {2} minutes covers it", instance.Name, baseUrl, _settings.PollMinutes);
        }

        // Saves the webhook and tests it: why the instance can't reach Requestarr, or null when it can. An instance tries
        // the address before it saves a new one, and saves nothing when that fails, so the test says why.
        private async Task<string> SaveWebhookAsync(BackendInstance instance, IBackendApi api, string url)
        {
            try
            {
                var change = await api.EnsureWebhookAsync(instance.Config, WebhookName, url);

                if (change != WebhookChange.Unchanged)
                {
                    _logger.Info("{0} Requestarr's webhook on {1}", change, instance.Name);
                }

                return await api.TestWebhookAsync(instance.Config, WebhookTokens.For(_config.ApiKey, instance.Id));
            }
            catch (BackendException ex) when (ex is not WebhookNameTakenException)
            {
                var error = await api.TestWebhookAtAsync(instance.Config, WebhookName, url);

                if (error == null)
                {
                    throw;
                }

                return error;
            }
        }

        // An instance saved with "check on a timer only" before Requestarr chose that itself: once its own Connect test
        // reaches Requestarr, it's switched to updates right away. A provisioning file's choice (dev and QA) stays.
        private async Task<bool> LeavesPollingAsync(BackendInstance instance, IBackendApi api, string baseUrl)
        {
            if (_provisioning.UsesFile || await api.TestWebhookAtAsync(instance.Config, WebhookName, WebhookTokens.Url(baseUrl, _config.ApiKey, instance.Id)) != null)
            {
                return false;
            }

            instance.Config.PollingOnly = false;
            _repository.Update(instance);
            _logger.Info("{0} reaches Requestarr now: its downloads are reported right away", instance.Name);

            return true;
        }

        public void HandleAsync(BackendsCheckedEvent message) => SetUpWebhooksAsync().GetAwaiter().GetResult();
    }

    [CheckOn(typeof(AvailabilityWebhooksCheckedEvent))]
    public class WebhookHealthCheck : HealthCheckBase
    {
        private readonly IAvailabilityService _availability;

        public WebhookHealthCheck(IAvailabilityService availability, ILocalizationService localizationService)
            : base(localizationService)
        {
            _availability = availability;
        }

        public override HealthCheck Check()
        {
            var problems = _availability.WebhookProblems;

            if (!problems.Any())
            {
                return new HealthCheck(GetType());
            }

            var message = string.Join("; ", problems.Select(p => $"{p.Key}: {p.Value}"));

            return new HealthCheck(GetType(), HealthCheckResult.Warning, HealthCheckReason.WebhookUnreachable, message, "#49-downloads-and-availability");
        }
    }
}
