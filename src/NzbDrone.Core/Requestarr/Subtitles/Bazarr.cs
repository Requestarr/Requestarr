using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentValidation.Results;
using NzbDrone.Core.ThingiProvider;
using Requestarr.Core.Users;

namespace Requestarr.Core.Subtitles
{
    // Bazarr as the subtitle app. It takes a search and answers at once, so what came of it is read back: its job queue says
    // when the searches are over, and a video's history says what it got.
    public class Bazarr : ISubtitleApp
    {
        // How often a read is tried before it counts as failed.
        private const int ReadAttempts = 5;

        // How often the job queue is read, and how long a batch of searches (up to a whole season) may take before the ones
        // still running count as not found.
        private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan WaitAtMost = TimeSpan.FromMinutes(30);

        private readonly IBazarrApi _api;

        public Bazarr(IBazarrApi api)
        {
            _api = api;
        }

        // Tests don't wait.
        public Func<TimeSpan, Task> Pause { get; set; } = Task.Delay;

        public string Name => nameof(Bazarr);

        public Type ConfigContract => typeof(BazarrSettings);

        public ProviderMessage Message => null;

        public ProviderDefinition Definition { get; set; }

        public IEnumerable<ProviderDefinition> DefaultDefinitions
        {
            get
            {
                yield return new SubtitleAppDefinition { Name = Name, Implementation = Name, Settings = new BazarrSettings() };
            }
        }

        private BazarrSettings Settings => (BazarrSettings)Definition.Settings;

        public SubtitleDefaults Defaults => new(Settings.DefaultLanguage, Settings.DefaultType);

        public Task<IReadOnlyList<SubtitleLanguage>> LanguagesAsync() => _api.LanguagesAsync(Settings);

        public ValidationResult Test()
        {
            try
            {
                _api.VersionAsync(Settings).GetAwaiter().GetResult();
                return HasJobs() ? new ValidationResult() : Wrong(nameof(BazarrSettings.Url), SubtitleText.TooOld(Settings.Url));
            }
            catch (SubtitleException ex)
            {
                return Wrong(ex is SubtitleKeyException ? nameof(BazarrSettings.ApiKey) : nameof(BazarrSettings.Url), ex.Message);
            }
        }

        private static ValidationResult Wrong(string field, string message) => new(new[] { new ValidationFailure(field, message) });

        // An older Bazarr answers for its version but has no job list to say when a search is over.
        private bool HasJobs()
        {
            try
            {
                _api.JobsAsync(Settings).GetAwaiter().GetResult();
                return true;
            }
            catch (SubtitleException)
            {
                return false;
            }
        }

        public object RequestAction(string stage, IDictionary<string, string> query) => stage switch
        {
            BazarrActions.Languages => Options(KnownLanguages().Select(l => (l.Code, l.Name))),
            BazarrActions.Types => Options(SubtitleTypes.Choices.Select(t => (t.Key, t.Name))),
            _ => null
        };

        public async Task<SubtitleOutcome> FetchAsync(SubtitleOrder order)
        {
            var title = await _api.TitleAsync(Settings, order.Type, order.TitleId);

            // Its IDs come from the one app of each kind it's linked to: another connection's title can have the same one.
            if (title == null || !IsSame(title, order))
            {
                return Nothing(order, SubtitleText.NotInApp(order.Title, Definition.Name));
            }

            if (!title.HasProfile)
            {
                return Nothing(order, SubtitleText.NoProfile(order.Title, Definition.Name));
            }

            var videos = order.Type == ContentType.Movie
                ? new List<BazarrVideo> { new(order.TitleId, null) }
                : order.Episodes.Select(e => new BazarrVideo(order.TitleId, e)).ToList();
            var results = new List<SubtitleResult>();
            string problem = null;

            // One kind at a time, as Bazarr takes them. What's already in counts, whatever goes wrong after it.
            foreach (var kind in order.Kinds)
            {
                try
                {
                    var (found, wrong) = await SearchAsync(videos, title, order.Language, kind);
                    results.Add(new SubtitleResult(kind, found, videos.Count));
                    problem ??= wrong;
                }
                catch (SubtitleException ex) when (results.Any(r => r.Found > 0))
                {
                    results.Add(new SubtitleResult(kind, 0, videos.Count));
                    problem ??= ex.Message;
                }
            }

            return new SubtitleOutcome(results, problem);
        }

        private static bool IsSame(BazarrTitle title, SubtitleOrder order) =>
            string.IsNullOrEmpty(title.ExternalId) || string.IsNullOrEmpty(order.ExternalId)
                ? string.Equals(title.Title, order.Title, StringComparison.OrdinalIgnoreCase)
                : title.ExternalId == order.ExternalId;

        private static SubtitleOutcome Nothing(SubtitleOrder order, string problem) =>
            new(order.Kinds.Select(k => new SubtitleResult(k, 0, Math.Max(order.Episodes.Count, 1))).ToList(), problem);

        // How many of the videos got this kind, and what went wrong in Bazarr, if anything did.
        private async Task<(int Found, string Problem)> SearchAsync(IReadOnlyList<BazarrVideo> videos, BazarrTitle title, string language, SubtitleKind kind)
        {
            var before = new Dictionary<BazarrVideo, int>();

            foreach (var video in videos)
            {
                before[video] = (await PatientlyAsync(() => _api.DownloadsAsync(Settings, video))).Count;
            }

            var newestJob = (await PatientlyAsync(() => _api.JobsAsync(Settings))).Select(j => j.Id).DefaultIfEmpty(0).Max();

            foreach (var video in videos)
            {
                await _api.SearchAsync(Settings, video, language, kind);
            }

            var problem = await WaitAsync(newestJob, title.Title);
            var found = 0;

            foreach (var video in videos)
            {
                var now = await PatientlyAsync(() => _api.DownloadsAsync(Settings, video));

                if (now.Take(now.Count - before[video]).Any(d => d.Is(language, kind)))
                {
                    found++;
                }
            }

            return (found, problem);
        }

        // Until every search queued since newestJob is over, and any still open from before that may be for this title (Bazarr
        // doesn't queue the same one twice). A finished job leaves the list after a while, which counts as over. What went
        // wrong: a search for this title failed, or they weren't over in time.
        private async Task<string> WaitAsync(int newestJob, string title)
        {
            HashSet<int> ours = null;
            var failed = false;

            for (var waited = TimeSpan.Zero; waited < WaitAtMost; waited += CheckEvery)
            {
                var searches = (await PatientlyAsync(() => _api.JobsAsync(Settings))).Where(j => j.IsSearch).ToList();
                ours ??= searches.Where(j => j.Id > newestJob || !j.Done).Select(j => j.Id).ToHashSet();
                failed |= searches.Any(j => j.Failed && ours.Contains(j.Id) && j.IsFor(title));

                if (!searches.Any(j => !j.Done && ours.Contains(j.Id) && (j.Id > newestJob || j.IsUnnamed || j.IsFor(title))))
                {
                    return failed ? SubtitleText.SearchFailed(title, Definition.Name) : null;
                }

                await Pause(CheckEvery);
            }

            return SubtitleText.StillSearching(title, Definition.Name, (int)WaitAtMost.TotalMinutes);
        }

        // A search can take a while; one missed answer along the way doesn't end it.
        private async Task<T> PatientlyAsync<T>(Func<Task<T>> read)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return await read();
                }
                catch (SubtitleException) when (attempt < ReadAttempts)
                {
                    await Pause(CheckEvery);
                }
            }
        }

        // Bazarr's languages; before it can be reached, the common ones, so the default shows by name.
        private IReadOnlyList<SubtitleLanguage> KnownLanguages()
        {
            if (string.IsNullOrWhiteSpace(Settings.Url) || string.IsNullOrWhiteSpace(Settings.ApiKey))
            {
                return SubtitleLanguages.Common;
            }

            try
            {
                return _api.LanguagesAsync(Settings).GetAwaiter().GetResult().OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch (SubtitleException)
            {
                return SubtitleLanguages.Common;
            }
        }

        // A select's choices in the shape Servarr's provider forms read.
        private static object Options(IEnumerable<(string Value, string Name)> choices) =>
            new { options = choices.Select(c => new { value = c.Value, name = c.Name }).ToList() };
    }
}
