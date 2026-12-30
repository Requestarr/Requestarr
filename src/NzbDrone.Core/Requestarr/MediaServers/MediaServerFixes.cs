using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Remakes;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // Titles missing or wrong on the media server though the app has their files: put right there, never by touching a file.
    public interface IMediaServerFixes
    {
        // The connected server's name, or null while there's none.
        string ServerName { get; }

        // What a member picked for /repair, read from the app and looked at on the server; nothing is done to it yet. Its Message
        // says why it can't be repaired, if so.
        Task<MediaServerFix> ReadyAsync(RequestarrUser user, RepairPick pick);

        // Goes on with it; RepairEndedEvent says how it went. False when the title is being put right already.
        bool Start(MediaServerFix repair, Actor actor);

        // Whether the server shows a title right by now, with nothing done to it.
        Task<TitleNow> LookAsync(ContentType type, int backendId, int itemId);

        // Everything a title has, for an admin in the web app, who reads LatestFor.
        Task<ServiceResult> AskAsync(Actor admin, ContentType type, int backendId, int itemId);

        // An admin's newest ask in the web app for a title; null when there's none from the last day.
        MediaServerFix LatestFor(int backendId, int itemId);

        // A new copy came in: the server is asked to scan it right away, until it's there. Nothing else of the title is touched.
        void Follow(ReplacePick replaced);

        // What a wrong match or a replaced file left behind for this title is cleared.
        void Tidy(ContentType type, int backendId, int itemId);

        // One row of the server's problems, until it's done or the server turns out slow (it goes on then, and Find has it).
        Task<MediaServerFix> RepairAsync(MediaServerProblem problem);

        MediaServerFix Find(int fixId);

        Task CheckAsync();
    }

    public class MediaServerFixes : IMediaServerFixes
    {
        public const string AskAction = "mediaserver.fix";
        public const string ResultAction = "mediaserver.fix.result";

        // How often the server is looked at while whoever asked waits, and for how long before they're told it's slow.
        public static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(3);
        public static readonly TimeSpan SlowAfter = TimeSpan.FromMinutes(3);

        // What isn't right may come right by itself this long after the last thing done. A copy that just came in gets longer:
        // the server may see it late.
        public static readonly TimeSpan SettledAfter = TimeSpan.FromSeconds(30);
        public static readonly TimeSpan NewCopySettledAfter = TimeSpan.FromMinutes(10);

        public static readonly TimeSpan GiveUpAfter = TimeSpan.FromDays(1);
        private static readonly TimeSpan KeptFor = TimeSpan.FromDays(1);

        private readonly ConcurrentDictionary<int, bool> _followed = new();
        private readonly object _adding = new();
        private readonly IMediaServerFixRepository _fixes;
        private readonly IMediaServerFactory _servers;
        private readonly IBackendService _backends;
        private readonly Dictionary<ContentType, IReplaceTarget> _targets;
        private readonly IRemakeCheck _remakes;
        private readonly INamesakeCheck _namesakes;
        private readonly IFileOwners _owners;
        private readonly IMediaServerProblemRepository _problems;
        private readonly IRequestService _requests;
        private readonly IGuildSetupService _guildSetup;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IRepairPieces _pieces;
        private readonly IAuditService _audit;
        private readonly IEventAggregator _events;
        private readonly Logger _logger;

        public MediaServerFixes(IMediaServerFixRepository fixes,
                                IMediaServerFactory servers,
                                IBackendService backends,
                                IEnumerable<IReplaceTarget> targets,
                                IRemakeCheck remakes,
                                INamesakeCheck namesakes,
                                IFileOwners owners,
                                IMediaServerProblemRepository problems,
                                IRequestService requests,
                                IGuildSetupService guildSetup,
                                IDiscordGuildGateway gateway,
                                IRepairPieces pieces,
                                IAuditService audit,
                                IEventAggregator events,
                                Logger logger)
        {
            _fixes = fixes;
            _servers = servers;
            _backends = backends;
            _targets = targets.ToDictionary(t => t.Type);
            _remakes = remakes;
            _namesakes = namesakes;
            _owners = owners;
            _problems = problems;
            _requests = requests;
            _guildSetup = guildSetup;
            _gateway = gateway;
            _pieces = pieces;
            _audit = audit;
            _events = events;
            _logger = logger;
        }

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        // The server outlasts the button press. Tests run it in line, and pass the time themselves.
        public Func<Func<Task>, Task> Background { get; set; } = work => Task.Run(work);

        public Func<TimeSpan, Task> Pause { get; set; } = Task.Delay;

        public string ServerName => Server()?.Kind;

        public async Task<MediaServerFix> ReadyAsync(RequestarrUser user, RepairPick pick)
        {
            var (type, backendId, itemId) = pick.Title;
            var fix = new MediaServerFix { For = MediaServerFixFor.Member, UserId = user.Id, Repair = new Repair { Reason = pick.Reason } };
            fix.Message = await PrepareAsync(fix, type, backendId, itemId, TitlePart.Of(pick));

            if (fix.Message == null && IsBeingPutRight(backendId, itemId))
            {
                fix.Message = RepairText.BeingRepaired;
            }

            if (fix.Message == null)
            {
                await NoteShownAsync(fix);
            }

            if (fix.Message == null)
            {
                await NoteFilesAsync(fix);
            }

            return fix;
        }

        // The server can be right about the title while the file is another one's.
        private async Task NoteFilesAsync(MediaServerFix fix)
        {
            var repair = fix.Repair;
            var found = await AskFilesAsync(fix);

            // An artist's albums are for the admins to move.
            var isTheirs = found.Wrong != null && fix.ContentType == ContentType.Music;
            repair.IsUnsure = isTheirs || found.IsUnsure;

            if (found.Wrong == null || isTheirs)
            {
                return;
            }

            repair.WrongTitle = found.Wrong.Server.Name;
            repair.WrongFiles = found.Wrong.Strays.Count;

            // Shown as what the file is, or as what it should be: nothing there is wrong.
            var isShownRight = repair.Shown == ShownState.Right || (repair.Shown == ShownState.AsAnother && repair.ShownAs == repair.WrongTitle);

            if (isShownRight && repair.Reason is RepairReason.SomethingElse or RepairReason.Missing)
            {
                fix.Message = RepairText.OfWrongFiles(fix, ServerName).Answer;
            }
        }

        private Task<NamesakeAnswer> AskFilesAsync(MediaServerFix fix) => _namesakes.AskAsync(_backends.Find(fix.BackendId), fix.Order.Title, fix.ItemId, fix.Files);

        // What was wrong before anything was done, for the answer.
        private async Task NoteShownAsync(MediaServerFix fix)
        {
            var server = Server();

            try
            {
                // Null when two folders have its files: the repair finds the same, and says so to the admins.
                if (_servers.GetInstance(server).Look(_owners.Knowing(fix.Order)) is { } look)
                {
                    fix.Repair.Shown = look.State;
                    fix.Repair.ShownAs = look.As;

                    if (look.State != ShownState.HoldsAnothers)
                    {
                        (fix.Repair.Pieces, fix.Repair.HasManyPieces) = await _pieces.NameAsync(fix, look.Files);
                    }
                }
            }
            catch (MediaServerException ex)
            {
                _logger.Debug(ex, "{0} couldn't be asked about {1}", server.Kind, fix.Label);
                fix.Repair.Away = server.Kind;
                fix.Message = MediaServerFixText.Unreachable(server.Kind);
            }
        }

        public bool Start(MediaServerFix repair, Actor actor)
        {
            lock (_adding)
            {
                if (IsBeingPutRight(repair.BackendId, repair.ItemId))
                {
                    return false;
                }

                Add(repair, RepairText.Started(repair.Label));
            }

            _audit.Record(actor, AskAction, "title", $"{repair.BackendId}:{repair.ItemId}", $"{repair.Label} on {ServerName}: {RepairText.Why(repair.Repair.Reason)}");
            _ = Background(() => FollowAsync(repair));

            return true;
        }

        // By somebody who asked, whoever that was.
        private bool IsBeingPutRight(int backendId, int itemId) => _fixes.All().Any(f => f.IsOpen && !f.IsUnasked && f.BackendId == backendId && f.ItemId == itemId);

        public async Task<TitleNow> LookAsync(ContentType type, int backendId, int itemId)
        {
            if (Server() is not { } server || _backends.Find(backendId) is not { Enable: true })
            {
                return TitleNow.Unsure;
            }

            var fix = new MediaServerFix { For = MediaServerFixFor.Member };

            if (await PrepareAsync(fix, type, backendId, itemId, null) != null)
            {
                return fix.Unreached ? TitleNow.Unsure : TitleNow.Gone;
            }

            try
            {
                if (_servers.GetInstance(server).Look(_owners.Knowing(fix.Order)) is not { State: ShownState.Right })
                {
                    return TitleNow.Wrong;
                }

                return await AskFilesAsync(fix) switch
                {
                    { Wrong: not null } => TitleNow.Wrong,
                    { IsUnsure: true } => TitleNow.FilesUnsure,
                    _ => TitleNow.Right
                };
            }
            catch (MediaServerException ex)
            {
                _logger.Debug(ex, "{0} couldn't be asked about {1}; the next check tries again", server.Kind, fix.Label);
                return TitleNow.Unsure;
            }
        }

        public Task<ServiceResult> AskAsync(Actor admin, ContentType type, int backendId, int itemId) =>
            StartAsync(new MediaServerFix { For = MediaServerFixFor.WebApp }, admin, type, backendId, itemId, null);

        public void Follow(ReplacePick replaced) => StartUnasked(new MediaServerFix { For = MediaServerFixFor.Replacement }, replaced.Type, replaced.BackendId, replaced.ItemId, new TitlePart(replaced, null));

        // What the server shows was just looked at: its information needs no refreshing.
        public void Tidy(ContentType type, int backendId, int itemId) =>
            StartUnasked(new MediaServerFix { For = MediaServerFixFor.Tidy, Done = MediaServerFixActions.Refreshed }, type, backendId, itemId, null);

        private void StartUnasked(MediaServerFix fix, ContentType type, int backendId, int itemId, TitlePart part) => _ = Background(async () =>
        {
            if (_problems.IsIgnored(backendId, itemId))
            {
                return;
            }

            var result = await StartAsync(fix, Actor.System, type, backendId, itemId, part);

            if (!result.Success)
            {
                _logger.Debug("The title's place on the media server isn't checked: {0}", result.Message);
            }
        });

        public async Task<MediaServerFix> RepairAsync(MediaServerProblem problem)
        {
            var fix = new MediaServerFix
            {
                For = MediaServerFixFor.Problem,
                ContentType = problem.ContentType,
                Label = problem.Title,
                Title = problem.Title,
                Folder = string.Empty,
                Library = problem.Library,
                Entries = problem.Entries
            };
            var why = await PrepareAsync(fix, problem.ContentType, problem.BackendId, problem.ItemId, null);

            if (why != null)
            {
                fix.Finished = Clock();
                fix.Message = fix.Reason = why;
                return fix;
            }

            fix = FindOrAdd(fix, ServerName);
            await FollowAsync(fix);

            return Find(fix.Id);
        }

        public MediaServerFix Find(int fixId) => _fixes.Find(fixId);

        public MediaServerFix LatestFor(int backendId, int itemId) =>
            _fixes.All().Where(f => f.For == MediaServerFixFor.WebApp && f.BackendId == backendId && f.ItemId == itemId && !IsOld(f)).MaxBy(f => f.Id);

        public async Task CheckAsync()
        {
            var all = _fixes.All().ToList();
            _fixes.DeleteMany(all.Where(IsOld).ToList());

            await Task.WhenAll(all.Where(f => f.IsOpen).Select(FollowAsync));
        }

        private async Task<ServiceResult> StartAsync(MediaServerFix fix, Actor actor, ContentType type, int backendId, int itemId, TitlePart part)
        {
            if (await PrepareAsync(fix, type, backendId, itemId, part) is { } why)
            {
                return ServiceResult.Fail(why);
            }

            if (FindOrAdd(fix, ServerName) == fix)
            {
                if (!fix.IsUnasked)
                {
                    _audit.Record(actor, AskAction, "title", $"{backendId}:{itemId}", $"{fix.Label} on {ServerName}");
                }

                _ = Background(() => FollowAsync(fix));
            }

            return ServiceResult.Ok(MediaServerFixText.Started(fix.Label, ServerName));
        }

        // Fills in what's to be put right, or says why it can't be. Part: what of it is wrong; null for everything it has.
        private async Task<string> PrepareAsync(MediaServerFix fix, ContentType type, int backendId, int itemId, TitlePart part)
        {
            if (Server() is not { } server)
            {
                return MediaServerFixText.NotConnected;
            }

            fix.ServerId = server.Id;

            // No app's title: only the server knows it.
            if (fix.Entries.Count > 0)
            {
                return null;
            }

            if (_backends.Find(backendId) is not { Enable: true } instance)
            {
                return DiscordText.FlagShowNotFound;
            }

            fix.ContentType = type;
            fix.BackendId = backendId;
            fix.ItemId = itemId;

            try
            {
                return await ReadAsync(fix, instance, part);
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Reading a title on {0} to put it right on {1} failed", instance.Name, server.Kind);
                fix.Unreached = true;

                if (fix.Repair != null)
                {
                    fix.Repair.Away = instance.Name;
                }

                return Upgrades.UpgradeText.AppUnavailable(instance.Name);
            }
        }

        // Pressed twice: the one going on answers.
        private MediaServerFix FindOrAdd(MediaServerFix fix, string server)
        {
            lock (_adding)
            {
                var going = _fixes.All().Where(f => f.IsOpen && f.For == fix.For && f.UserId == fix.UserId && f.BackendId == fix.BackendId && f.ItemId == fix.ItemId).ToList();

                if (going.Find(f => f.Files.SequenceEqual(fix.Files) && f.Entries.SequenceEqual(fix.Entries)) is { } same)
                {
                    return same;
                }

                // Replaced again: the copy before this one isn't coming.
                if (fix.For == MediaServerFixFor.Replacement)
                {
                    _fixes.DeleteMany(going.Where(f => f.Label == fix.Label).ToList());
                }

                Add(fix, MediaServerFixText.Started(fix.Label, server));

                return fix;
            }
        }

        private void Add(MediaServerFix fix, string message)
        {
            fix.Asked = fix.Changed = Clock();
            fix.Message = message;
            _fixes.Insert(fix);
        }

        // Fills in the title and where the app has its files, or says why there's nothing to put right.
        private async Task<string> ReadAsync(MediaServerFix fix, BackendInstance instance, TitlePart part)
        {
            var api = _backends.ApiFor(instance);

            if (await api.GetItemAsync(instance.Config, fix.ItemId) is not { Path: not null } item)
            {
                return DiscordText.FlagShowNotFound;
            }

            var files = await api.GetFilesAsync(instance.Config, fix.ItemId);
            fix.Label = Titles.WithYear(item.Title, item.Year);

            if (part?.Piece is { } piece)
            {
                var reading = await _targets[piece.Type].ReadAsync(instance, piece);

                if (reading.NotFound != null)
                {
                    return reading.NotFound;
                }

                files = Only(fix, item, files, f => reading.FileIds.Contains(f.Id));
                fix.Label = ReplaceLabels.Spoken(reading.Flag);
                fix.IsOnePiece = files.Count == 1;
            }
            else if (part?.Season is { } season)
            {
                files = Only(fix, item, files, f => f.SeasonNumber == season);
                fix.Label = RepairText.Season(fix.Label, season);
            }

            var title = MediaServerTitles.Of(fix.ContentType, item);
            fix.Title = title.Title;
            fix.Year = title.Year;
            fix.Ids = title.Ids.ToList();
            fix.Folder = MediaServerTitles.FolderOf(item.Path);
            fix.Files = MediaServerTitles.InLibrary(item.Path, files);

            return fix.Files.Count == 0 ? MediaServerFixText.NothingDownloaded : null;
        }

        // The files that were picked; the title's others are noted as its rest.
        private static List<LibraryFile> Only(MediaServerFix fix, MediaLookupResult item, IReadOnlyList<LibraryFile> files, Func<LibraryFile, bool> isPicked)
        {
            fix.Rest = MediaServerTitles.InLibrary(item.Path, files.Where(f => !isPicked(f)));

            return files.Where(isPicked).ToList();
        }

        // Someone waiting is looked after closely until it's done or they're told it's slow; from then on, and for a new copy,
        // each minute's check takes another look.
        private async Task FollowAsync(MediaServerFix fix)
        {
            if (!_followed.TryAdd(fix.Id, true))
            {
                return;
            }

            try
            {
                // It may have gone on, or ended, since the check read it.
                if (_fixes.Find(fix.Id) is not { IsOpen: true } current || !CanAnswer(current))
                {
                    return;
                }

                await LookAsync(current);

                while (current.IsOpen && !current.Told && !current.IsUnasked)
                {
                    await Pause(LookEvery);

                    if (!CanAnswer(current))
                    {
                        return;
                    }

                    await LookAsync(current);
                }
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Putting {0} right on the media server failed; the next check tries again", fix.Label);
            }
            finally
            {
                _followed.TryRemove(fix.Id, out _);
            }
        }

        // A member's goes on once Discord is back: they're always told how it ended.
        private bool CanAnswer(MediaServerFix fix) => fix.For != MediaServerFixFor.Member || _gateway.IsConnected;

        private async Task LookAsync(MediaServerFix fix)
        {
            if (_servers.All().FirstOrDefault(d => d.Id == fix.ServerId && d.Enable) is not { } server)
            {
                fix.Found.Clear();
                await FinishAsync(fix, null, MediaServerFixText.NotConnected, MediaServerFixText.NotConnected);
                return;
            }

            MediaServerFixStep step;

            try
            {
                step = _servers.GetInstance(server).Fix(_owners.Knowing(fix.Order) with { MayChange = MayChange(fix) });
            }
            catch (MediaServerException ex) when (fix.Done == MediaServerFixActions.None && !fix.IsUnasked)
            {
                fix.Unreached = true;
                await FinishAsync(fix, null, MediaServerFixText.Unreachable(server.Kind), ex.Message);
                return;
            }
            catch (Exception ex)
            {
                _logger.Log(ex is MediaServerException ? LogLevel.Debug : LogLevel.Warn, ex, "{0} couldn't be asked about {1}; the next look tries again", server.Kind, fix.Label);
                await TellSlowAsync(fix, server.Kind);
                return;
            }

            // Split apart, one entry shows up as several of its name: the first say about it stands. Two titles can each have
            // had files of the other.
            fix.Found = fix.Found.UnionBy(step.Found, f => (f.Name, f.Kind == ClearedKind.Returned)).ToList();

            if (IsSettled(fix, step) && !step.HasRest)
            {
                // Only what's really gone from there is told as cleared.
                fix.Found = fix.Found.Where(f => f.Kind == ClearedKind.Returned ? fix.Done.HasFlag(MediaServerFixActions.Sent) : step.Left?.Contains(f.Name) == false).ToList();
                await FinishAsync(fix, step.State, Answer(fix, step, server.Kind) + await WrongFilesAsync(fix, step), step.Problem);
                return;
            }

            Note(fix, step);
            await TellSlowAsync(fix, server.Kind);
        }

        // For the admin who asked on the web: " But the file is an episode of ..." A member's repair has asked the files already.
        private async Task<string> WrongFilesAsync(MediaServerFix fix, MediaServerFixStep step)
        {
            if (fix.For != MediaServerFixFor.WebApp || step.State != MediaServerFixState.Right)
            {
                return null;
            }

            var found = await AskFilesAsync(fix);

            if (found.Wrong is not { } wrong)
            {
                return found.IsUnsure ? $" But {RepairText.CannotTellFiles(fix)}" : null;
            }

            fix.Repair = new Repair { WrongTitle = wrong.Server.Name, WrongFiles = wrong.Strays.Count };

            return $" But {RepairText.WrongFiles(fix)}";
        }

        // Only when the files say so, or an admin who read what they say.
        private Func<MediaServerTitle, IReadOnlyList<string>, bool> MayChange(MediaServerFix fix) => (shown, files) =>
            (fix.For == MediaServerFixFor.Problem && _problems.All().Any(p => p.BackendId == fix.BackendId && p.ItemId == fix.ItemId && p.Fix == ProblemFix.ChangeAnyway)) ||
            (_backends.Find(fix.BackendId) is { } instance && _remakes.IsAppsAsync(instance, fix.ContentType, fix.ItemId, shown, files).GetAwaiter().GetResult());

        // What was done, so the next look goes on from there.
        private void Note(MediaServerFix fix, MediaServerFixStep step)
        {
            if (step.Did != MediaServerFixActions.None || IsSettled(fix, step))
            {
                // Settled with nothing done: only what's bad is waited for, so it's left out from here on.
                fix.Done |= step.Did == MediaServerFixActions.None ? MediaServerFixActions.LeftOut : step.Did;
                fix.Changed = Clock();
                _fixes.Update(fix);
            }
            else if (fix.For == MediaServerFixFor.Replacement && step.State != MediaServerFixState.Right)
            {
                // The scan may have come before the server could see the new file.
                fix.Done &= ~MediaServerFixActions.Scanned;
                _fixes.Update(fix);
            }
        }

        private bool IsSettled(MediaServerFix fix, MediaServerFixStep step)
        {
            if (step.State == MediaServerFixState.Working)
            {
                return false;
            }

            var isQuiet = fix.For == MediaServerFixFor.Replacement
                ? Clock() - fix.Asked >= NewCopySettledAfter
                : Clock() - fix.Changed >= SettledAfter;

            // A busy server holds up a right title only until it's quiet; one that isn't right may still come right, so it needs both.
            return step.State == MediaServerFixState.Right ? isQuiet || !step.IsBusy : isQuiet && !step.IsBusy;
        }

        private async Task TellSlowAsync(MediaServerFix fix, string server)
        {
            var age = Clock() - fix.Asked;

            if (age >= GiveUpAfter)
            {
                fix.Found.Clear();
                await FinishAsync(fix, MediaServerFixState.NotShown, MediaServerFixText.NotShown(fix.Label, server, MediaServerFixText.GaveUp), MediaServerFixText.GaveUp);
            }
            else if (age >= SlowAfter && !fix.Told && !fix.IsUnasked)
            {
                fix.Told = true;
                fix.Message = MediaServerFixText.Slow(fix.Label, server);
                _fixes.Update(fix);

                if (fix is { For: MediaServerFixFor.Member, UserId: { } user })
                {
                    await _requests.NotifyAsync(user, fix.Message);
                }
            }
        }

        private static string Answer(MediaServerFix fix, MediaServerFixStep step, string server) => step.State switch
        {
            MediaServerFixState.Right when fix.Entries.Count == 1 => MediaServerFixText.Removed(fix.Label, server),
            MediaServerFixState.Right => MediaServerFixText.Right(fix.Label, server) + MediaServerFixText.Cleared(fix.Found),
            MediaServerFixState.BadFile => MediaServerFixText.BadFile(fix.Label, server),
            MediaServerFixState.SomeBad => MediaServerFixText.SomeBad(fix.Label, server),
            _ => MediaServerFixText.NotShown(fix.Label, server, step.Problem)
        };

        // State: how the server left it, null when it couldn't be asked. Problem: for the admins only, with the reason; none
        // when it's right.
        private async Task FinishAsync(MediaServerFix fix, MediaServerFixState? state, string answer, string problem)
        {
            fix.Finished = Clock();
            fix.Succeeded = problem == null;
            fix.Reason = problem;
            fix.Message = answer;
            _fixes.Update(fix);

            // Replacing a file repairs nothing, so there's nothing to say of one. What isn't right is found by the library's check.
            if (fix.For == MediaServerFixFor.Replacement)
            {
                return;
            }

            // Whoever repairs it from there answers, and tells the admins.
            if (fix.For == MediaServerFixFor.Member)
            {
                _events.PublishEvent(new RepairEndedEvent(fix, state));
                return;
            }

            // Most titles that are only looked over have nothing to clear, and a problem whose server is away is tried again.
            var isNothing = fix.For switch
            {
                MediaServerFixFor.Tidy => problem == null && fix.Found.Count == 0,
                MediaServerFixFor.Problem => fix.Unreached,
                _ => false
            };

            if (!isNothing)
            {
                _audit.Record(Actor.System, ResultAction, "title", $"{fix.BackendId}:{fix.ItemId}", $"{fix.Label}: {problem ?? "right."}{MediaServerFixText.Cleared(fix.Found)}");
            }

            // The admins read a problem's outcome on its row.
            if (problem != null && fix.For != MediaServerFixFor.Problem)
            {
                await TellAdminsAsync($"{fix.Label}: {problem}");
            }
        }

        private async Task TellAdminsAsync(string problem)
        {
            // No server any more: an admin took it away, and there's nothing to look at.
            if (ServerName is not { } server || !ulong.TryParse(_guildSetup.GetConfig()?.AdminChannelId, out var channel))
            {
                return;
            }

            try
            {
                await _gateway.SendMessageAsync(channel, new InteractionReply { Content = MediaServerFixText.AdminNotice(server, problem) });
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Could not tell the admins about a title the media server doesn't show");
            }
        }

        private bool IsOld(MediaServerFix fix) => fix.Finished is { } finished && Clock() - finished > KeptFor;

        private MediaServerDefinition Server() => _servers.All().FirstOrDefault(d => d.Enable);

        // What of a title is wrong: one piece of it (an episode, a movie, a track), or a whole season. Neither: all of it.
        private sealed record TitlePart(ReplacePick Piece, int? Season)
        {
            public static TitlePart Of(RepairPick pick) => pick is { Season: { } season, Episode: { } episode }
                ? new TitlePart(new ReplacePick(pick.Title.Type, pick.Title.BackendId, pick.Title.ItemId, season, episode), null)
                : new TitlePart(null, pick.Season);
        }
    }

    // What the admins read about putting a title right. A member's /repair has words of its own (RepairText).
    public static class MediaServerFixText
    {
        public const string NotConnected = "No media server is connected.";
        public const string NothingDownloaded = "Nothing's downloaded for that title.";
        public const string GaveUp = "it still isn't done after a day.";

        public static string Started(string title, string server) => $"Fixing **{title}** in {server}. You'll hear back here.";

        public static string Right(string title, string server) => $"**{title}** is showing correctly in {server} now.";

        public static string Removed(string title, string server) => $"Removed **{title}** from {server}. It had no file.";

        // What went on the way: " Removed the wrong entry, Harry Potter at Home (2020)."
        public static string Cleared(IReadOnlyCollection<ClearedEntry> found)
        {
            var wrong = found.Where(f => f.Kind == ClearedKind.Wrong).Select(f => f.Name).ToList();
            var shared = found.Where(f => f.Kind == ClearedKind.Shared).Select(f => $" Its files are out of {f.Name}, which keeps its own.");
            var entries = wrong.Count == 1 ? "entry" : "entries";
            var removed = wrong.Count == 0 ? null : $" Removed the wrong {entries}, {string.Join(" and ", wrong)}.";
            var twice = found.Any(f => f.Kind == ClearedKind.Twin) ? " It was there twice." : null;
            var returned = found.Where(f => f.Kind == ClearedKind.Returned).Select(f => $" The files of {f.Name} are back under their own title.");

            return $"{removed}{string.Concat(shared)}{twice}{string.Concat(returned)}";
        }

        public static string Slow(string title, string server) => $"{server} is still working on **{title}**. You'll hear here when it's done.";

        public static string BadFile(string title, string server) => $"{server} can't show **{title}**: the file looks bad. Use /replace to get a new copy.";

        public static string SomeBad(string title, string server) => $"{server} shows **{title}** now, except for files that look bad. Use /replace to get new copies.";

        public static string NotShown(string title, string server, string problem) => $"{server} can't show **{title}** yet: {problem}";

        public static string Unreachable(string server) => $"{server} can't be reached, so nothing changed. Try again in a few minutes.";

        public static string AdminNotice(string server, string problem) => $"⚠️ **{server}:** {problem}";
    }
}
