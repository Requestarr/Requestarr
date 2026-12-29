using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Lookalikes;
using Requestarr.Core.Remakes;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // Titles were put right on the media server before their files were asked which title they are. Once, all of those are
    // looked at again, and the ones it got wrong are listed until they're settled.
    public interface IRepairLookBack
    {
        // Among these, the ones whose files are another title's. A BackendException says an app couldn't be asked.
        Task<IReadOnlyList<LibraryProblem>> FindAsync(MediaServerDefinition server, ContentType type, IReadOnlyList<KnownTitle> titles);
    }

    public class RepairLookBack : IRepairLookBack
    {
        public const string DoneAction = "mediaserver.lookback";

        // How a repair that worked was written down: "MacGyver (1985): right. Removed the wrong entry, MacGyver (2016)."
        private const string WentWell = ": right.";

        private readonly IAuditRepository _audit;
        private readonly IAuditService _record;
        private readonly IMediaServerProblemRepository _problems;
        private readonly IBackendService _backends;
        private readonly IRequestRepository _requests;
        private readonly IRemakeJudge _judge;

        public RepairLookBack(IAuditRepository audit, IAuditService record, IMediaServerProblemRepository problems, IBackendService backends, IRequestRepository requests, IRemakeJudge judge)
        {
            _audit = audit;
            _record = record;
            _problems = problems;
            _backends = backends;
            _requests = requests;
            _judge = judge;
        }

        public async Task<IReadOnlyList<LibraryProblem>> FindAsync(MediaServerDefinition server, ContentType type, IReadOnlyList<KnownTitle> titles)
        {
            // An artist was never changed without anyone asking.
            if (type == ContentType.Music)
            {
                return Array.Empty<LibraryProblem>();
            }

            var isDone = _audit.ForAction(DoneAction).Exists(a => a.TargetId == type.ToString());
            var found = new List<LibraryProblem>();

            foreach (var title in isDone ? StillListed(titles) : PutRightBefore(titles))
            {
                if (await LookAtAsync(server, title) is { } problem)
                {
                    found.Add(problem);
                }
            }

            if (!isDone)
            {
                _record.Record(Actor.System, DoneAction, "mediaserver", type.ToString(), $"{found.Count} repaired before turned out wrong");
            }

            return found;
        }

        private List<KnownTitle> StillListed(IReadOnlyList<KnownTitle> titles)
        {
            var listed = _problems.All().Where(p => p.LookedBack).Select(p => (p.BackendId, p.ItemId)).ToHashSet();

            return titles.Where(t => listed.Contains((t.BackendId, t.ItemId))).ToList();
        }

        private List<KnownTitle> PutRightBefore(IReadOnlyList<KnownTitle> titles)
        {
            var repaired = _audit.ForAction(MediaServerFixes.ResultAction).Where(a => a.Detail?.Contains(WentWell) == true).Select(a => a.TargetId).ToHashSet();
            var corrected = _audit.ForAction(MatchCheck.CorrectedAction).Select(a => a.Detail ?? string.Empty).ToList();

            return titles.Where(t => t.FileCount > 0 && (repaired.Contains($"{t.BackendId}:{t.ItemId}") || corrected.Exists(d => d.StartsWith($"{t.Name} ", StringComparison.Ordinal)))).ToList();
        }

        // Every other title of the name is what it could have been.
        private async Task<LibraryProblem> LookAtAsync(MediaServerDefinition server, KnownTitle title)
        {
            var instance = _backends.Find(title.BackendId);
            var named = await _backends.ApiFor(instance).LookupAsync(instance.Config, TitleNames.WithoutYear(title.Title.Title));

            foreach (var other in named.Select(n => MediaServerTitles.Of(title.Title.Type, n)).Where(n => IsNamesake(title.Title, n)))
            {
                if (await _judge.LookBackAsync(instance, server.Name, title, other, _requests.IsRequested(title.BackendId, title.ItemId)) is { } problem)
                {
                    return problem;
                }
            }

            return null;
        }

        private static bool IsNamesake(MediaServerTitle title, MediaServerTitle other) =>
            !title.Ids.Intersect(other.Ids).Any() && TitleNames.SameWords(TitleNames.WithoutYear(title.Title), TitleNames.WithoutYear(other.Title));
    }
}
