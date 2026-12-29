using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Messaging.Commands;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Remakes;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // Every minute: how each title being put right on a media server is getting on.
    public class MediaServerFixCheckCommand : Command
    {
        public override bool SendUpdatesToClient => false;
    }

    // Once a day, or with Check now: what the apps have, next to what the media server shows.
    public class MediaServerLibraryCheckCommand : Command
    {
        public override bool SendUpdatesToClient => true;
    }

    // What's wrong on the media server, found by comparing it with the apps. Titles someone requested are put right without
    // asking; the rest waits for an admin.
    public interface IMediaServerProblems
    {
        IReadOnlyList<MediaServerProblem> All();

        // Compares now. What's to be put right by itself goes on behind it.
        Task CheckAsync();

        // What an admin said to leave alone.
        IReadOnlyList<MediaServerProblem> Ignored();

        MediaServerProblem Find(int id);

        // What the row says its button does.
        ServiceResult Fix(int id, Actor admin);

        // Only those that need no answer first.
        ServiceResult FixAll(Actor admin);

        // What FixAll would do, to be asked first; null when that's nothing.
        string FixAllQuestion();

        ServiceResult Ignore(int id, Actor admin);

        ServiceResult StopIgnoring(int id, Actor admin);

        // A member's repair that only an admin can finish: it's on the list, ignored before or not, until the asker is told.
        void Asked(MediaServerFix repair, RepairAsker asker);
    }

    public class MediaServerProblems : IMediaServerProblems, IExecute<MediaServerLibraryCheckCommand>, IExecute<MediaServerFixCheckCommand>
    {
        public const string IgnoreAction = "mediaserver.problem.ignore";
        public const string StopIgnoringAction = "mediaserver.problem.stopignoring";

        // As many files as a row keeps for its details.
        private const int FilesKept = 200;

        // An entry that's no app's title is only let go by a look this recent: its disk can have gone away since.
        private static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(10);
        private static readonly TimeSpan TellAgainAfter = TimeSpan.FromHours(1);

        // How long a title waits for an app or a server that can't be asked. Then the next check that can queues it again.
        private static readonly TimeSpan WaitFor = TimeSpan.FromHours(1);

        // The rows are read and changed by a check, the repairs behind it and whoever presses Fix.
        private readonly object _changing = new();
        private readonly IMediaServerProblemRepository _problems;
        private readonly IMediaServerFactory _servers;
        private readonly IMediaServerFixes _fixes;
        private readonly ILibraryCheck _check;
        private readonly IWrongFiles _wrongFiles;
        private readonly IBackendService _backends;
        private readonly IRequestRepository _requests;
        private readonly IRepairAskers _askers;
        private readonly IGuildSetupService _guildSetup;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IAuditService _audit;
        private readonly Logger _logger;

        // When each kind was last compared, and when each row's title was put right.
        private readonly Dictionary<ContentType, DateTime> _compared = new();
        private readonly Dictionary<string, DateTime> _putRight = new();

        // What the members who asked are still to be told.
        private readonly ConcurrentQueue<(List<RepairAsker> Askers, RepairOutcome Outcome)> _answers = new();

        // The row being put right now; null while none is.
        private int? _current;

        // Checks going on now: the admins hear once they're through.
        private int _checks;
        private bool _isTelling;
        private DateTime _tellAfter;

        public MediaServerProblems(IMediaServerProblemRepository problems,
                                   IMediaServerFactory servers,
                                   IMediaServerFixes fixes,
                                   ILibraryCheck check,
                                   IWrongFiles wrongFiles,
                                   IBackendService backends,
                                   IRequestRepository requests,
                                   IRepairAskers askers,
                                   IGuildSetupService guildSetup,
                                   IDiscordGuildGateway gateway,
                                   IAuditService audit,
                                   Logger logger)
        {
            _problems = problems;
            _servers = servers;
            _fixes = fixes;
            _check = check;
            _wrongFiles = wrongFiles;
            _backends = backends;
            _requests = requests;
            _askers = askers;
            _guildSetup = guildSetup;
            _gateway = gateway;
            _audit = audit;
            _logger = logger;
        }

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        // Repairs outlast the check and the button press. Tests run them in line.
        public Func<Func<Task>, Task> Background { get; set; } = work => Task.Run(work);

        public void Execute(MediaServerLibraryCheckCommand message)
        {
            try
            {
                CheckAsync().GetAwaiter().GetResult();
            }
            catch (MediaServerException ex)
            {
                throw new CommandFailedException(ex.Message, ex);
            }
        }

        public void Execute(MediaServerFixCheckCommand message)
        {
            _fixes.CheckAsync().GetAwaiter().GetResult();
            SettleLeftWorking();
            _ = Background(RepairAsync);
        }

        public IReadOnlyList<MediaServerProblem> All() => Rows(p => p.State is not (MediaServerProblemState.Fixed or MediaServerProblemState.Ignored));

        public IReadOnlyList<MediaServerProblem> Ignored() => Rows(p => p.State == MediaServerProblemState.Ignored);

        public MediaServerProblem Find(int id) => _problems.Find(id);

        private List<MediaServerProblem> Rows(Func<MediaServerProblem, bool> isWanted) => _problems.All().Where(isWanted).OrderBy(p => p.Title, StringComparer.OrdinalIgnoreCase).ToList();

        public async Task CheckAsync()
        {
            var server = _servers.All().FirstOrDefault(d => d.Enable);
            var types = _backends.All().Where(b => b.Enable).Select(DiscordText.TypeOf).Distinct().ToList();

            lock (_changing)
            {
                var gone = _problems.All().Where(p => p.State == MediaServerProblemState.Ignored ? IsGone(p) : p.ServerId != server?.Id || !types.Contains(p.ContentType)).ToList();
                gone.ForEach(p => Answer(p, RepairText.Dropped(p.Title)));
                _problems.Remove(gone);
            }

            if (server == null)
            {
                _ = Background(TellAskersAsync);
                return;
            }

            Interlocked.Increment(ref _checks);

            try
            {
                foreach (var type in types)
                {
                    if (await CompareAsync(server, type) is { } found)
                    {
                        await LookAtAskedAsync(type, found);
                    }
                }
            }
            finally
            {
                Interlocked.Decrement(ref _checks);
            }

            _ = Background(RepairAsync);
        }

        // What members asked about and the comparison doesn't show: right by now, gone, or still an admin's to look at.
        private async Task LookAtAskedAsync(ContentType type, IReadOnlyList<MediaServerProblem> found)
        {
            var keys = found.Select(p => p.Key).ToHashSet();

            foreach (var asked in All().Where(p => p.Askers.Count > 0 && p.State == MediaServerProblemState.Open && p.ContentType == type && !keys.Contains(p.Key)))
            {
                var now = await _fixes.LookAsync(type, asked.BackendId, asked.ItemId);

                if (now is TitleNow.Unsure or TitleNow.Wrong)
                {
                    continue;
                }

                lock (_changing)
                {
                    if (_problems.Find(asked.Id) is { State: MediaServerProblemState.Open } row)
                    {
                        Answer(row, now == TitleNow.Right ? RepairText.RightNow(row.Title, _fixes.ServerName) : RepairText.Gone(row.Title));
                        _problems.Remove(new List<MediaServerProblem> { row });
                    }
                }
            }
        }

        public void Asked(MediaServerFix repair, RepairAsker asker)
        {
            lock (_changing)
            {
                var row = new MediaServerProblem
                {
                    ServerId = repair.ServerId,
                    ContentType = repair.ContentType,
                    BackendId = repair.BackendId,
                    ItemId = repair.ItemId,
                    Title = Titles.WithYear(repair.Title, repair.Year),
                    Problem = repair.Reason?.FirstCharToUpper(),
                    Plan = RepairText.ByHand,
                    Folder = repair.Folder,
                    Files = repair.Files.Take(FilesKept).ToList(),
                    Found = Clock()
                };

                // One that was put right just before, and isn't, is a new one.
                if (_problems.All().FirstOrDefault(p => p.ServerId == row.ServerId && p.Key == row.Key) is { } known)
                {
                    if (known.State == MediaServerProblemState.Fixed)
                    {
                        row.Id = known.Id;
                    }
                    else
                    {
                        row = known;
                        row.Reason = repair.Reason?.FirstCharToUpper();
                        row.Tried = Clock();
                    }
                }

                row.State = row.IsWaiting ? row.State : MediaServerProblemState.Open;
                row.Askers.Add(asker);
                row.Told = false;
                _problems.Upsert(row);
            }

            _ = Background(() => LookIntoAsync(repair));
        }

        // The comparison knows more of what's wrong than the repair, and whether anything can be done about it.
        private async Task LookIntoAsync(MediaServerFix repair)
        {
            Interlocked.Increment(ref _checks);

            try
            {
                if (_servers.All().FirstOrDefault(d => d.Id == repair.ServerId && d.Enable) is { } server)
                {
                    await CompareAsync(server, repair.ContentType);
                }
            }
            catch (MediaServerException ex)
            {
                _logger.Debug(ex, "What's wrong with {0} is looked into with the next check", repair.Label);
            }
            finally
            {
                Interlocked.Decrement(ref _checks);
            }

            await RepairAsync();
        }

        // Whoever asked about it is told, once the rows are let go of.
        private void Answer(MediaServerProblem row, RepairOutcome outcome)
        {
            if (row.Askers.Count > 0)
            {
                _answers.Enqueue((row.Askers, outcome));
                row.Askers = new List<RepairAsker>();
            }
        }

        private async Task TellAskersAsync()
        {
            while (_answers.TryDequeue(out var answer))
            {
                await _askers.TellAsync(answer.Askers, answer.Outcome);
            }
        }

        // What an admin ignored stays so while its server or its app is only switched off.
        private bool IsGone(MediaServerProblem problem) =>
            !_servers.All().Exists(d => d.Id == problem.ServerId) || (problem.BackendId > 0 && _backends.All().All(b => b.Id != problem.BackendId));

        // The rows it found; null when an app can't be asked.
        private async Task<IReadOnlyList<MediaServerProblem>> CompareAsync(MediaServerDefinition server, ContentType type)
        {
            var started = Clock();

            if (await _check.CompareAsync(server, type) is not { } problems)
            {
                return null;
            }

            var found = problems.Select(p => RowOf(server, p)).DistinctBy(p => p.Key).ToList();
            Keep(server, type, found, started);

            return found;
        }

        public ServiceResult Fix(int id, Actor admin)
        {
            ServiceResult result;

            lock (_changing)
            {
                if (_problems.Find(id) is not { State: MediaServerProblemState.Open } problem)
                {
                    return ServiceResult.Fail(MediaServerProblemText.NotThereAnyMore);
                }

                if (problem.Fix == ProblemFix.None)
                {
                    return ServiceResult.Fail(problem.Plan ?? MediaServerProblemText.CheckFirst);
                }

                Queue(problem, admin);
                result = ServiceResult.Ok(MediaServerProblemText.Fixing(problem.Title));
            }

            _ = Background(RepairAsync);

            return result;
        }

        public ServiceResult FixAll(Actor admin)
        {
            ServiceResult result;

            lock (_changing)
            {
                var open = _problems.All().Where(p => p.State == MediaServerProblemState.Open && p.IsSure).ToList();

                if (open.Count == 0)
                {
                    return ServiceResult.Fail(MediaServerProblemText.NothingToFix);
                }

                open.ForEach(p => Queue(p, admin));
                result = ServiceResult.Ok(MediaServerProblemText.FixingAll(open.Count));
            }

            _ = Background(RepairAsync);

            return result;
        }

        public string FixAllQuestion() => MediaServerProblemText.FixAllQuestion(All());

        private void Queue(MediaServerProblem problem, Actor admin)
        {
            problem.State = MediaServerProblemState.Queued;
            problem.ByItself = false;
            problem.FixId = null;
            _problems.Update(problem);
            _audit.Record(admin, MediaServerFixes.AskAction, "title", $"{problem.BackendId}:{problem.ItemId}", $"{problem.Title} on {_fixes.ServerName}");
        }

        public ServiceResult Ignore(int id, Actor admin)
        {
            var result = Move(id, MediaServerProblemState.Open, MediaServerProblemState.Ignored, admin, IgnoreAction);
            _ = Background(TellAskersAsync);

            return result;
        }

        public ServiceResult StopIgnoring(int id, Actor admin) =>
            Move(id, MediaServerProblemState.Ignored, MediaServerProblemState.Open, admin, StopIgnoringAction);

        private ServiceResult Move(int id, MediaServerProblemState from, MediaServerProblemState to, Actor admin, string action)
        {
            lock (_changing)
            {
                if (_problems.Find(id) is not { } problem || problem.State != from)
                {
                    return ServiceResult.Fail(MediaServerProblemText.NotThereAnyMore);
                }

                // Its problem stands, and the admins know of it.
                problem.State = to;
                problem.ByItself = false;
                problem.Told = true;
                Answer(problem, RepairText.LeftAlone(problem.Title));
                _problems.Update(problem);
                _audit.Record(admin, action, "title", $"{problem.BackendId}:{problem.ItemId}", $"{problem.Title} on {_fixes.ServerName}");

                return ServiceResult.Ok(to == MediaServerProblemState.Ignored ? MediaServerProblemText.Ignoring(problem.Title) : MediaServerProblemText.NoLongerIgnored(problem.Title));
            }
        }

        // The rows become what was found: new ones added, ones that came right taken away. What was put right since the server
        // was read isn't wrong any more.
        private void Keep(MediaServerDefinition server, ContentType type, IReadOnlyList<MediaServerProblem> found, DateTime started)
        {
            lock (_changing)
            {
                var rows = _problems.All().Where(p => p.ServerId == server.Id && p.ContentType == type).ToDictionary(p => p.Key);
                var now = found.Where(p => !(_putRight.TryGetValue(p.Key, out var since) && since >= started)).ToList();
                var keys = now.Select(p => p.Key).ToHashSet();
                _compared[type] = started;

                // What a member asked about stays until they're told.
                _problems.Remove(rows.Values.Where(p => !keys.Contains(p.Key) && p.Askers.Count == 0 && p.State is MediaServerProblemState.Open or MediaServerProblemState.Queued).ToList());

                foreach (var problem in now)
                {
                    problem.ByItself &= _requests.IsRequested(problem.BackendId, problem.ItemId);
                    KeepOne(rows.GetValueOrDefault(problem.Key), problem);
                }
            }
        }

        // Whatever is known of it by now, and whether it's its turn.
        private void KeepOne(MediaServerProblem row, MediaServerProblem problem)
        {
            if (row?.IsWaiting == true)
            {
                return;
            }

            var isKnown = row?.State is MediaServerProblemState.Open or MediaServerProblemState.Ignored && row.Problem == problem.Problem && row.Title == problem.Title;
            var wasTried = isKnown && row.ByItself;
            problem.Id = row?.Id ?? 0;
            problem.Askers = row?.Askers ?? problem.Askers;

            if (isKnown)
            {
                problem.Told = row.Told;
                problem.Reason = row.Reason;
                problem.Tried = row.Tried;
                problem.Found = row.Found;
            }

            if (row?.State == MediaServerProblemState.Ignored)
            {
                problem.State = MediaServerProblemState.Ignored;
                problem.ByItself = false;
            }
            else
            {
                problem.State = problem.ByItself && !wasTried ? MediaServerProblemState.Queued : MediaServerProblemState.Open;
                problem.ByItself |= wasTried;
            }

            // An open list still has the old button, whose answer was about something else: it finds the row gone.
            if (row != null && (row.Fix != problem.Fix || row.Plan != problem.Plan))
            {
                _problems.Remove(new List<MediaServerProblem> { row });
                problem.Id = 0;
            }

            _problems.Upsert(problem);
        }

        private MediaServerProblem RowOf(MediaServerDefinition server, LibraryProblem found) => new()
        {
            ServerId = server.Id,
            ContentType = found.Type,
            BackendId = found.BackendId,
            ItemId = found.ItemId,
            Library = found.Library,
            Entries = found.Entries.ToList(),
            Title = found.Title,
            Problem = found.Problem,
            Says = found.Says,
            Fix = found.Fix,
            Plan = found.Plan,
            Folder = found.Folder,
            Files = found.Files.Take(FilesKept).ToList(),
            ShownAs = found.ShownAs,
            ShownKey = found.ShownKey,
            Answer = found.Answer,
            Why = found.Why,
            Sides = found.Sides.ToList(),
            WrongFiles = found.Wrong.ToList(),
            ByItself = found.IsCertain && found.Fix != ProblemFix.None,
            Found = Clock()
        };

        // One title at a time, so the server can go on with its own work. The admins hear once it's through.
        private async Task RepairAsync()
        {
            // Apps whose titles have to wait for the next minute's check: they, or the server, can't be asked now.
            var waiting = new HashSet<int>();
            await TellAskersAsync();

            while (Next(waiting) is { } problem)
            {
                var fix = await PutRightAsync(problem);

                lock (_changing)
                {
                    try
                    {
                        if (_problems.Find(problem.Id) is { } row)
                        {
                            Settle(row, fix);
                        }
                    }
                    finally
                    {
                        _current = null;
                    }
                }

                await TellAskersAsync();

                if (fix is { Unreached: true })
                {
                    waiting.Add(problem.BackendId);
                }
            }

            await TellAdminsAsync();
        }

        // Null when it couldn't be tried at all.
        private async Task<MediaServerFix> PutRightAsync(MediaServerProblem problem)
        {
            try
            {
                if (problem.Fix == ProblemFix.Replace)
                {
                    return await ReplaceAsync(problem);
                }

                if (problem.Entries.Count == 1 && !IsFresh(problem.ContentType) && !await IsFoundAgainAsync(problem))
                {
                    return new MediaServerFix { Finished = Clock(), Reason = MediaServerText.NotSurelyGone(problem.Title) };
                }

                return await _fixes.RepairAsync(problem);
            }
            catch (MediaServerException ex)
            {
                return new MediaServerFix { Finished = Clock(), Reason = ex.Message, Unreached = true };
            }
            catch (BackendException ex)
            {
                return new MediaServerFix { Finished = Clock(), Reason = ex.Message };
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Putting {0} right on the media server failed", problem.Title);
                return null;
            }
        }

        // The app gets the title's own files: the server follows once they're in.
        private async Task<MediaServerFix> ReplaceAsync(MediaServerProblem problem)
        {
            if (_backends.Find(problem.BackendId) is not { Enable: true } instance)
            {
                return new MediaServerFix { Finished = Clock(), Reason = MediaServerProblemText.AppGone };
            }

            var count = await _wrongFiles.ReplaceAsync(instance, problem.ContentType, problem.ItemId, problem.WrongFiles);

            if (count == 0)
            {
                return new MediaServerFix { Finished = Clock(), Reason = MediaServerProblemText.FilesGone(instance.Name) };
            }

            _audit.Record(Actor.System, MediaServerFixes.ResultAction, "title", $"{problem.BackendId}:{problem.ItemId}", MediaServerProblemText.Replaced(problem.Title, count));

            return new MediaServerFix { Finished = Clock(), Succeeded = true };
        }

        private bool IsFresh(ContentType type)
        {
            lock (_changing)
            {
                return _compared.TryGetValue(type, out var compared) && Clock() - compared < FreshFor;
            }
        }

        private async Task<bool> IsFoundAgainAsync(MediaServerProblem problem) =>
            _servers.All().FirstOrDefault(d => d.Enable) is { } server && await CompareAsync(server, problem.ContentType) is { } found && found.Any(p => p.Key == problem.Key);

        // Null when nothing's left, or another run is at it.
        private MediaServerProblem Next(HashSet<int> waiting)
        {
            lock (_changing)
            {
                if (_current != null || _problems.All().Where(p => p.State == MediaServerProblemState.Queued && !waiting.Contains(p.BackendId)).MinBy(p => p.Id) is not { } next)
                {
                    return null;
                }

                next.State = MediaServerProblemState.Working;
                _problems.Update(next);
                _current = next.Id;

                return next;
            }
        }

        // The ones a slow server was still at, and any a restart cut off.
        private void SettleLeftWorking()
        {
            lock (_changing)
            {
                foreach (var row in _problems.All().Where(p => p.State == MediaServerProblemState.Working && p.Id != _current).ToList())
                {
                    if (row.FixId is { } id && _fixes.Find(id) is { } fix)
                    {
                        Settle(row, fix);
                    }
                    else
                    {
                        row.State = MediaServerProblemState.Queued;
                        _problems.Update(row);
                    }
                }
            }
        }

        private void Settle(MediaServerProblem row, MediaServerFix fix)
        {
            if (fix is { Succeeded: true })
            {
                _putRight[row.Key] = Clock();
                Answer(row, Ended(row));
            }

            row.Tried = Clock();

            if (fix is { IsOpen: true })
            {
                row.FixId = fix.Id;
            }
            else if (fix is { Unreached: true } && row.ByItself)
            {
                // Nothing was tried, so its turn comes again.
                row.ByItself = Clock() - row.Found < WaitFor;
                row.State = row.ByItself ? MediaServerProblemState.Queued : MediaServerProblemState.Open;
                row.Reason = row.ByItself ? null : fix.Reason?.FirstCharToUpper();
                row.FixId = null;
            }
            else if (fix is { Succeeded: true } && !row.ByItself)
            {
                _problems.Remove(new List<MediaServerProblem> { row });
                return;
            }
            else
            {
                row.State = fix is { Succeeded: true } ? MediaServerProblemState.Fixed : MediaServerProblemState.Open;
                row.Reason = fix?.Reason?.FirstCharToUpper();
            }

            _problems.Update(row);
        }

        private RepairOutcome Ended(MediaServerProblem row)
        {
            if (row.Fix == ProblemFix.Replace)
            {
                return RepairText.GettingNewCopy(row.Title);
            }

            return row.ByItself ? RepairText.RightNow(row.Title, _fixes.ServerName) : RepairText.FixedByAdmin(row.Title, _fixes.ServerName);
        }

        // Nothing is posted about what they've heard of before. What can't be posted now is kept for later.
        private async Task TellAdminsAsync()
        {
            if (_fixes.ServerName is not { } server || !ulong.TryParse(_guildSetup.GetConfig()?.AdminChannelId, out var channel) || StartTelling() is not { } news)
            {
                return;
            }

            var isTold = false;

            try
            {
                await _gateway.SendMessageAsync(channel, MediaServerProblemText.Summary(server, news.Count(p => p.State == MediaServerProblemState.Fixed), news.Count(p => p.State == MediaServerProblemState.Open)));
                isTold = true;
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Could not tell the admins what the media server shows wrong");
            }

            FinishTelling(news, isTold);
        }

        // What the admins are told: every row that's fixed or open. Null while there's nothing new, or it isn't the time.
        private List<MediaServerProblem> StartTelling()
        {
            lock (_changing)
            {
                var rows = _problems.All().Where(p => p.State != MediaServerProblemState.Ignored).ToList();

                if (_checks > 0 || _isTelling || Clock() < _tellAfter || rows.Exists(p => p.IsWaiting) || rows.TrueForAll(p => p.State == MediaServerProblemState.Open && p.Told))
                {
                    return null;
                }

                _isTelling = true;
                return rows;
            }
        }

        private void FinishTelling(List<MediaServerProblem> news, bool isTold)
        {
            lock (_changing)
            {
                _isTelling = false;

                if (!isTold)
                {
                    _tellAfter = Clock() + TellAgainAfter;
                    return;
                }

                // As they are by now: somebody can have pressed Fix meanwhile.
                var ids = news.Select(p => p.Id).ToHashSet();
                var rows = _problems.All().Where(p => ids.Contains(p.Id)).ToList();
                var open = rows.Where(p => p.State is not (MediaServerProblemState.Fixed or MediaServerProblemState.Ignored)).ToList();
                _problems.Remove(rows.Where(p => p.State == MediaServerProblemState.Fixed).ToList());
                open.ForEach(p => p.Told = true);
                _problems.UpdateMany(open);
            }
        }
    }
}
