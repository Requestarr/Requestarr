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
    // when the searches are over, and a video's history says whether it got one.
    public class Bazarr : ISubtitleApp
    {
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
                return new ValidationResult();
            }
            catch (SubtitleException ex)
            {
                return new ValidationResult(new[] { new ValidationFailure(ex is SubtitleKeyException ? nameof(BazarrSettings.ApiKey) : nameof(BazarrSettings.Url), ex.Message) });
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
            var failed = false;

            // One kind at a time: a video's newest history entry then says which search it came from.
            foreach (var kind in order.Kinds)
            {
                var (found, anyFailed) = await SearchAsync(videos, order.Language, kind);
                results.Add(new SubtitleResult(kind, found, videos.Count));
                failed |= anyFailed;
            }

            return new SubtitleOutcome(results, failed ? SubtitleText.SearchFailed(order.Title, Definition.Name) : null);
        }

        private static bool IsSame(BazarrTitle title, SubtitleOrder order) =>
            string.IsNullOrEmpty(title.ExternalId) || string.IsNullOrEmpty(order.ExternalId)
                ? string.Equals(title.Title, order.Title, StringComparison.OrdinalIgnoreCase)
                : title.ExternalId == order.ExternalId;

        private static SubtitleOutcome Nothing(SubtitleOrder order, string problem) =>
            new(order.Kinds.Select(k => new SubtitleResult(k, 0, Math.Max(order.Episodes.Count, 1))).ToList(), problem);

        // How many of the videos got this kind, and whether Bazarr failed any of the searches.
        private async Task<(int Found, bool Failed)> SearchAsync(IReadOnlyList<BazarrVideo> videos, string language, SubtitleKind kind)
        {
            var before = new Dictionary<BazarrVideo, int>();

            foreach (var video in videos)
            {
                before[video] = (await _api.HistoryAsync(Settings, video)).Total;
            }

            var newestJob = (await _api.JobsAsync(Settings)).Select(j => j.Id).DefaultIfEmpty(0).Max();

            foreach (var video in videos)
            {
                await _api.SearchAsync(Settings, video, language, kind);
            }

            var failed = await WaitAsync(newestJob);
            var found = 0;

            foreach (var video in videos)
            {
                var now = await _api.HistoryAsync(Settings, video);
                found += now.Total > before[video] && now.NewestLanguage == language ? 1 : 0;
            }

            return (found, failed);
        }

        // Until every search queued since newestJob is over, and any still waiting from before (Bazarr doesn't queue the same
        // search twice). A finished job leaves its list after a while, which counts as over.
        private async Task<bool> WaitAsync(int newestJob)
        {
            HashSet<int> ours = null;
            var failed = new HashSet<int>();

            for (var waited = TimeSpan.Zero; waited < WaitAtMost; waited += CheckEvery)
            {
                var jobs = (await _api.JobsAsync(Settings)).Where(IsSearch).ToList();
                ours ??= jobs.Where(j => j.Id > newestJob || !j.Done).Select(j => j.Id).ToHashSet();
                failed.UnionWith(jobs.Where(j => j.Failed && ours.Contains(j.Id)).Select(j => j.Id));

                if (!jobs.Any(j => ours.Contains(j.Id) && !j.Done))
                {
                    break;
                }

                await Pause(CheckEvery);
            }

            return failed.Count > 0;
        }

        // "Searching EN for …", "Searched EN:HI for …": one video's search, not a scan of the whole library.
        private static bool IsSearch(BazarrJob job) =>
            job.Name?.StartsWith("Search", StringComparison.Ordinal) == true && job.Name.Contains(" for ", StringComparison.Ordinal);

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
