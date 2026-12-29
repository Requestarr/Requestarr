using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Users;

namespace Requestarr.Core.Remakes
{
    // Files of a title that are another one's: dropped, their releases blocked, and searched for again, as /replace does
    // with one.
    public interface IWrongFiles
    {
        // How many went. A BackendException says the app couldn't be asked.
        Task<int> ReplaceAsync(BackendInstance instance, ContentType type, int itemId, IReadOnlyCollection<int> fileIds);
    }

    public class WrongFiles : IWrongFiles
    {
        private readonly IBackendService _backends;
        private readonly ISonarrApi _sonarr;
        private readonly Dictionary<ContentType, IReplaceTarget> _targets;
        private readonly Logger _logger;

        public WrongFiles(IBackendService backends, ISonarrApi sonarr, IEnumerable<IReplaceTarget> targets, Logger logger)
        {
            _backends = backends;
            _sonarr = sonarr;
            _targets = targets.ToDictionary(t => t.Type);
            _logger = logger;
        }

        public async Task<int> ReplaceAsync(BackendInstance instance, ContentType type, int itemId, IReadOnlyCollection<int> fileIds)
        {
            var target = _targets[type];
            var readings = new List<ReplaceReading>();

            // All read before the first goes: the history that names their releases goes with them.
            foreach (var pick in await PicksAsync(instance, type, itemId, fileIds))
            {
                var reading = await target.ReadAsync(instance, pick);

                if (reading.NotFound == null && reading.FileIds.All(fileIds.Contains))
                {
                    readings.Add(reading);
                }
            }

            if (readings.Count == 0)
            {
                return 0;
            }

            var (dropped, failure) = await DropAsync(target, instance, readings);

            foreach (var grab in dropped.Select(r => r.Grab).Where(g => g != null).DistinctBy(g => g.Id))
            {
                await BlockAsync(instance, grab);
            }

            foreach (var reading in dropped)
            {
                await target.KeepMonitoredAsync(instance, reading.Flag);
            }

            if (dropped.Count > 0)
            {
                await target.SearchAsync(instance, new ReplaceReading { Flag = dropped[0].Flag, SearchIds = dropped.SelectMany(r => r.SearchIds).Distinct().ToList() });
            }

            // Those that are left are the next press's.
            return failure == null ? dropped.Count : throw failure;
        }

        // Up to the first that can't be: the ones gone by then are still blocked and searched for.
        private static async Task<(List<ReplaceReading> Dropped, BackendException Failure)> DropAsync(IReplaceTarget target, BackendInstance instance, IEnumerable<ReplaceReading> readings)
        {
            var dropped = new List<ReplaceReading>();

            try
            {
                foreach (var reading in readings)
                {
                    await target.DropAsync(instance, reading);
                    dropped.Add(reading);
                }

                return (dropped, null);
            }
            catch (BackendException ex)
            {
                return (dropped, ex);
            }
        }

        private async Task<IReadOnlyList<ReplacePick>> PicksAsync(BackendInstance instance, ContentType type, int itemId, IReadOnlyCollection<int> fileIds)
        {
            if (type != ContentType.Tv)
            {
                return new[] { new ReplacePick(type, instance.Id, itemId) };
            }

            return (await _sonarr.GetEpisodesAsync(instance.Config, itemId))
                .Where(e => e.EpisodeFileId is { } file && fileIds.Contains(file)).DistinctBy(e => e.EpisodeFileId)
                .Select(e => new ReplacePick(type, instance.Id, itemId, Season: e.SeasonNumber, Episode: e.EpisodeNumber)).ToList();
        }

        // The files are gone already, so one release that can't be blocked doesn't keep the rest from being searched for.
        private async Task BlockAsync(BackendInstance instance, EpisodeHistoryEvent grab)
        {
            try
            {
                await _backends.ApiFor(instance).MarkFailedAsync(instance.Config, grab.Id);
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Marking {0} failed on {1} didn't work", grab.SourceTitle, instance.Name);
            }
        }
    }
}
