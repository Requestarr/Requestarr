using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Backends;
using Requestarr.Core.Lookalikes;
using Requestarr.Core.Remakes;
using Requestarr.Core.Requests;

namespace Requestarr.Core.MediaServers
{
    // A title that was put right before the files were asked, as the audit log had it at the update that asks them: by the
    // app and its ID ("1:55"), or by its name at the start of the line. It's gone once its files turned out to be its own.
    public class LookBack : ModelBase
    {
        public string Target { get; set; }
        public string Detail { get; set; }

        public bool IsOf(KnownTitle title) => Target == $"{title.BackendId}:{title.ItemId}" || Detail?.StartsWith($"{title.Name} ", StringComparison.Ordinal) == true;
    }

    public interface ILookBackRepository : IBasicRepository<LookBack>
    {
    }

    public class LookBackRepository : BasicRepository<LookBack>, ILookBackRepository
    {
        public LookBackRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }
    }

    // Titles were put right on the media server before their files were asked which title they are. All of those are looked
    // at again, each until it could be read and is right.
    public interface IRepairLookBack
    {
        // Among these, the ones whose files are another title's.
        Task<IReadOnlyList<LibraryProblem>> FindAsync(MediaServerDefinition server, IReadOnlyList<KnownTitle> titles);
    }

    public class RepairLookBack : IRepairLookBack
    {
        private readonly ILookBackRepository _waiting;
        private readonly IBackendService _backends;
        private readonly IRequestRepository _requests;
        private readonly IRemakeJudge _judge;
        private readonly Logger _logger;

        public RepairLookBack(ILookBackRepository waiting, IBackendService backends, IRequestRepository requests, IRemakeJudge judge, Logger logger)
        {
            _waiting = waiting;
            _backends = backends;
            _requests = requests;
            _judge = judge;
            _logger = logger;
        }

        public async Task<IReadOnlyList<LibraryProblem>> FindAsync(MediaServerDefinition server, IReadOnlyList<KnownTitle> titles)
        {
            var waiting = _waiting.All().ToList();
            var found = new List<LibraryProblem>();
            var isLeft = new HashSet<LookBack>();
            var isSettled = new HashSet<LookBack>();

            foreach (var title in titles.Where(t => t.FileCount > 0))
            {
                var its = waiting.Where(w => w.IsOf(title)).ToList();

                if (its.Count == 0)
                {
                    continue;
                }

                var answer = await LookAtAsync(server, title);
                (answer is { Problem: null, IsUnread: false } ? isSettled : isLeft).UnionWith(its);

                if (answer.Problem != null)
                {
                    found.Add(answer.Problem);
                }
            }

            _waiting.DeleteMany(isSettled.Except(isLeft).ToList());

            return found;
        }

        // Every other title of nearly the same name is what it could have been.
        private async Task<LookBackAnswer> LookAtAsync(MediaServerDefinition server, KnownTitle title)
        {
            var instance = _backends.Find(title.BackendId);
            var isUnread = false;

            try
            {
                var named = await _backends.ApiFor(instance).LookupAsync(instance.Config, TitleNames.WithoutYear(title.Title.Title));

                foreach (var other in named.Select(n => MediaServerTitles.Of(title.Title.Type, n)).Where(n => IsNamesake(title.Title, n)))
                {
                    var answer = await _judge.LookBackAsync(instance, server.Name, title, other, _requests.IsRequested(title.BackendId, title.ItemId));

                    if (answer.Problem != null)
                    {
                        return answer;
                    }

                    isUnread |= answer.IsUnread;
                }
            }
            catch (BackendException ex)
            {
                _logger.Debug(ex, "What '{0}' could have been can't be read now; the next check looks again", title.Name);
                isUnread = true;
            }

            return new LookBackAnswer(null, isUnread);
        }

        // "The Office" and "The Office (US)" too.
        private static bool IsNamesake(MediaServerTitle title, MediaServerTitle other) =>
            !title.Ids.Intersect(other.Ids).Any() &&
            (TitleNames.Key(title.Title) == TitleNames.Key(other.Title) || TitleNames.IsShortenedTo(title.Title, other.Title) || TitleNames.IsShortenedTo(other.Title, title.Title));
    }
}
