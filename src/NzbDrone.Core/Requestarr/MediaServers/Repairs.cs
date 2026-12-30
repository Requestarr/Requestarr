using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Admin;
using Requestarr.Core.Audit;
using Requestarr.Core.Discord.Gateway;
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
                // The admins hear of an app or server that's away, and of a wrong file; anything else is only the member's to know.
                if (fix.Repair.Away is { } away)
                {
                    await _feed.FailedAsync(AdminFeedKind.Repair, user.Id, (pick.Title.BackendId, pick.Title.ItemId), NewsOf(fix, RepairText.Unreached(away)));
                }
                else if (fix.Repair.WrongTitle != null)
                {
                    var found = RepairText.OfWrongFiles(fix, _fixes.ServerName).Result;
                    _audit.Record(actor, MediaServerFixes.ResultAction, "title", $"{fix.BackendId}:{fix.ItemId}", $"{fix.Label}: {found}");
                    await _feed.FailedAsync(AdminFeedKind.Repair, user.Id, (pick.Title.BackendId, pick.Title.ItemId), NewsOf(fix, found));
                    _problems.HasWrongFiles(fix);
                }

                return ServiceResult.Fail(fix.Message);
            }

            fix.Repair.FeedCardId = await _feed.AskedAsync(AdminFeedKind.Repair, user.Id, NewsOf(fix, RepairText.Repairing));

            if (!_fixes.Start(fix, actor))
            {
                await _feed.ResultAsync(fix.Repair.FeedCardId, RepairText.RepairedAlready);
                return ServiceResult.Fail(RepairText.BeingRepaired);
            }

            return ServiceResult.Ok(RepairText.Started(fix.Label));
        }

        private static AdminFeedNews NewsOf(MediaServerFix fix, string result) => new(fix.Label, RepairText.Why(fix.Repair.Reason), result);

        public void Handle(RepairEndedEvent message) => EndAsync(message.Fix, message.State).GetAwaiter().GetResult();

        private async Task EndAsync(MediaServerFix fix, MediaServerFixState? state)
        {
            // One asked before the update that brought /repair has no reason with it.
            fix.Repair ??= new Repair { Reason = RepairReason.Missing, Shown = ShownState.Missing };
            var user = fix.UserId.GetValueOrDefault();
            var outcome = RepairText.Of(fix, state, _fixes.ServerName);

            _audit.Record(Actor.System, MediaServerFixes.ResultAction, "title", $"{fix.BackendId}:{fix.ItemId}", $"{fix.Label}: {outcome.Result}");
            await _feed.ResultAsync(fix.Repair.FeedCardId, outcome.Result);

            if (outcome.NeedsAdmin)
            {
                _problems.Asked(fix, new RepairAsker(user, _requests.DisplayName(user), fix.Repair.Reason, fix.Repair.FeedCardId));
            }
            else if (fix.Repair.WrongTitle != null)
            {
                _problems.HasWrongFiles(fix);
            }

            await _requests.NotifyAsync(user, outcome.Answer);
        }
    }

    // How a repair that waited for an admin ended, until whoever asked has been told.
    public class RepairAnswer : ModelBase
    {
        public List<RepairAsker> Askers { get; set; }

        // To them, and to the admins.
        public string Answer { get; set; }
        public string Result { get; set; }
    }

    public interface IRepairAnswerRepository : IBasicRepository<RepairAnswer>
    {
    }

    public class RepairAnswerRepository : BasicRepository<RepairAnswer>, IRepairAnswerRepository
    {
        public RepairAnswerRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }
    }

    // Tells whoever waits for an admin, and the admins' feed, how it ended.
    public interface IRepairAskers
    {
        // Kept until they're told.
        void Owe(List<RepairAsker> askers, RepairOutcome outcome);

        // Everything that's owed; nothing while Discord is away.
        Task TellAsync();
    }

    public class RepairAskers : IRepairAskers
    {
        private readonly object _taking = new();
        private readonly IRepairAnswerRepository _answers;
        private readonly IAdminFeed _feed;
        private readonly IRequestService _requests;
        private readonly IDiscordGuildGateway _gateway;

        public RepairAskers(IRepairAnswerRepository answers, IAdminFeed feed, IRequestService requests, IDiscordGuildGateway gateway)
        {
            _answers = answers;
            _feed = feed;
            _requests = requests;
            _gateway = gateway;
        }

        public void Owe(List<RepairAsker> askers, RepairOutcome outcome) =>
            _answers.Insert(new RepairAnswer { Askers = askers, Answer = outcome.Answer, Result = outcome.Result });

        public async Task TellAsync()
        {
            while (_gateway.IsConnected && Next() is { } answer)
            {
                foreach (var asker in answer.Askers)
                {
                    await _feed.ResultAsync(asker.FeedCardId, answer.Result);
                }

                foreach (var user in answer.Askers.Select(a => a.UserId).Distinct())
                {
                    await _requests.NotifyAsync(user, answer.Answer);
                }
            }
        }

        // Taken by one teller only, so nobody hears it twice.
        private RepairAnswer Next()
        {
            lock (_taking)
            {
                var next = _answers.All().MinBy(a => a.Id);

                if (next != null)
                {
                    _answers.Delete(next);
                }

                return next;
            }
        }
    }
}
