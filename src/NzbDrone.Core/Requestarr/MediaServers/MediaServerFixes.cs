using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Messaging.Commands;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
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

    // Titles missing or wrong on the media server though the app has their files: put right there, never by touching a file.
    public interface IMediaServerFixes
    {
        // The connected server's name, or null while there's none.
        string ServerName { get; }

        // What a member picked for /replace. They hear how it went in their channel.
        Task<ServiceResult> AskAsync(RequestarrUser user, Actor actor, ReplacePick pick);

        // Everything a title has, for an admin in the web app, who reads LatestFor.
        Task<ServiceResult> AskAsync(Actor admin, ContentType type, int backendId, int itemId);

        // An admin's newest ask in the web app for a title; null when there's none from the last day.
        MediaServerFix LatestFor(int backendId, int itemId);

        // A new copy came in: the server is asked to scan it right away, and is looked at until it shows it.
        void Follow(ReplacePick replaced);

        Task CheckAsync();
    }

    public class MediaServerFixes : IMediaServerFixes, IExecute<MediaServerFixCheckCommand>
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
        private readonly IRequestService _requests;
        private readonly IGuildSetupService _guildSetup;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IAuditService _audit;
        private readonly Logger _logger;

        public MediaServerFixes(IMediaServerFixRepository fixes,
                                IMediaServerFactory servers,
                                IBackendService backends,
                                IEnumerable<IReplaceTarget> targets,
                                IRequestService requests,
                                IGuildSetupService guildSetup,
                                IDiscordGuildGateway gateway,
                                IAuditService audit,
                                Logger logger)
        {
            _fixes = fixes;
            _servers = servers;
            _backends = backends;
            _targets = targets.ToDictionary(t => t.Type);
            _requests = requests;
            _guildSetup = guildSetup;
            _gateway = gateway;
            _audit = audit;
            _logger = logger;
        }

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        // The server outlasts the button press. Tests run it in line, and pass the time themselves.
        public Func<Func<Task>, Task> Background { get; set; } = work => Task.Run(work);

        public Func<TimeSpan, Task> Pause { get; set; } = Task.Delay;

        public string ServerName => Server()?.Name;

        public void Execute(MediaServerFixCheckCommand message) => CheckAsync().GetAwaiter().GetResult();

        public Task<ServiceResult> AskAsync(RequestarrUser user, Actor actor, ReplacePick pick) =>
            StartAsync(new MediaServerFix { For = MediaServerFixFor.Member, UserId = user.Id }, actor, pick.Type, pick.BackendId, pick.ItemId, pick);

        public Task<ServiceResult> AskAsync(Actor admin, ContentType type, int backendId, int itemId) =>
            StartAsync(new MediaServerFix { For = MediaServerFixFor.WebApp }, admin, type, backendId, itemId, null);

        public void Follow(ReplacePick replaced) => _ = Background(async () =>
        {
            var result = await StartAsync(new MediaServerFix { For = MediaServerFixFor.Replacement }, Actor.System, replaced.Type, replaced.BackendId, replaced.ItemId, replaced);

            if (!result.Success)
            {
                _logger.Debug("The new copy's place on the media server isn't checked: {0}", result.Message);
            }
        });

        public MediaServerFix LatestFor(int backendId, int itemId) =>
            _fixes.All().Where(f => f.For == MediaServerFixFor.WebApp && f.BackendId == backendId && f.ItemId == itemId && !IsOld(f)).MaxBy(f => f.Id);

        public async Task CheckAsync()
        {
            var all = _fixes.All().ToList();
            _fixes.DeleteMany(all.Where(IsOld).ToList());

            await Task.WhenAll(all.Where(f => f.IsOpen).Select(FollowAsync));
        }

        // Pick: the one episode, movie or track that's wrong; null for everything the title has.
        private async Task<ServiceResult> StartAsync(MediaServerFix fix, Actor actor, ContentType type, int backendId, int itemId, ReplacePick pick)
        {
            if (Server() is not { } server)
            {
                return ServiceResult.Fail(MediaServerFixText.NotConnected);
            }

            if (_backends.Find(backendId) is not { Enable: true } instance)
            {
                return ServiceResult.Fail(DiscordText.FlagShowNotFound);
            }

            fix.ServerId = server.Id;
            fix.ContentType = type;
            fix.BackendId = backendId;
            fix.ItemId = itemId;

            try
            {
                if (await ReadAsync(fix, instance, pick) is { } missing)
                {
                    return ServiceResult.Fail(missing);
                }
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Reading a title on {0} to put it right on {1} failed", instance.Name, server.Name);
                return ServiceResult.Fail(Upgrades.UpgradeText.AppUnavailable(instance.Name));
            }

            if (Added(fix, server.Name))
            {
                if (fix.For != MediaServerFixFor.Replacement)
                {
                    _audit.Record(actor, AskAction, "title", $"{backendId}:{itemId}", $"{fix.Label} on {server.Name}");
                }

                _ = Background(() => FollowAsync(fix));
            }

            return ServiceResult.Ok(MediaServerFixText.Started(fix.Label, server.Name));
        }

        // Pressed twice: the one going on answers.
        private bool Added(MediaServerFix fix, string server)
        {
            lock (_adding)
            {
                var going = _fixes.All().Where(f => f.IsOpen && f.For == fix.For && f.UserId == fix.UserId && f.BackendId == fix.BackendId && f.ItemId == fix.ItemId).ToList();

                if (going.Any(f => f.Files.SequenceEqual(fix.Files)))
                {
                    return false;
                }

                // Replaced again: the copy before this one isn't coming.
                if (fix.For == MediaServerFixFor.Replacement)
                {
                    _fixes.DeleteMany(going.Where(f => f.Label == fix.Label).ToList());
                }

                fix.Asked = fix.Changed = Clock();
                fix.Message = MediaServerFixText.Started(fix.Label, server);
                _fixes.Insert(fix);

                return true;
            }
        }

        // Fills in the title and where the app has its files, or says why there's nothing to put right.
        private async Task<string> ReadAsync(MediaServerFix fix, BackendInstance instance, ReplacePick pick)
        {
            var api = _backends.ApiFor(instance);

            if (await api.GetItemAsync(instance.Config, fix.ItemId) is not { Path: not null } item)
            {
                return DiscordText.FlagShowNotFound;
            }

            var files = await api.GetFilesAsync(instance.Config, fix.ItemId);
            fix.Label = Titles.WithYear(item.Title, item.Year);

            if (pick != null)
            {
                var reading = await _targets[pick.Type].ReadAsync(instance, pick);

                if (reading.NotFound != null)
                {
                    return reading.NotFound;
                }

                files = files.Where(f => reading.FileIds.Contains(f.Id)).ToList();
                fix.Label = ReplaceLabels.Spoken(reading.Flag);
                fix.IsOnePiece = files.Count == 1;
            }

            var title = MediaServerTitles.Of(fix.ContentType, item);
            fix.Title = title.Title;
            fix.Year = title.Year;
            fix.Ids = title.Ids.ToList();
            fix.Folder = item.Path.Replace('\\', '/').TrimEnd('/');
            fix.Files = files.Where(f => f.Path != null).Select(f => MediaServerTitles.InLibrary(item.Path, f.Path)).Where(f => f != null).ToList();

            return fix.Files.Count == 0 ? MediaServerFixText.NothingDownloaded : null;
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
                if (_fixes.Find(fix.Id) is not { IsOpen: true } current)
                {
                    return;
                }

                await LookAsync(current);

                while (current.IsOpen && !current.Told && current.For != MediaServerFixFor.Replacement)
                {
                    await Pause(LookEvery);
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

        private async Task LookAsync(MediaServerFix fix)
        {
            if (_servers.All().FirstOrDefault(d => d.Id == fix.ServerId && d.Enable) is not { } server)
            {
                await FinishAsync(fix, MediaServerFixText.NotConnected, MediaServerFixText.NotConnected);
                return;
            }

            MediaServerFixStep step;

            try
            {
                step = _servers.GetInstance(server).Fix(fix.Order);
            }
            catch (MediaServerException ex) when (fix.Done == MediaServerFixActions.None && fix.For != MediaServerFixFor.Replacement)
            {
                await FinishAsync(fix, MediaServerFixText.Unreachable(server.Name), ex.Message);
                return;
            }
            catch (Exception ex)
            {
                _logger.Log(ex is MediaServerException ? LogLevel.Debug : LogLevel.Warn, ex, "{0} couldn't be asked about {1}; the next look tries again", server.Name, fix.Label);
                await TellSlowAsync(fix, server.Name);
                return;
            }

            if (IsSettled(fix, step) && !step.HasRest)
            {
                await FinishAsync(fix, Answer(fix, step, server.Name), step.State == MediaServerFixState.Right ? null : step.Problem);
                return;
            }

            Note(fix, step);
            await TellSlowAsync(fix, server.Name);
        }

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
                await FinishAsync(fix, MediaServerFixText.NotShown(fix.Label, server), MediaServerFixText.GaveUp);
            }
            else if (age >= SlowAfter && !fix.Told && fix.For != MediaServerFixFor.Replacement)
            {
                fix.Told = true;
                await SayAsync(fix, MediaServerFixText.Slow(fix.Label, server));
            }
        }

        private static string Answer(MediaServerFix fix, MediaServerFixStep step, string server) => step.State switch
        {
            MediaServerFixState.Right => MediaServerFixText.Right(fix.Label, server),
            MediaServerFixState.BadFile => MediaServerFixText.BadFile(fix.Label, server),
            MediaServerFixState.SomeBad => MediaServerFixText.SomeBad(fix.Label, server),
            _ => MediaServerFixText.NotShown(fix.Label, server)
        };

        // Problem: for the admins only, with the reason; none when it's right.
        private async Task FinishAsync(MediaServerFix fix, string answer, string problem)
        {
            fix.Finished = Clock();
            fix.Succeeded = problem == null;
            await SayAsync(fix, answer);
            _audit.Record(Actor.System, ResultAction, "title", $"{fix.BackendId}:{fix.ItemId}", $"{fix.Label}: {problem ?? "right"}");

            if (problem != null)
            {
                await TellAdminsAsync($"{fix.Label}: {problem}");
            }
        }

        private async Task SayAsync(MediaServerFix fix, string message)
        {
            fix.Message = message;
            _fixes.Update(fix);

            if (fix is { For: MediaServerFixFor.Member, UserId: { } user })
            {
                await _requests.NotifyAsync(user, message);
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
    }

    // What's said about putting a title right: to whoever asked, without paths or errors, and to the admins, with the reason.
    public static class MediaServerFixText
    {
        public const string NotConnected = "No media server is connected.";
        public const string NothingDownloaded = "Nothing's downloaded for that title.";
        public const string GaveUp = "it still isn't done after a day.";

        public static string Reason(string server) => $"Missing or wrong in {server}";

        public static string Button(string server) => $"Fix in {server}";

        public static string Started(string title, string server) => $"Fixing **{title}** in {server}. You'll hear back here.";

        public static string Right(string title, string server) => $"**{title}** is showing correctly in {server} now.";

        public static string Slow(string title, string server) => $"{server} is still working on **{title}**. You'll hear here when it's done.";

        public static string BadFile(string title, string server) => $"{server} can't show **{title}**: the file looks bad. Use /replace with another reason to get a new copy.";

        public static string SomeBad(string title, string server) => $"{server} shows **{title}** now, except for files that look bad. Use /replace with another reason to get new copies.";

        public static string NotShown(string title, string server) => $"{server} can't show **{title}** yet. The admins have been told.";

        public static string Unreachable(string server) => $"{server} can't be reached, so nothing changed. Try again in a few minutes.";

        public static string AdminNotice(string server, string problem) => $"⚠️ **{server}:** {problem}";
    }
}
