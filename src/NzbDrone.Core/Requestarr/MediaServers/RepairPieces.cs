using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    public interface IRepairPieces
    {
        // What a member calls some of a title's files ("episode 1", "S1E2 and S2E3", "12 episodes"), and whether that's more than
        // one; no name when it's everything they asked about.
        Task<(string Name, bool AreMany)> NameAsync(MediaServerFix fix, IReadOnlyCollection<string> files);
    }

    public class RepairPieces : IRepairPieces
    {
        // More than these are counted instead.
        private const int NamedAtMost = 3;

        private readonly IBackendService _backends;
        private readonly ISonarrApi _sonarr;
        private readonly Logger _logger;

        public RepairPieces(IBackendService backends, ISonarrApi sonarr, Logger logger)
        {
            _backends = backends;
            _sonarr = sonarr;
            _logger = logger;
        }

        public async Task<(string Name, bool AreMany)> NameAsync(MediaServerFix fix, IReadOnlyCollection<string> files)
        {
            if (files.Count == 0 || fix.Files.All(f => files.Contains(f, SamePath.Comparer)))
            {
                return (null, false);
            }

            var (episodes, areOneSeasons) = fix.ContentType == ContentType.Tv ? await EpisodesInAsync(fix, files) : (new List<EpisodeInfo>(), false);

            if (episodes.Count == 0)
            {
                return (DiscordText.Plural(files.Count, fix.ContentType == ContentType.Music ? "track" : "file"), files.Count > 1);
            }

            var areMany = episodes.Count > 1;

            if (episodes.Count > NamedAtMost)
            {
                return (DiscordText.Plural(episodes.Count, "episode"), areMany);
            }

            if (!areOneSeasons)
            {
                return (Listed(episodes.Select(e => $"S{e.SeasonNumber}E{e.EpisodeNumber}").ToList()), areMany);
            }

            return ($"{(areMany ? "episodes" : "episode")} {Listed(episodes.Select(e => $"{e.EpisodeNumber}").ToList())}", areMany);
        }

        private static string Listed(List<string> names) => names.Count == 1 ? names[0] : $"{string.Join(", ", names.SkipLast(1))} and {names[^1]}";

        // And whether they, and everything that was asked about, are one season's. None when the app can't be asked: the files are counted then.
        private async Task<(List<EpisodeInfo> Episodes, bool AreOneSeasons)> EpisodesInAsync(MediaServerFix fix, IReadOnlyCollection<string> files)
        {
            var none = (new List<EpisodeInfo>(), false);

            if (_backends.Find(fix.BackendId) is not { } instance)
            {
                return none;
            }

            try
            {
                var all = await _backends.ApiFor(instance).GetFilesAsync(instance.Config, fix.ItemId);
                var ids = FilesIn(files).Select(f => f.Id).ToHashSet();
                var episodes = (await _sonarr.GetEpisodesAsync(instance.Config, fix.ItemId))
                    .Where(e => e.EpisodeFileId is { } id && ids.Contains(id))
                    .OrderBy(e => e.SeasonNumber).ThenBy(e => e.EpisodeNumber).ToList();

                return (episodes, FilesIn(fix.Files.Concat(files).ToList()).Select(f => f.SeasonNumber).Distinct().Count() == 1);

                IEnumerable<LibraryFile> FilesIn(IReadOnlyCollection<string> named) =>
                    all.Where(f => f.Path != null && named.Contains(MediaServerTitles.InLibrary(fix.Folder, f.Path), SamePath.Comparer));
            }
            catch (BackendException ex)
            {
                _logger.Debug(ex, "Which episodes of {0} are wrong can't be read", fix.Label);
                return none;
            }
        }
    }
}
