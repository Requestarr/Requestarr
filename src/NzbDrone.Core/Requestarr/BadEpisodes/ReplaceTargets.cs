using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Music;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.BadEpisodes
{
    // What a member picked for /replace, by its connection and its IDs there: a show's episode (season and number), a
    // movie, or an artist's album and one of its tracks (TrackId 0: the whole album).
    public record ReplacePick(ContentType Type, int BackendId, int ItemId, int Season = 0, int Episode = 0, int AlbumId = 0, int TrackId = 0);

    // What's read before anything goes: the flag filled in with the title, the files to drop, what to search for, the
    // grab the files came from (read while they're there; its release is blocked) and the title to follow. NotFound: why
    // there's nothing to replace.
    public sealed class ReplaceReading
    {
        public EpisodeFlag Flag { get; init; }
        public IReadOnlyList<int> FileIds { get; init; } = Array.Empty<int>();
        public IReadOnlyList<int> SearchIds { get; init; } = Array.Empty<int>();
        public EpisodeHistoryEvent Grab { get; init; }
        public LibraryRecord Follow { get; init; }
        public string NotFound { get; init; }

        public static ReplaceReading Missing(string why) => new() { NotFound = why };
    }

    // How /replace works in one app: its files, its history and its search. Every app drops the bad files, marks the grab
    // they came from failed (the app blocklists that release) and searches again; only the calls differ.
    public interface IReplaceTarget
    {
        ContentType Type { get; }

        // The pick read from the app, before anything changes; history read now, while the files are still there.
        Task<ReplaceReading> ReadAsync(BackendInstance instance, ReplacePick pick);

        Task DropAsync(BackendInstance instance, ReplaceReading reading);

        // The search command's ID, to see how it went.
        Task<int> SearchAsync(BackendInstance instance, ReplaceReading reading);

        // The new files in where the dropped ones were.
        Task<IReadOnlyList<int>> NewFilesAsync(BackendInstance instance, EpisodeFlag flag);

        // The newest release the app grabbed for it after the flag; null while there's none.
        Task<EpisodeHistoryEvent> NewestGrabAsync(BackendInstance instance, EpisodeFlag flag);

        // An app may stop monitoring what lost its file; a later grab needs it monitored, as it was.
        Task KeepMonitoredAsync(BackendInstance instance, EpisodeFlag flag);
    }

    public static class ReplaceHistory
    {
        // The grab the files came from: the import that brought them in, then the grab of the same download. A download
        // client that gives no download ID (a blackhole folder) leaves the import without one: then the newest grab of the
        // same release name. None for files imported by hand, or when the app's history no longer has them. An import
        // that names no file (some apps don't) counts as the files' own: it's the newest for the item.
        public static EpisodeHistoryEvent GrabOf(IReadOnlyList<EpisodeHistoryEvent> history, ISet<int> items, ISet<int> files, string importType)
        {
            var import = history.FirstOrDefault(e => items.Contains(e.EpisodeId) && Is(e, importType) && (e.FileId == null || files.Contains(e.FileId.Value)));

            return import == null ? null : GrabFor(history, import);
        }

        // The import that brought a file in.
        public static EpisodeHistoryEvent ImportOf(IReadOnlyList<EpisodeHistoryEvent> history, int file, string importType) =>
            history.FirstOrDefault(e => Is(e, importType) && e.FileId == file);

        public static bool IsGrabOf(EpisodeHistoryEvent historyEvent, string downloadId) =>
            Is(historyEvent, EpisodeHistoryEvents.Grabbed) && historyEvent.DownloadId == downloadId;

        public static EpisodeHistoryEvent GrabFor(IReadOnlyList<EpisodeHistoryEvent> history, EpisodeHistoryEvent import)
        {
            var grabs = history.Where(e => Is(e, EpisodeHistoryEvents.Grabbed));

            return import.DownloadId != null
                ? grabs.FirstOrDefault(e => e.DownloadId == import.DownloadId)
                : grabs.FirstOrDefault(e => e.SourceTitle != null && string.Equals(e.SourceTitle, import.SourceTitle, StringComparison.OrdinalIgnoreCase));
        }

        public static EpisodeHistoryEvent NewestGrabAfter(IEnumerable<EpisodeHistoryEvent> history, int mark) =>
            history.Where(e => e.Id > mark && Is(e, EpisodeHistoryEvents.Grabbed)).MaxBy(e => e.Id);

        public static int Mark(IEnumerable<EpisodeHistoryEvent> history) => history.Select(e => e.Id).DefaultIfEmpty(0).Max();

        private static bool Is(EpisodeHistoryEvent historyEvent, string type) => string.Equals(historyEvent.EventType, type, StringComparison.OrdinalIgnoreCase);
    }

    // Sonarr: one episode's file. A file can hold several episodes (S01E01E02): all of them go with it, and all are searched for.
    public class EpisodeReplaceTarget : IReplaceTarget
    {
        private readonly ISonarrApi _sonarr;

        public EpisodeReplaceTarget(ISonarrApi sonarr)
        {
            _sonarr = sonarr;
        }

        public ContentType Type => ContentType.Tv;

        public async Task<ReplaceReading> ReadAsync(BackendInstance instance, ReplacePick pick)
        {
            var show = await _sonarr.GetItemAsync(instance.Config, pick.ItemId);
            var episodes = await _sonarr.GetEpisodesAsync(instance.Config, pick.ItemId) ?? new List<EpisodeInfo>();
            var episode = episodes.FirstOrDefault(e => e.SeasonNumber == pick.Season && e.EpisodeNumber == pick.Episode && e.EpisodeFileId.HasValue);

            if (show == null || episode == null)
            {
                return ReplaceReading.Missing(show == null ? DiscordText.FlagShowNotFound : DiscordText.FlagEpisodeNotFound);
            }

            var file = episode.EpisodeFileId.Value;
            var inFile = episodes.Where(e => e.EpisodeFileId == file).Select(e => e.Id).ToList();
            var history = await _sonarr.GetSeasonHistoryAsync(instance.Config, pick.ItemId, pick.Season);
            var seasons = episodes.Where(e => e.EpisodeFileId.HasValue).Select(e => e.SeasonNumber).Distinct().Order().ToList();

            return new ReplaceReading
            {
                Flag = new EpisodeFlag
                {
                    ContentType = ContentType.Tv,
                    SeriesId = pick.ItemId,
                    EpisodeId = episode.Id,
                    OldFileId = file,
                    OldFileIds = new List<int> { file },
                    TvdbId = show.TvdbId,
                    EpisodeMonitored = episode.Monitored,
                    Show = Titles.WithYear(show.Title, show.Year),
                    SeasonNumber = episode.SeasonNumber,
                    EpisodeNumber = episode.EpisodeNumber,
                    EpisodeTitle = episode.Title,
                    HistoryMark = ReplaceHistory.Mark(history)
                },
                FileIds = new[] { file },
                SearchIds = inFile,
                Grab = ReplaceHistory.GrabOf(history, new HashSet<int> { episode.Id }, new HashSet<int> { file }, EpisodeHistoryEvents.Imported),
                Follow = new LibraryRecord(ContentType.Tv, instance.Id, pick.ItemId, show, seasons)
            };
        }

        public Task DropAsync(BackendInstance instance, ReplaceReading reading) => _sonarr.DeleteEpisodeFileAsync(instance.Config, reading.FileIds[0]);

        public Task<int> SearchAsync(BackendInstance instance, ReplaceReading reading) => _sonarr.SearchEpisodesAsync(instance.Config, reading.SearchIds);

        public async Task<IReadOnlyList<int>> NewFilesAsync(BackendInstance instance, EpisodeFlag flag) =>
            (await Episode(instance, flag))?.EpisodeFileId is { } file && file != flag.OldFileId ? new[] { file } : Array.Empty<int>();

        public async Task<EpisodeHistoryEvent> NewestGrabAsync(BackendInstance instance, EpisodeFlag flag)
        {
            var history = await _sonarr.GetSeasonHistoryAsync(instance.Config, flag.SeriesId, flag.SeasonNumber);

            return ReplaceHistory.NewestGrabAfter(history.Where(e => e.EpisodeId == flag.EpisodeId), flag.HistoryMark);
        }

        // Sonarr's "unmonitor deleted episodes" can stop monitoring the episode when its file goes.
        public async Task KeepMonitoredAsync(BackendInstance instance, EpisodeFlag flag)
        {
            if (flag.EpisodeMonitored && await Episode(instance, flag) is { Monitored: false })
            {
                await _sonarr.SetEpisodeMonitoredAsync(instance.Config, flag.EpisodeId, true);
            }
        }

        private async Task<EpisodeInfo> Episode(BackendInstance instance, EpisodeFlag flag) =>
            (await _sonarr.GetEpisodesAsync(instance.Config, flag.SeriesId))?.FirstOrDefault(e => e.Id == flag.EpisodeId);
    }

    // Radarr: the movie's one file.
    public class MovieReplaceTarget : IReplaceTarget
    {
        private readonly IRadarrApi _radarr;

        public MovieReplaceTarget(IRadarrApi radarr)
        {
            _radarr = radarr;
        }

        public ContentType Type => ContentType.Movie;

        public async Task<ReplaceReading> ReadAsync(BackendInstance instance, ReplacePick pick)
        {
            var movie = await _radarr.GetItemAsync(instance.Config, pick.ItemId);

            if (movie == null)
            {
                return ReplaceReading.Missing(DiscordText.FlagShowNotFound);
            }

            if (await _radarr.MovieFileIdAsync(instance.Config, pick.ItemId) is not { } file)
            {
                return ReplaceReading.Missing(DiscordText.FlagMovieNoFile);
            }

            var history = await _radarr.GetMovieHistoryAsync(instance.Config, pick.ItemId);

            return new ReplaceReading
            {
                Flag = new EpisodeFlag
                {
                    ContentType = ContentType.Movie,
                    SeriesId = pick.ItemId,
                    EpisodeId = pick.ItemId,
                    OldFileId = file,
                    OldFileIds = new List<int> { file },
                    EpisodeMonitored = movie.Monitored,
                    Show = Titles.WithYear(movie.Title, movie.Year),
                    HistoryMark = ReplaceHistory.Mark(history)
                },
                FileIds = new[] { file },
                SearchIds = new[] { pick.ItemId },
                Grab = ReplaceHistory.GrabOf(history, new HashSet<int> { pick.ItemId }, new HashSet<int> { file }, EpisodeHistoryEvents.Imported),
                Follow = new LibraryRecord(ContentType.Movie, instance.Id, pick.ItemId, movie, Array.Empty<int>())
            };
        }

        public Task DropAsync(BackendInstance instance, ReplaceReading reading) => _radarr.DeleteMovieFileAsync(instance.Config, reading.FileIds[0]);

        public Task<int> SearchAsync(BackendInstance instance, ReplaceReading reading) => _radarr.SearchMovieAsync(instance.Config, reading.Flag.SeriesId);

        public async Task<IReadOnlyList<int>> NewFilesAsync(BackendInstance instance, EpisodeFlag flag) =>
            await _radarr.MovieFileIdAsync(instance.Config, flag.SeriesId) is { } file && file != flag.OldFileId ? new[] { file } : Array.Empty<int>();

        public async Task<EpisodeHistoryEvent> NewestGrabAsync(BackendInstance instance, EpisodeFlag flag) =>
            ReplaceHistory.NewestGrabAfter(await _radarr.GetMovieHistoryAsync(instance.Config, flag.SeriesId), flag.HistoryMark);

        // Radarr can unmonitor a movie whose file is deleted; a monitored one stays monitored, so it's still downloaded later.
        public async Task KeepMonitoredAsync(BackendInstance instance, EpisodeFlag flag)
        {
            if (flag.EpisodeMonitored && await _radarr.GetItemAsync(instance.Config, flag.SeriesId) is { Monitored: false })
            {
                await _radarr.SetMonitoredAsync(instance.Config, flag.SeriesId, true);
            }
        }
    }

    // Lidarr: an album's track files, or one track's. Lidarr searches and grabs whole albums, so the album is searched for
    // either way; the track (or any of the album's tracks) coming back with a new file is the replacement.
    public class MusicReplaceTarget : IReplaceTarget
    {
        private readonly ILidarrApi _lidarr;
        private readonly IMusicKeyService _musicKeys;

        public MusicReplaceTarget(ILidarrApi lidarr, IMusicKeyService musicKeys)
        {
            _lidarr = lidarr;
            _musicKeys = musicKeys;
        }

        public ContentType Type => ContentType.Music;

        public async Task<ReplaceReading> ReadAsync(BackendInstance instance, ReplacePick pick)
        {
            var artist = await _lidarr.GetItemAsync(instance.Config, pick.ItemId);
            var album = artist == null ? null : (await _lidarr.GetAlbumsAsync(instance.Config, pick.ItemId)).FirstOrDefault(a => a.Id == pick.AlbumId);

            if (artist == null || album == null)
            {
                return ReplaceReading.Missing(artist == null ? DiscordText.FlagShowNotFound : DiscordText.FlagMusicNotFound);
            }

            var tracks = (await _lidarr.GetTracksAsync(instance.Config, pick.AlbumId)).Where(t => t.TrackFileId.HasValue && (pick.TrackId == 0 || t.Id == pick.TrackId)).ToList();

            if (tracks.Count == 0)
            {
                return ReplaceReading.Missing(DiscordText.FlagMusicNotFound);
            }

            var files = tracks.Select(t => t.TrackFileId.Value).Distinct().ToList();
            var history = await _lidarr.GetAlbumHistoryAsync(instance.Config, pick.ItemId, pick.AlbumId);
            var track = pick.TrackId == 0 ? null : tracks[0];
            artist.ArtistKey ??= artist.MusicBrainzId == null ? null : _musicKeys.KeyFor(artist.MusicBrainzId);

            return new ReplaceReading
            {
                Flag = new EpisodeFlag
                {
                    ContentType = ContentType.Music,
                    SeriesId = pick.ItemId,
                    AlbumId = pick.AlbumId,
                    EpisodeId = pick.TrackId,
                    OldFileId = files[0],
                    OldFileIds = files,
                    Show = artist.Title,
                    Album = album.Label,
                    EpisodeNumber = track?.Number ?? 0,
                    EpisodeTitle = track?.Title,
                    HistoryMark = ReplaceHistory.Mark(history)
                },
                FileIds = files,
                SearchIds = tracks.Select(t => t.Id).ToList(),
                Grab = ReplaceHistory.GrabOf(history, tracks.Select(t => t.Id).ToHashSet(), files.ToHashSet(), EpisodeHistoryEvents.TrackImported),
                Follow = new LibraryRecord(ContentType.Music, instance.Id, pick.ItemId, artist, Array.Empty<int>())
            };
        }

        public Task DropAsync(BackendInstance instance, ReplaceReading reading) => _lidarr.DeleteTrackFilesAsync(instance.Config, reading.FileIds.ToList());

        public Task<int> SearchAsync(BackendInstance instance, ReplaceReading reading) => _lidarr.SearchAlbumAsync(instance.Config, reading.Flag.AlbumId ?? 0);

        public async Task<IReadOnlyList<int>> NewFilesAsync(BackendInstance instance, EpisodeFlag flag) =>
            (await _lidarr.GetTracksAsync(instance.Config, flag.AlbumId ?? 0))
            .Where(t => (flag.EpisodeId == 0 || t.Id == flag.EpisodeId) && t.TrackFileId is { } file && !flag.OldFileIds.Contains(file))
            .Select(t => t.TrackFileId.Value).Distinct().ToList();

        // Lidarr grabs whole albums: any grab for the album after the flag.
        public async Task<EpisodeHistoryEvent> NewestGrabAsync(BackendInstance instance, EpisodeFlag flag) =>
            ReplaceHistory.NewestGrabAfter(await _lidarr.GetAlbumHistoryAsync(instance.Config, flag.SeriesId, flag.AlbumId ?? 0), flag.HistoryMark);

        public Task KeepMonitoredAsync(BackendInstance instance, EpisodeFlag flag) => Task.CompletedTask;
    }
}
