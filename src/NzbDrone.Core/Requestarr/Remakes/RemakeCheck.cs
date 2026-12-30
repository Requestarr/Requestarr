using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Users;

namespace Requestarr.Core.Remakes
{
    // An app and a media server that disagree about a title, and what its files say. App and Server: the title as each has it.
    public record RemakeAnswer(TitleFacts App, TitleFacts Server, FilesVerdict Files)
    {
        public int FileCount { get; init; }

        public FilesAnswer Answer => Files.Answer;

        // The same artist, listed twice or under another ID since: nothing's wrong.
        public bool IsOneTitle { get; init; }

        // The files that are plainly the media server's title, each by itself.
        public IReadOnlyList<SeenFile> Strays { get; init; } = Array.Empty<SeenFile>();
    }

    // The files as the third witness when an app and a media server disagree about which title they are.
    public interface IRemakeCheck
    {
        // Paths: the files it's about, from the title's own folder down; all the title's without any. Null when the app
        // doesn't have the title any more.
        Task<RemakeAnswer> CheckAsync(BackendInstance instance, ContentType type, int itemId, MediaServerTitle server, IReadOnlyCollection<string> paths);
    }

    public static class RemakeChecks
    {
        // Whether the files say it's the app that's right, so the media server can be changed without asking anyone.
        public static async Task<bool> IsAppsAsync(this IRemakeCheck check, BackendInstance instance, ContentType type, int itemId, MediaServerTitle server, IReadOnlyCollection<string> paths) =>
            await check.CheckAsync(instance, type, itemId, server, paths) is { } found && (found.IsOneTitle || found.Answer == FilesAnswer.App);
    }

    public class RemakeCheck : IRemakeCheck
    {
        // Two artists by one name can share an album's name by chance. Not two.
        private const int SharedAlbums = 2;

        private readonly IBackendService _backends;
        private readonly ISonarrApi _sonarr;
        private readonly IRadarrApi _radarr;
        private readonly ILidarrApi _lidarr;
        private readonly ITitleSource _titles;

        public RemakeCheck(IBackendService backends, ISonarrApi sonarr, IRadarrApi radarr, ILidarrApi lidarr, ITitleSource titles)
        {
            _backends = backends;
            _sonarr = sonarr;
            _radarr = radarr;
            _lidarr = lidarr;
            _titles = titles;
        }

        public async Task<RemakeAnswer> CheckAsync(BackendInstance instance, ContentType type, int itemId, MediaServerTitle server, IReadOnlyCollection<string> paths)
        {
            if (await _backends.ApiFor(instance).GetItemAsync(instance.Config, itemId) is not { } item)
            {
                return null;
            }

            var other = await _titles.FactsAsync(instance, type, server);

            if (type == ContentType.Music)
            {
                return await ArtistAsync(instance, item, itemId, other, paths);
            }

            var files = (await _backends.ApiFor(instance).GetFilesAsync(instance.Config, itemId)).Where(f => IsAsked(item, f, paths)).ToList();
            var isShow = type == ContentType.Tv;
            var episodes = isShow ? await _sonarr.GetEpisodesAsync(instance.Config, itemId) ?? new List<EpisodeInfo>() : new List<EpisodeInfo>();
            var history = isShow ? await _sonarr.GetSeasonHistoryAsync(instance.Config, itemId, null) : await _radarr.GetMovieHistoryAsync(instance.Config, itemId);
            var app = isShow ? ShowOf(item, episodes) : TitleSource.MovieOf(item);
            var seen = files.Select(f => FileOf(f, episodes, history)).ToList();

            return AnswerOf(app, other, seen);
        }

        // An app matches music to its artist by the tracks, so an album only one of the two made says whose the folder is.
        private async Task<RemakeAnswer> ArtistAsync(BackendInstance instance, MediaLookupResult item, int itemId, TitleFacts other, IReadOnlyCollection<string> paths)
        {
            var app = await _titles.FactsAsync(instance, ContentType.Music, MediaServerTitles.Of(ContentType.Music, item));
            var albums = (await _lidarr.GetAlbumsAsync(instance.Config, itemId)).Where(a => a.TrackFiles > 0)
                .Select(a => new SeenFile(a.Id, a.Title) { Album = a.Title }).ToList();
            var shared = albums.Count(a => other.Albums.Any(o => Lookalikes.TitleNames.SameWords(o, a.Album)));
            var isOneTitle = app.Ids.Intersect(other.Ids, StringComparer.OrdinalIgnoreCase).Any() || (shared >= SharedAlbums && shared == albums.Count);

            return AnswerOf(app, other, await OnlyAskedAsync(instance, item, itemId, albums, paths)) with { IsOneTitle = isOneTitle };
        }

        // An artist's other albums say nothing about one made with somebody else.
        private async Task<IReadOnlyList<SeenFile>> OnlyAskedAsync(BackendInstance instance, MediaLookupResult artist, int itemId, IReadOnlyList<SeenFile> albums, IReadOnlyCollection<string> paths)
        {
            if (paths.Count == 0)
            {
                return albums;
            }

            var asked = (await _backends.ApiFor(instance).GetFilesAsync(instance.Config, itemId)).Where(f => IsAsked(artist, f, paths)).Select(f => f.AlbumId).ToHashSet();

            return albums.Where(a => asked.Contains(a.Id)).ToList();
        }

        private static RemakeAnswer AnswerOf(TitleFacts app, TitleFacts other, IReadOnlyList<SeenFile> files)
        {
            var judge = new FilesJudge(app, other);

            return new RemakeAnswer(app, other, judge.Judge(files)) { FileCount = files.Count, Strays = judge.Strays(files) };
        }

        private static bool IsAsked(MediaLookupResult item, LibraryFile file, IReadOnlyCollection<string> paths) =>
            paths.Count == 0 || (file.Path != null && item.Path != null && paths.Contains(MediaServerTitles.InLibrary(item.Path, file.Path), StringComparer.OrdinalIgnoreCase));

        private static TitleFacts ShowOf(MediaLookupResult show, IEnumerable<EpisodeInfo> episodes) => new(show.Title, show.Year)
        {
            Ids = MediaServerTitles.Of(ContentType.Tv, show).Ids,
            OtherTitles = show.OtherTitles,
            Runtime = show.Runtime is > 0 ? TimeSpan.FromMinutes(show.Runtime.Value) : null,
            Episodes = episodes.Select(e => new ListedEpisode(e.SeasonNumber, e.EpisodeNumber, e.Title) { Runtime = e.Runtime }).ToList()
        };

        private static SeenFile FileOf(LibraryFile file, IReadOnlyList<EpisodeInfo> episodes, IReadOnlyList<EpisodeHistoryEvent> history)
        {
            var import = ReplaceHistory.ImportOf(history, file.Id, EpisodeHistoryEvents.Imported);
            var grab = import == null ? null : ReplaceHistory.GrabFor(history, import);
            var here = episodes.Where(e => e.EpisodeFileId == file.Id).OrderBy(e => e.EpisodeNumber).ToList();
            var picture = (file.Picture ?? string.Empty).Split('x');

            return new SeenFile(file.Id, (file.Path ?? string.Empty).Replace('\\', '/'))
            {
                Season = here.Count == 0 ? file.SeasonNumber : here[0].SeasonNumber,
                Numbers = here.Select(e => e.EpisodeNumber).ToList(),
                Releases = new[] { grab?.SourceTitle, import?.SourceTitle, file.OriginalName }.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                Runtime = file.Runtime,
                Width = picture.Length == 2 && int.TryParse(picture[0], out var width) ? width : 0,
                Height = picture.Length == 2 && int.TryParse(picture[1], out var height) ? height : 0
            };
        }
    }
}
