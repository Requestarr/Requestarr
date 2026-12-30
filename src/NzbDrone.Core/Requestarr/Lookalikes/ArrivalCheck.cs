using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using Requestarr.Core.Admin;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Lookalikes
{
    // Whether what arrives for a title with lookalikes is that title, from the release its app says it came from. One
    // that's plainly another title's is taken out, its release blocked and the title searched for again, as /replace does.
    // One that can't be told stays, and the admins are asked to look.
    public interface IArrivalCheck
    {
        bool IsWatched(Request request);

        // Looks at the title's new files and stuck downloads. True from when one was taken out until Settled says the
        // request shows it.
        Task<bool> CheckAsync(Request request, BackendInstance instance);
        void Settled(Request request);
    }

    public class ArrivalCheck : IArrivalCheck
    {
        public const string CaughtAction = "lookalike.caught";

        private const int NoSeason = -1;

        private static readonly TimeSpan HistoryWithin = TimeSpan.FromMinutes(1);

        private readonly ITitleWatchRepository _watches;
        private readonly IRequestRepository _requests;
        private readonly IBackendService _backends;
        private readonly IRadarrApi _radarr;
        private readonly ISonarrApi _sonarr;
        private readonly Dictionary<ContentType, IReplaceTarget> _targets;
        private readonly IMatchCheck _matches;
        private readonly IEpisodeFlagRepository _flags;
        private readonly IAdminCards _adminCards;
        private readonly IAuditService _audit;
        private readonly Logger _logger;

        public ArrivalCheck(ITitleWatchRepository watches,
                            IRequestRepository requests,
                            IBackendService backends,
                            IRadarrApi radarr,
                            ISonarrApi sonarr,
                            IEnumerable<IReplaceTarget> targets,
                            IMatchCheck matches,
                            IEpisodeFlagRepository flags,
                            IAdminCards adminCards,
                            IAuditService audit,
                            Logger logger)
        {
            _watches = watches;
            _requests = requests;
            _backends = backends;
            _radarr = radarr;
            _sonarr = sonarr;
            _targets = targets.ToDictionary(t => t.Type);
            _matches = matches;
            _flags = flags;
            _adminCards = adminCards;
            _audit = audit;
            _logger = logger;
        }

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        public bool IsWatched(Request request) => WatchOf(request) != null;

        public async Task<bool> CheckAsync(Request request, BackendInstance instance)
        {
            if (WatchOf(request) is not { } watch)
            {
                return false;
            }

            var stuck = await StuckAsync(watch, instance);
            await LookAsync(request, watch, instance, stuck);

            // One the app lists under this title can be a lookalike's, which would read as this one's trouble.
            if (stuck.Exists(d => d.ItemId == watch.ItemId))
            {
                foreach (var (alike, theirs) in RequestedAlike(watch))
                {
                    await LookAsync(alike, theirs, instance, await StuckAsync(theirs, instance));
                }
            }

            return watch.Due.Contains(request.Id);
        }

        public void Settled(Request request)
        {
            if (WatchOf(request) is { } watch && watch.Due.Remove(request.Id))
            {
                _watches.Update(watch);
            }
        }

        // Everything is read and judged before anything is taken out, so a failed read changes nothing and the next check
        // looks again.
        private async Task LookAsync(Request request, TitleWatch watch, BackendInstance instance, IReadOnlyList<QueuedDownload> stuck)
        {
            var api = _backends.ApiFor(instance);
            var files = await api.GetFilesAsync(instance.Config, watch.ItemId);
            var fresh = files.Where(f => !watch.KnownFiles.Contains(f.Id)).ToList();
            NoteLate(watch, files);

            if (fresh.Count == 0 && stuck.Count == 0)
            {
                return;
            }

            var arrivals = new Arrivals(watch, instance, request, await api.GetItemAsync(instance.Config, watch.ItemId));
            var findings = new List<Finding>();

            foreach (var file in fresh)
            {
                findings.Add(await JudgeFileAsync(arrivals, file));
            }

            foreach (var download in stuck)
            {
                findings.Add(await JudgeDownloadAsync(arrivals, download));
            }

            watch.KnownFiles.RemoveAll(known => files.TrueForAll(f => f.Id != known));
            Keep(arrivals, findings.Where(f => f.Verdict is NameVerdict.Own or NameVerdict.Unsure).ToList());

            if (findings.Exists(f => f.Verdict == NameVerdict.Unsure))
            {
                arrivals.Lines.Add(LookalikeText.CheckIt(arrivals.Own));
            }

            foreach (var release in findings.Where(f => f.Verdict == NameVerdict.Other).GroupBy(f => f.Grab.Id))
            {
                await TakeOutAsync(arrivals, release.ToList());
            }

            foreach (var line in arrivals.Lines.Distinct())
            {
                await _adminCards.PostAsync(null, new InteractionReply { Content = line });
            }
        }

        // Looked at once: these aren't judged again.
        private void Keep(Arrivals arrivals, IReadOnlyList<Finding> findings)
        {
            var watch = arrivals.Watch;
            watch.KnownFiles.AddRange(findings.Where(f => f.File != null).Select(f => f.File.Id));
            watch.KnownDownloads.AddRange(findings.Where(f => f.Download != null).Select(f => f.Download.DownloadId));
            _watches.Update(watch);

            // /replace only changes the file: whatever else is wrong with the title is the library check's to find.
            if (findings.Any(f => f.File != null && !IsReplacement(watch, f.File)))
            {
                _matches.Queue(watch.ContentType, watch.BackendId, watch.ItemId);
            }
        }

        // What was asked for with /replace, there since: a show's by its season.
        private bool IsReplacement(TitleWatch watch, LibraryFile file) => _flags.All().Any(f =>
            f.BackendId == watch.BackendId && f.SeriesId == watch.ItemId && f.Flagged <= (file.Added ?? DateTime.MaxValue) &&
            (watch.ContentType != ContentType.Tv || f.SeasonNumber == file.SeasonNumber));

        private async Task<Finding> JudgeFileAsync(Arrivals arrivals, LibraryFile file)
        {
            // Music's apps never take one artist for another; only Plex does.
            if (arrivals.Watch.ContentType == ContentType.Music)
            {
                return new Finding(NameVerdict.Own, file);
            }

            var history = await HistoryAsync(arrivals, file.SeasonNumber);
            var import = ReplaceHistory.ImportOf(history, file.Id, EpisodeHistoryEvents.Imported);

            // The app writes down where a file came from a moment after the file.
            if (import == null && file.Added is { } added && (Clock() - added).Duration() < HistoryWithin)
            {
                return new Finding(null, file);
            }

            var grab = import == null ? null : ReplaceHistory.GrabFor(history, import);
            var verdict = Judge(arrivals, grab?.SourceTitle ?? file.Release, out var meant);

            if (grab != null)
            {
                return new Finding(verdict, file, Meant: meant, Grab: grab);
            }

            // Never taken out without a grab: somebody may have put it there. A download the app has no grab of for this
            // movie was another one's, or came from outside. A show's often do, one an episode, so there its name decides.
            var isItsOwn = verdict == NameVerdict.Own && (import?.DownloadId == null || arrivals.Watch.ContentType == ContentType.Tv);

            return new Finding(isItsOwn ? NameVerdict.Own : NameVerdict.Unsure, file);
        }

        private async Task<Finding> JudgeDownloadAsync(Arrivals arrivals, QueuedDownload download)
        {
            var grab = (await HistoryAsync(arrivals, download.SeasonNumber)).Find(e => ReplaceHistory.IsGrabOf(e, download.DownloadId));

            // One the app grabbed for another title says nothing about this one.
            if (grab == null)
            {
                return new Finding(NameVerdict.Own, Download: download);
            }

            if (Judge(arrivals, grab.SourceTitle, out var meant) == NameVerdict.Other)
            {
                return new Finding(NameVerdict.Other, Download: download, Meant: meant, Grab: grab);
            }

            // Under this title it's stuck for a reason that has nothing to do with its name, which the request's card tells.
            // Under another, the app took it for that one's.
            return new Finding(download.ItemId == arrivals.Watch.ItemId ? NameVerdict.Own : NameVerdict.Unsure, Download: download);
        }

        // The app's own grab says which of two titles with one name it is; nothing in the release's name can. Of the ones
        // with this title's name, only those in the library too can be mixed up with it.
        private static NameVerdict Judge(Arrivals arrivals, string release, out NamedTitle meant)
        {
            var others = arrivals.Watch.Lookalikes.Where(l => l.InLibrary || !TitleNames.SameWords(l.Title, arrivals.Own.Title)).Select(l => l.Named());
            var verdict = TitleNames.Judge(release, arrivals.Own, others, out meant);

            return verdict == NameVerdict.Unsure && TitleNames.SameWords(meant.Title, arrivals.Own.Title) ? NameVerdict.Own : verdict;
        }

        // What came from one release: the files or the waiting download first, then the release blocked, then the search,
        // as /replace. A step that fails is logged and never holds up the next. What couldn't be taken out is tried again
        // by each check, and the admins are asked to look once.
        private async Task TakeOutAsync(Arrivals arrivals, IReadOnlyList<Finding> release)
        {
            var watch = arrivals.Watch;
            var files = release.Where(f => f.File != null).Select(f => f.File.Id).ToList();
            var isRetry = files.Exists(watch.Taking.Contains);
            var parts = new List<EpisodeFlag>();

            if (!await WorksAsync(arrivals, async () => parts = await PartsOfAsync(arrivals, release)))
            {
                return;
            }

            // Saved first: an app can be slow to delete a file, and still do it after the call has timed out.
            watch.Taking = watch.Taking.Union(files).ToList();
            _watches.Update(watch);

            var gone = await DropAllAsync(arrivals, release);

            if (gone.Count == 0 && (isRetry || files.Count == 0))
            {
                return;
            }

            // Taking a waiting download out blocks its release too.
            if (!isRetry && gone.TrueForAll(f => f.Download == null))
            {
                await WorksAsync(arrivals, () => _backends.ApiFor(arrivals.Instance).MarkFailedAsync(arrivals.Instance.Config, release[0].Grab.Id));
            }

            var isSearching = await WorksAsync(arrivals, () => SearchAgainAsync(arrivals, parts));

            if (gone.Count == 0)
            {
                arrivals.Lines.Add(LookalikeText.CheckIt(arrivals.Own));
                return;
            }

            var line = isSearching ? LookalikeText.Caught(arrivals.Own.Title, release[0].Meant) : LookalikeText.CaughtOnly(arrivals.Own.Title, release[0].Meant);
            arrivals.Lines.Add(line);
            _audit.Record(Actor.System, CaughtAction, "backend", arrivals.Instance.Id.ToString(), $"{arrivals.Instance.Name}: {line}");
        }

        // The ones the app took out, saved.
        private async Task<List<Finding>> DropAllAsync(Arrivals arrivals, IReadOnlyList<Finding> release)
        {
            var watch = arrivals.Watch;
            var gone = new List<Finding>();

            foreach (var finding in release)
            {
                if (await WorksAsync(arrivals, () => DropAsync(arrivals, finding)))
                {
                    gone.Add(finding);
                }
            }

            if (gone.Count > 0)
            {
                watch.KnownDownloads.AddRange(gone.Where(f => f.Download != null).Select(f => f.Download.DownloadId));
                watch.Taking.RemoveAll(id => gone.Exists(f => f.File?.Id == id));
                watch.Due = RequestsOf(watch).Select(r => r.Id).ToList();
                _watches.Update(watch);
            }

            return gone;
        }

        // Files whose delete seemed to fail, gone after all: the title's requests show it from here on.
        private void NoteLate(TitleWatch watch, IReadOnlyList<LibraryFile> files)
        {
            if (watch.Taking.RemoveAll(id => files.All(f => f.Id != id)) > 0)
            {
                watch.Due = RequestsOf(watch).Select(r => r.Id).ToList();
                _watches.Update(watch);
            }
        }

        private Task DropAsync(Arrivals arrivals, Finding finding) => finding.File == null
            ? _backends.ApiFor(arrivals.Instance).BlockQueuedAsync(arrivals.Instance.Config, finding.Download.QueueId)
            : _targets[arrivals.Watch.ContentType].DropAsync(arrivals.Instance, new ReplaceReading { FileIds = new[] { finding.File.Id } });

        // The app may not search by itself for what was blocked: that's a setting of its own.
        private async Task SearchAgainAsync(Arrivals arrivals, IReadOnlyList<EpisodeFlag> parts)
        {
            var target = _targets[arrivals.Watch.ContentType];

            if (parts.Count == 0)
            {
                return;
            }

            foreach (var part in parts)
            {
                await target.KeepMonitoredAsync(arrivals.Instance, part);
            }

            await target.SearchAsync(arrivals.Instance, new ReplaceReading { Flag = parts[0], SearchIds = parts.Select(p => p.EpisodeId).ToList() });
        }

        private async Task<bool> WorksAsync(Arrivals arrivals, Func<Task> step)
        {
            try
            {
                await step();
                return true;
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Taking another title's file from {0} on {1}: a step failed", arrivals.Own.Title, arrivals.Instance.Name);
                return false;
            }
        }

        // What a release holds of the title: the movie, or the episodes in its files and those it was grabbed for.
        private async Task<List<EpisodeFlag>> PartsOfAsync(Arrivals arrivals, IReadOnlyList<Finding> release)
        {
            var watch = arrivals.Watch;

            if (watch.ContentType == ContentType.Movie)
            {
                return new List<EpisodeFlag> { new() { ContentType = ContentType.Movie, SeriesId = watch.ItemId, EpisodeMonitored = arrivals.Item?.Monitored ?? true } };
            }

            var files = release.Where(f => f.File != null).Select(f => f.File.Id).ToHashSet();
            var waiting = release.FirstOrDefault(f => f.Download != null)?.Download;
            var grabbed = waiting == null ? new HashSet<int>() : await GrabbedForAsync(arrivals, waiting);

            return (await _sonarr.GetEpisodesAsync(arrivals.Instance.Config, watch.ItemId) ?? new List<EpisodeInfo>())
                .Where(e => grabbed.Contains(e.Id) || (e.EpisodeFileId is { } file && files.Contains(file)))
                .Select(e => new EpisodeFlag { ContentType = watch.ContentType, SeriesId = watch.ItemId, EpisodeId = e.Id, EpisodeMonitored = e.Monitored })
                .ToList();
        }

        // The episodes a download was grabbed for.
        private async Task<HashSet<int>> GrabbedForAsync(Arrivals arrivals, QueuedDownload download)
        {
            var history = await HistoryAsync(arrivals, download.SeasonNumber);

            return history.Where(e => ReplaceHistory.IsGrabOf(e, download.DownloadId)).Select(e => e.EpisodeId).ToHashSet();
        }

        // A season's history (the whole show's for a download the app knows no season of), or a movie's; read once.
        private async Task<List<EpisodeHistoryEvent>> HistoryAsync(Arrivals arrivals, int? season)
        {
            if (!arrivals.Histories.TryGetValue(season ?? NoSeason, out var history))
            {
                var settings = arrivals.Instance.Config;
                history = arrivals.Watch.ContentType == ContentType.Movie
                    ? await _radarr.GetMovieHistoryAsync(settings, arrivals.Watch.ItemId)
                    : await _sonarr.GetSeasonHistoryAsync(settings, arrivals.Watch.ItemId, season);
                arrivals.Histories[season ?? NoSeason] = history;
            }

            return history;
        }

        // Downloads that finished and wait for a person: the app lists this title's under whichever one it took it for.
        private async Task<List<QueuedDownload>> StuckAsync(TitleWatch watch, BackendInstance instance) =>
            watch.ContentType == ContentType.Music
                ? new List<QueuedDownload>()
                : (await _backends.ApiFor(instance).GetDownloadsAsync(instance.Config))
                    .Where(d => d.IsStuck && d.DownloadId != null && !watch.KnownDownloads.Contains(d.DownloadId))
                    .DistinctBy(d => d.DownloadId)
                    .ToList();

        private TitleWatch WatchOf(Request request) =>
            request is { BackendId: { } backendId, ExternalItemId: { } itemId } ? _watches.Find(backendId, itemId) : null;

        private IEnumerable<Request> RequestsOf(TitleWatch watch) =>
            _requests.WithStatus(RequestStatus.Approved).Concat(_requests.WithStatus(RequestStatus.Available)).Where(r => r.BackendId == watch.BackendId && r.ExternalItemId == watch.ItemId);

        // The titles it can be mistaken for that are requested on the same app and watched too, each with one of its requests.
        private List<(Request Request, TitleWatch Watch)> RequestedAlike(TitleWatch watch) =>
            _watches.On(watch.BackendId)
                .Where(w => w.Id != watch.Id)
                .Select(w => (Request: RequestsOf(w).FirstOrDefault(), Watch: w))
                .Where(w => w.Request?.ExternalId is { } id && watch.Lookalikes.Exists(l => l.ExternalId == id))
                .ToList();

        // What came for one title, what it's judged by, and what the admins read about it.
        private sealed record Arrivals(TitleWatch Watch, BackendInstance Instance, Request Request, MediaLookupResult Item)
        {
            // Every name the app knows it by, and the year it has now: a release can be put off after the request.
            public NamedTitle Own { get; } = new(Request.Title, Item?.Year ?? Request.Year, (Item?.OtherTitles ?? new List<string>()).Append(Item?.Title).Where(t => t != null).ToList());
            public Dictionary<int, List<EpisodeHistoryEvent>> Histories { get; } = new();
            public List<string> Lines { get; } = new();
        }

        // What was made of a file or a waiting download; Meant and Grab for one that's another title's. Without a verdict
        // it's too early to say.
        private sealed record Finding(NameVerdict? Verdict, LibraryFile File = null, QueuedDownload Download = null, NamedTitle Meant = null, EpisodeHistoryEvent Grab = null);
    }
}
