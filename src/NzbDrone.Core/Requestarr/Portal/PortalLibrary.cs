using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Music;
using Requestarr.Core.Requests;
using Requestarr.Core.Upgrades;
using Requestarr.Core.Users;

namespace Requestarr.Core.Portal
{
    // A title in an app's library, on a page of its own. RequestId: its active request, whose page has all of this; nothing
    // else is read then. Downloaded: null when there's nothing yet. Server: the connected media server's name. OpenRemoval: one
    // that hasn't ended, which is then forced or dropped rather than another started.
    public record PortalLibraryPage(int InstanceId, int ItemId, string Instance, ContentType ContentType, string Label, int? RequestId, PortalDownloaded Downloaded, string Server, PortalMedia Media, PortalRemoval OpenRemoval);

    // Quality: the one most of its files have; IsMixed when some have another. Parts: how many episodes or tracks there are.
    public record PortalDownloaded(string Quality, bool IsMixed, long Size, IReadOnlyList<int> Seasons, int Albums, int Parts);

    // What the media server shows for it, or why that can't be said (Problem).
    public record PortalServerLook(MediaServerLook Look, string Problem = null);

    public interface IPortalLibrary
    {
        // Null when the app doesn't have it any more, an error when the app can't be asked.
        Task<LookupOutcome<PortalLibraryPage>> PageAsync(int instanceId, int itemId);

        // Asked apart from the page, which doesn't wait for a slow server.
        Task<PortalServerLook> ServerLookAsync(int instanceId, int itemId);
    }

    public class PortalLibrary : IPortalLibrary
    {
        // From a server of its own: a page doesn't wait longer for a picture.
        private static readonly TimeSpan PictureWait = TimeSpan.FromSeconds(3);

        private readonly IBackendService _backends;
        private readonly ISonarrApi _sonarr;
        private readonly ILidarrApi _lidarr;
        private readonly IRequestRepository _requests;
        private readonly IMusicKeyService _musicKeys;
        private readonly IMediaServerFactory _servers;
        private readonly IFileOwners _owners;
        private readonly IPortalQueries _queries;
        private readonly Logger _logger;

        public PortalLibrary(IBackendService backends,
                             ISonarrApi sonarr,
                             ILidarrApi lidarr,
                             IRequestRepository requests,
                             IMusicKeyService musicKeys,
                             IMediaServerFactory servers,
                             IFileOwners owners,
                             IPortalQueries queries,
                             Logger logger)
        {
            _backends = backends;
            _sonarr = sonarr;
            _lidarr = lidarr;
            _requests = requests;
            _musicKeys = musicKeys;
            _servers = servers;
            _owners = owners;
            _queries = queries;
            _logger = logger;
        }

        private MediaServerDefinition Server => _servers.All().FirstOrDefault(s => s.Enable);

        public async Task<LookupOutcome<PortalLibraryPage>> PageAsync(int instanceId, int itemId)
        {
            if (_backends.Find(instanceId) is not { } instance)
            {
                return LookupOutcome<PortalLibraryPage>.Ok(null);
            }

            try
            {
                var title = await _backends.ApiFor(instance).GetItemAsync(instance.Config, itemId);

                return LookupOutcome<PortalLibraryPage>.Ok(title == null ? null : await PageOfAsync(instance, itemId, title));
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Reading a title on {0} failed", instance.Name);
                return LookupOutcome<PortalLibraryPage>.Fail(UpgradeText.AppUnavailable(instance.Name));
            }
        }

        public async Task<PortalServerLook> ServerLookAsync(int instanceId, int itemId)
        {
            if (Server is not { } server || _backends.Find(instanceId) is not { } instance)
            {
                return new PortalServerLook(null);
            }

            try
            {
                var order = await OrderForAsync(instance, itemId);

                return order == null ? new PortalServerLook(null, MediaServerText.LookOutsideFolder) : LookOf(_servers.GetInstance(server).Look(_owners.Knowing(order)));
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Reading a title's files on {0} failed", instance.Name);
                return new PortalServerLook(null, UpgradeText.AppUnavailable(instance.Name));
            }
            catch (MediaServerException ex)
            {
                _logger.Warn(ex, "Looking at what {0} shows for a title failed", server.Name);
                return new PortalServerLook(null, MediaServerText.LookUnreachable);
            }
        }

        private static PortalServerLook LookOf(MediaServerLook look) => new(look, look == null ? MediaServerText.LookTwoFolders : null);

        private async Task<PortalLibraryPage> PageOfAsync(BackendInstance instance, int itemId, MediaLookupResult title)
        {
            var type = DiscordText.TypeOf(instance);
            var requestId = ExternalIdOf(type, title) is { } externalId ? _requests.ActiveOn(instance.Id, type, externalId)?.Id : null;
            var link = TitleLinks.Find(instance, title);

            return new PortalLibraryPage(
                instance.Id,
                itemId,
                instance.Name,
                type,
                Titles.WithYear(title.Title, title.Year),
                requestId,
                requestId == null ? await DownloadedAsync(instance, type, itemId) : null,
                Server?.Kind,
                new PortalMedia(
                    title.PosterUrl ?? await PictureOfAsync(instance, title.MusicBrainzId),
                    title.Overview,
                    title.InCinemas,
                    title.DigitalRelease,
                    title.PhysicalRelease,
                    title.FirstAired,
                    title.Network,
                    TitleLinks.Page(type, title.TmdbId, title.TvdbId, title.MusicBrainzId),
                    link.Url,
                    instance.Implementation,
                    link.Problem),
                _queries.TitleRemovals().FirstOrDefault(r => r.Library == new PortalLibraryRef(instance.Id, itemId))?.Removal);
        }

        // An artist's: every other title comes with one. A page without it will do.
        private async Task<string> PictureOfAsync(BackendInstance instance, string musicBrainzId)
        {
            if (musicBrainzId == null)
            {
                return null;
            }

            try
            {
                return await _lidarr.GetPictureAsync(instance.Config, musicBrainzId).WaitAsync(PictureWait);
            }
            catch (Exception ex) when (ex is BackendException or TimeoutException)
            {
                _logger.Debug(ex, "Reading an artist's picture for {0} failed", instance.Name);
                return null;
            }
        }

        private int? ExternalIdOf(ContentType type, MediaLookupResult title) => type switch
        {
            ContentType.Tv => title.TvdbId,
            ContentType.Music => title.MusicBrainzId == null ? null : _musicKeys.KeyFor(title.MusicBrainzId),
            _ => title.TmdbId
        };

        private async Task<PortalDownloaded> DownloadedAsync(BackendInstance instance, ContentType type, int itemId)
        {
            var files = await _backends.ApiFor(instance).GetFilesAsync(instance.Config, itemId);

            if (files.Count == 0)
            {
                return null;
            }

            var qualities = files.Select(f => (string)f.Quality?["name"])
                .Where(q => q != null)
                .CountBy(q => q)
                .OrderByDescending(q => q.Value)
                .Select(q => q.Key)
                .ToList();
            var (albums, parts) = await PartsAsync(instance, type, itemId);

            return new PortalDownloaded(
                qualities.FirstOrDefault(),
                qualities.Count > 1,
                files.Sum(f => f.Size),
                files.Select(f => f.SeasonNumber).OfType<int>().Distinct().Order().ToList(),
                albums,
                parts);
        }

        // A file can have more than one episode in it, so the app's own count is asked for.
        private async Task<(int Albums, int Parts)> PartsAsync(BackendInstance instance, ContentType type, int itemId)
        {
            if (type == ContentType.Tv)
            {
                return (0, (await _sonarr.GetEpisodesAsync(instance.Config, itemId)).Count(e => e.HasFile));
            }

            if (type != ContentType.Music)
            {
                return (0, 0);
            }

            var albums = (await _lidarr.GetAlbumsAsync(instance.Config, itemId)).Where(a => a.TrackFiles > 0).ToList();

            return (albums.Count, albums.Sum(a => a.TrackFiles));
        }

        // The title and its files, as the server is asked about them; null when there are none to look for.
        private async Task<MediaServerFixOrder> OrderForAsync(BackendInstance instance, int itemId)
        {
            var api = _backends.ApiFor(instance);

            if (await api.GetItemAsync(instance.Config, itemId) is not { Path: not null } item)
            {
                return null;
            }

            var files = MediaServerTitles.InLibrary(item.Path, await api.GetFilesAsync(instance.Config, itemId));

            return files.Count == 0 ? null : new MediaServerFixOrder(MediaServerTitles.Of(DiscordText.TypeOf(instance), item), MediaServerTitles.FolderOf(item.Path), files, default)
            {
                IsUnasked = true
            };
        }
    }
}
