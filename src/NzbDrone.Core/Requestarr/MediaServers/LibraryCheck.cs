using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Remakes;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // Everything the apps have of one kind, next to what the media server shows of it, with the files asked wherever the two
    // disagree about a title.
    public interface ILibraryCheck
    {
        // Null when an app can't be asked: all its titles would look like nobody's.
        Task<IReadOnlyList<LibraryProblem>> CompareAsync(MediaServerDefinition server, ContentType type);
    }

    public class LibraryCheck : ILibraryCheck
    {
        private readonly IMediaServerFactory _servers;
        private readonly IBackendService _backends;
        private readonly IRequestRepository _requests;
        private readonly IRemakeJudge _judge;
        private readonly IRepairLookBack _lookBack;
        private readonly Logger _logger;

        public LibraryCheck(IMediaServerFactory servers, IBackendService backends, IRequestRepository requests, IRemakeJudge judge, IRepairLookBack lookBack, Logger logger)
        {
            _servers = servers;
            _backends = backends;
            _requests = requests;
            _judge = judge;
            _lookBack = lookBack;
            _logger = logger;
        }

        public async Task<IReadOnlyList<LibraryProblem>> CompareAsync(MediaServerDefinition server, ContentType type)
        {
            try
            {
                var titles = await TitlesAsync(type);
                var problems = new List<LibraryProblem>();

                foreach (var found in _servers.GetInstance(server).Compare(type, titles))
                {
                    var judged = found.Shown == null ? found : await _judge.JudgeAsync(_backends.Find(found.BackendId), server.Name, found, _requests.IsRequested(found.BackendId, found.ItemId));

                    if (judged != null)
                    {
                        problems.Add(judged);
                    }
                }

                var isFound = problems.Select(p => (p.BackendId, p.ItemId)).ToHashSet();
                var lookedBack = await _lookBack.FindAsync(server, type, titles.Where(t => !isFound.Contains((t.BackendId, t.ItemId))).ToList());

                return problems.Concat(lookedBack).ToList();
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "An app can't be asked for its titles, so they aren't compared with {0} this time", server.Name);
                return null;
            }
        }

        private async Task<IReadOnlyList<KnownTitle>> TitlesAsync(ContentType type)
        {
            var titles = new List<KnownTitle>();

            foreach (var instance in _backends.All().Where(b => b.Enable && DiscordText.TypeOf(b) == type))
            {
                var places = await _backends.ApiFor(instance).GetPlacesAsync(instance.Config);
                titles.AddRange(places.Where(p => p.Path != null).Select(p => TitleOf(type, instance, p)));
            }

            return titles;
        }

        private KnownTitle TitleOf(ContentType type, BackendInstance instance, LibraryPlace place) =>
            new(instance.Id, place.Title.Id, MediaServerTitles.Of(type, place.Title), place.Path.Replace('\\', '/').TrimEnd('/'), place.FileCount, place.Size)
            {
                App = instance.Name,
                Files = () => FilesOf(instance, place)
            };

        private List<KnownFile> FilesOf(BackendInstance instance, LibraryPlace place)
        {
            try
            {
                var files = place.OnlyFile != null
                    ? new List<LibraryFile> { place.OnlyFile }
                    : _backends.ApiFor(instance).GetFilesAsync(instance.Config, place.Title.Id).GetAwaiter().GetResult();

                return files.Where(f => f.Path != null).Select(f => new KnownFile(MediaServerTitles.InLibrary(place.Path, f.Path), f.Size, f.Added)).Where(f => f.Path != null).ToList();
            }
            catch (BackendException ex)
            {
                _logger.Debug(ex, "The files of '{0}' can't be read, so it isn't compared this time", place.Title.Title);
                return null;
            }
        }
    }
}
