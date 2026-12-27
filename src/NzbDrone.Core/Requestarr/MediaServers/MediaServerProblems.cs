using System;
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
using Requestarr.Core.Discord.Interactions;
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

        ServiceResult Fix(int id, Actor admin);

        ServiceResult FixAll(Actor admin);
    }

    public class MediaServerProblems : IMediaServerProblems, IExecute<MediaServerLibraryCheckCommand>, IExecute<MediaServerFixCheckCommand>
    {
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
        private readonly IBackendService _backends;
        private readonly IRequestRepository _requests;
        private readonly IGuildSetupService _guildSetup;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IAuditService _audit;
        private readonly Logger _logger;

        // When each kind was last compared, and when each row's title was put right.
        private readonly Dictionary<ContentType, DateTime> _compared = new();
        private readonly Dictionary<string, DateTime> _putRight = new();

        // The row being put right now; null while none is.
        private int? _current;

        // Checks going on now: the admins hear once they're through.
        private int _checks;
        private bool _isTelling;
        private DateTime _tellAfter;

        public MediaServerProblems(IMediaServerProblemRepository problems,
                                   IMediaServerFactory servers,
                                   IMediaServerFixes fixes,
                                   IBackendService backends,
                                   IRequestRepository requests,
                                   IGuildSetupService guildSetup,
                                   IDiscordGuildGateway gateway,
                                   IAuditService audit,
                                   Logger logger)
        {
            _problems = problems;
            _servers = servers;
            _fixes = fixes;
            _backends = backends;
            _requests = requests;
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

        public IReadOnlyList<MediaServerProblem> All() => _problems.All().Where(p => p.State != MediaServerProblemState.Fixed).OrderBy(p => p.Title, StringComparer.OrdinalIgnoreCase).ToList();

        public async Task CheckAsync()
        {
            var server = _servers.All().FirstOrDefault(d => d.Enable);
            var types = _backends.All().Where(b => b.Enable).Select(DiscordText.TypeOf).Distinct().ToList();

            lock (_changing)
            {
                _problems.Remove(_problems.All().Where(p => p.ServerId != server?.Id || !types.Contains(p.ContentType)).ToList());
            }

            if (server == null)
            {
                return;
            }

            Interlocked.Increment(ref _checks);

            try
            {
                foreach (var type in types)
                {
                    await CompareAsync(server, type);
                }
            }
            finally
            {
                Interlocked.Decrement(ref _checks);
            }

            _ = Background(RepairAsync);
        }

        // The rows it found; null when an app can't be asked: all its titles would look like nobody's.
        private async Task<IReadOnlyList<MediaServerProblem>> CompareAsync(MediaServerDefinition server, ContentType type)
        {
            var started = Clock();

            if (await TitlesAsync(type) is not { } titles)
            {
                return null;
            }

            var found = _servers.GetInstance(server).Compare(type, titles).Select(f => RowOf(server, f)).DistinctBy(p => p.Key).ToList();
            Keep(type, found, started);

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
                var open = _problems.All().Where(p => p.State == MediaServerProblemState.Open).ToList();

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

        private void Queue(MediaServerProblem problem, Actor admin)
        {
            problem.State = MediaServerProblemState.Queued;
            problem.ByItself = false;
            problem.FixId = null;
            _problems.Update(problem);
            _audit.Record(admin, MediaServerFixes.AskAction, "title", $"{problem.BackendId}:{problem.ItemId}", $"{problem.Title} on {_fixes.ServerName}");
        }

        // Every title the apps for this type have; null when one of them can't be asked now.
        private async Task<IReadOnlyList<KnownTitle>> TitlesAsync(ContentType type)
        {
            var titles = new List<KnownTitle>();

            foreach (var instance in _backends.All().Where(b => b.Enable && DiscordText.TypeOf(b) == type))
            {
                try
                {
                    var places = await _backends.ApiFor(instance).GetPlacesAsync(instance.Config);
                    titles.AddRange(places.Where(p => p.Path != null).Select(p => TitleOf(type, instance, p)));
                }
                catch (BackendException ex)
                {
                    _logger.Warn(ex, "{0} can't be asked for its titles, so they aren't compared this time", instance.Name);
                    return null;
                }
            }

            return titles;
        }

        private KnownTitle TitleOf(ContentType type, BackendInstance instance, LibraryPlace place) =>
            new(instance.Id, place.Title.Id, MediaServerTitles.Of(type, place.Title), place.Path.Replace('\\', '/').TrimEnd('/'), place.FileCount, place.Size) { Files = () => FilesOf(instance, place) };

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

        // The rows become what was found: new ones added, ones that came right taken away. What was put right since the server
        // was read isn't wrong any more.
        private void Keep(ContentType type, IReadOnlyList<MediaServerProblem> found, DateTime started)
        {
            var requested = _requests.WithStatus(RequestStatus.Approved).Concat(_requests.WithStatus(RequestStatus.Available))
                .Where(r => r.HasRequester && r.BackendId > 0 && r.ExternalItemId > 0).Select(r => (r.BackendId.Value, r.ExternalItemId.Value)).ToHashSet();

            lock (_changing)
            {
                var rows = _problems.All().Where(p => p.ContentType == type).ToDictionary(p => p.Key);
                var now = found.Where(p => !(_putRight.TryGetValue(p.Key, out var since) && since >= started)).ToList();
                var keys = now.Select(p => p.Key).ToHashSet();
                _compared[type] = started;

                _problems.Remove(rows.Values.Where(p => !keys.Contains(p.Key) && p.State is MediaServerProblemState.Open or MediaServerProblemState.Queued).ToList());

                foreach (var problem in now)
                {
                    var row = rows.GetValueOrDefault(problem.Key);
                    var isKnown = row?.State == MediaServerProblemState.Open && row.Problem == problem.Problem && row.Title == problem.Title;
                    problem.ByItself &= requested.Contains((problem.BackendId, problem.ItemId));

                    if (row?.IsWaiting == true || (isKnown && (row.ByItself || !problem.ByItself)))
                    {
                        continue;
                    }

                    problem.Id = row?.Id ?? 0;
                    problem.Told = isKnown && row.Told;
                    problem.State = problem.ByItself ? MediaServerProblemState.Queued : MediaServerProblemState.Open;
                    _problems.Upsert(problem);
                }
            }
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
            ByItself = found.IsCertain,
            Found = Clock()
        };

        // One title at a time, so the server can go on with its own work. The admins hear once it's through.
        private async Task RepairAsync()
        {
            // Apps whose titles have to wait for the next minute's check: they, or the server, can't be asked now.
            var waiting = new HashSet<int>();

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
                if (problem.BackendId == 0 && problem.Entries.Count == 0)
                {
                    var isStillAway = await IsFoundAgainAsync(problem);
                    return new MediaServerFix { Finished = Clock(), Succeeded = !isStillAway, Reason = isStillAway ? MediaServerText.DiskAway : null };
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
            catch (Exception ex)
            {
                _logger.Warn(ex, "Putting {0} right on the media server failed", problem.Title);
                return null;
            }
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
            }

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
                var rows = _problems.All().ToList();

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
                var open = rows.Where(p => p.State != MediaServerProblemState.Fixed).ToList();
                _problems.Remove(rows.Where(p => p.State == MediaServerProblemState.Fixed).ToList());
                open.ForEach(p => p.Told = true);
                _problems.UpdateMany(open);
            }
        }
    }

    // Custom IDs of the check's message and its private list.
    public static class MediaServerProblemRoutes
    {
        public const string Show = "msp-show";
        public const string Page = "msp-page";      // msp-page:{page}
        public const string Fix = "msp-fix";        // msp-fix:{page}:{problem}
        public const string FixAll = "msp-fix-all"; // msp-fix-all:{page}
    }

    public static class MediaServerProblemText
    {
        public const string NotThereAnyMore = "That one is already handled.";
        public const string NothingToFix = "There's nothing to fix.";
        public const string ShowLabel = "Show them";
        public const string FixLabel = "Fix";
        public const string FixAllLabel = "Fix all";
        public const string FixingNow = "Fixing…";
        public const string NextLabel = "Next";

        public static string Fixing(string title) => $"Fixing **{title}**.";

        public static string FixingAll(int count) => $"Fixing {Titles(count)}, one at a time.";

        public static string NothingWrong(string server) => $"Nothing is wrong in {server}.";

        // "Plex check: fixed 2 titles. 2 more need a look."
        public static InteractionReply Summary(string server, int fixedCount, int left)
        {
            var done = fixedCount == 0 ? null : $" fixed {Titles(fixedCount)}.";

            if (left == 0)
            {
                return new InteractionReply { Content = $"**{server} check:**{done}" };
            }

            var subject = fixedCount == 0 ? Titles(left) : $"{left} more";
            var need = left == 1 ? "needs" : "need";

            return new InteractionReply
            {
                Content = $"**{server} check:**{done} {subject} {need} a look.",
                Buttons = new List<InteractionButton> { new() { CustomId = MediaServerProblemRoutes.Show, Label = ShowLabel, Style = ButtonStyle.Primary } }
            };
        }

        public static string Line(MediaServerProblem problem) => $"**{problem.Title}**\n{problem.Problem}{(problem.Reason == null ? null : $"\n-# {problem.Reason}")}";

        public static string Range(int first, int last, int all) => $"{first} to {last} of {all}";

        private static string Titles(int count) => count == 1 ? "1 title" : $"{count} titles";
    }
}
