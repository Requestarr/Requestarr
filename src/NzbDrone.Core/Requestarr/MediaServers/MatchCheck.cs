using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Remakes;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // What a media server shows for a title's file.
    public enum MatchState
    {
        // The file isn't there yet: the server hasn't scanned it.
        NotThere,

        // The title, or one the server has no ID for.
        Right,

        // Another title's information.
        Wrong,

        // It was another title's until now.
        Corrected,

        // Another title's information, and the files don't say it's wrong: an admin decides.
        Unsure
    }

    // A requested title whose file is new: the media server's match for it is looked at until it has settled.
    public class PendingMatch : ModelBase
    {
        public ContentType ContentType { get; set; }
        public int BackendId { get; set; }
        public int ItemId { get; set; }
        public DateTime Since { get; set; }
    }

    public interface IPendingMatchRepository : IBasicRepository<PendingMatch>
    {
        PendingMatch Find(int backendId, int itemId);
    }

    public class PendingMatchRepository : BasicRepository<PendingMatch>, IPendingMatchRepository
    {
        public PendingMatchRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public PendingMatch Find(int backendId, int itemId) => Query(m => m.BackendId == backendId && m.ItemId == itemId).FirstOrDefault();
    }

    // Media servers name a file by guessing from its name. After a title's file is replaced, or one with lookalikes
    // arrives, what the server shows is compared with the title's own ID and corrected by it.
    public interface IMatchCheck
    {
        // Only a title Requestarr has a request for.
        void Queue(ContentType type, int backendId, int itemId);

        Task CheckAsync();
    }

    public class MatchCheck : IMatchCheck
    {
        public const string CorrectedAction = "mediaserver.match";

        // A server can take a while to scan a new file, and settle on another match later.
        public static readonly TimeSpan SettledAfter = TimeSpan.FromHours(1);
        public static readonly TimeSpan GiveUpAfter = TimeSpan.FromDays(2);

        private readonly IPendingMatchRepository _pending;
        private readonly IRequestRepository _requests;
        private readonly IBackendService _backends;
        private readonly IMediaServerFactory _servers;
        private readonly IMediaServerFixes _fixes;
        private readonly IMediaServerProblemRepository _problems;
        private readonly IRemakeCheck _remakes;
        private readonly IAuditService _audit;
        private readonly Logger _logger;

        public MatchCheck(IPendingMatchRepository pending,
                          IRequestRepository requests,
                          IBackendService backends,
                          IMediaServerFactory servers,
                          IMediaServerFixes fixes,
                          IMediaServerProblemRepository problems,
                          IRemakeCheck remakes,
                          IAuditService audit,
                          Logger logger)
        {
            _pending = pending;
            _requests = requests;
            _backends = backends;
            _servers = servers;
            _fixes = fixes;
            _problems = problems;
            _remakes = remakes;
            _audit = audit;
            _logger = logger;
        }

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        public void Queue(ContentType type, int backendId, int itemId)
        {
            if (!_requests.IsRequested(backendId, itemId) || !Servers().Any())
            {
                return;
            }

            var pending = _pending.Find(backendId, itemId) ?? new PendingMatch { ContentType = type, BackendId = backendId, ItemId = itemId };
            pending.Since = Clock();
            _pending.Upsert(pending);
        }

        public async Task CheckAsync()
        {
            foreach (var pending in _pending.All().ToList())
            {
                try
                {
                    var isDone = Clock() - pending.Since > GiveUpAfter || await IsSettledAsync(pending);

                    // Another new file while the server was asked starts it over.
                    if (isDone && _pending.Find(pending.BackendId, pending.ItemId)?.Since == pending.Since)
                    {
                        _pending.Delete(pending.Id);
                    }
                }
                catch (BackendException ex)
                {
                    _logger.Debug(ex, "Reading a title for its match failed; the next check tries again");
                }
            }
        }

        private async Task<bool> IsSettledAsync(PendingMatch pending)
        {
            if (_backends.Find(pending.BackendId) is not { } instance || _backends.ApiFor(instance) is not { } api || await api.GetItemAsync(instance.Config, pending.ItemId) is not { } item)
            {
                return true;
            }

            var newest = (await api.GetFilesAsync(instance.Config, pending.ItemId)).Where(f => f.Path != null).MaxBy(f => f.Id);

            if (newest == null || item.Path == null)
            {
                return false;
            }

            var title = MediaServerTitles.Of(pending.ContentType, item);
            var file = MediaServerTitles.InLibrary(item.Path, newest.Path);

            if (file == null)
            {
                return false;
            }

            if (_problems.IsIgnored(pending.BackendId, pending.ItemId))
            {
                return true;
            }

            var states = Servers().Select(server => Check(server, title, file, MayChange)).ToList();

            var isSettled = states.TrueForAll(s => s is MatchState.Right or MatchState.Unsure) && Clock() - pending.Since >= SettledAfter;

            // The entry the title was wrongly under, or the old file's, can still be there.
            if (!states.Contains(MatchState.Unsure) && (isSettled || states.Contains(MatchState.Corrected)))
            {
                _fixes.Tidy(pending.ContentType, pending.BackendId, pending.ItemId);
            }

            return isSettled;

            // The new file on its own, as the older ones can be in Plex under another entry, and the title as a whole.
            bool MayChange(MediaServerTitle shown) => Agrees(shown, file) && Agrees(shown);

            bool Agrees(MediaServerTitle shown, params string[] files) =>
                _remakes.IsAppsAsync(instance, pending.ContentType, pending.ItemId, shown, files).GetAwaiter().GetResult();
        }

        // A server that can't be asked now is asked again by the next check.
        private MatchState Check(MediaServerDefinition server, MediaServerTitle title, string file, Func<MediaServerTitle, bool> mayChange)
        {
            try
            {
                var state = _servers.GetInstance(server).CheckMatch(title, file, mayChange);

                if (state == MatchState.Corrected)
                {
                    _logger.Info("{0} showed another title for '{1}'; its match is corrected", server.Name, title.Title);
                    _audit.Record(Actor.System, CorrectedAction, "mediaserver", server.Id.ToString(), $"{Titles.WithYear(title.Title, title.Year)} was matched to another title on {server.Name}");
                }

                return state;
            }
            catch (MediaServerException ex)
            {
                _logger.Warn(ex, "Could not check what {0} shows for '{1}'", server.Name, title.Title);
                return MatchState.NotThere;
            }
        }

        private IEnumerable<MediaServerDefinition> Servers() => _servers.All().Where(d => d.Enable);
    }
}
