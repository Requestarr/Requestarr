using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Admin;
using Requestarr.Core.Audit;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // /repair: a member has a title put right on the media server, and always hears what was done. What the files don't
    // clearly settle is never changed: it goes to the admins, with who asked and why.
    public interface IRepairs
    {
        Task<ServiceResult> AskAsync(RequestarrUser user, Actor actor, RepairPick pick);
    }

    public class Repairs : IRepairs, IHandle<RepairEndedEvent>
    {
        private readonly IMediaServerFixes _fixes;
        private readonly IMediaServerProblems _problems;
        private readonly IAdminFeed _feed;
        private readonly IRequestService _requests;
        private readonly IAuditService _audit;

        public Repairs(IMediaServerFixes fixes, IMediaServerProblems problems, IAdminFeed feed, IRequestService requests, IAuditService audit)
        {
            _fixes = fixes;
            _problems = problems;
            _feed = feed;
            _requests = requests;
            _audit = audit;
        }

        public async Task<ServiceResult> AskAsync(RequestarrUser user, Actor actor, RepairPick pick)
        {
            var fix = await _fixes.ReadyAsync(user, pick);

            if (fix.Message != null)
            {
                // The admins hear of a server that's away; anything else is only the member's to know.
                if (fix.Unreached && fix.Label != null)
                {
                    await TellFeedAsync(user, fix, RepairText.Unreached(_fixes.ServerName));
                }

                return ServiceResult.Fail(fix.Message);
            }

            fix.Repair.FeedCardId = await TellFeedAsync(user, fix, RepairText.Repairing);

            if (!_fixes.Start(fix, actor))
            {
                await _feed.ResultAsync(fix.Repair.FeedCardId, RepairText.RepairedAlready);
                return ServiceResult.Fail(RepairText.BeingRepaired);
            }

            return ServiceResult.Ok(RepairText.Started(fix.Label));
        }

        private Task<int> TellFeedAsync(RequestarrUser user, MediaServerFix fix, string result) =>
            _feed.AskedAsync(AdminFeedKind.Repair, user.Id, new AdminFeedNews(fix.Label, RepairText.Why(fix.Repair.Reason), result));

        public void Handle(RepairEndedEvent message) => EndAsync(message.Fix, message.State).GetAwaiter().GetResult();

        private async Task EndAsync(MediaServerFix fix, MediaServerFixState? state)
        {
            // One asked before the update that brought /repair has no reason with it.
            fix.Repair ??= new Repair { Reason = RepairReason.Missing, Shown = ShownState.Missing };
            var user = fix.UserId.GetValueOrDefault();
            var outcome = RepairText.Of(fix, state, _fixes.ServerName);

            _audit.Record(Actor.System, MediaServerFixes.ResultAction, "title", $"{fix.BackendId}:{fix.ItemId}", $"{fix.Label}: {outcome.Result}");
            await _feed.ResultAsync(fix.Repair.FeedCardId, outcome.Result);
            await _requests.NotifyAsync(user, outcome.Answer);

            if (outcome.NeedsAdmin)
            {
                _problems.Asked(fix, new RepairAsker(user, _requests.DisplayName(user), fix.Repair.Reason, fix.Repair.FeedCardId));
            }
        }
    }

    // Tells whoever waits for an admin, and the admins' feed, how it ended.
    public interface IRepairAskers
    {
        Task TellAsync(IReadOnlyCollection<RepairAsker> askers, RepairOutcome outcome);
    }

    public class RepairAskers : IRepairAskers
    {
        private readonly IAdminFeed _feed;
        private readonly IRequestService _requests;

        public RepairAskers(IAdminFeed feed, IRequestService requests)
        {
            _feed = feed;
            _requests = requests;
        }

        public async Task TellAsync(IReadOnlyCollection<RepairAsker> askers, RepairOutcome outcome)
        {
            foreach (var asker in askers)
            {
                await _feed.ResultAsync(asker.FeedCardId, outcome.Result);
            }

            foreach (var user in askers.Select(a => a.UserId).Distinct())
            {
                await _requests.NotifyAsync(user, outcome.Answer);
            }
        }
    }
}
