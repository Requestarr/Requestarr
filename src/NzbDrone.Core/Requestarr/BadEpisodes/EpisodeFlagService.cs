using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Messaging.Commands;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.BadEpisodes
{
    // Every minute: how each open flag's replacement is getting on.
    public class EpisodeFlagCheckCommand : Command
    {
        public override bool SendUpdatesToClient => false;
    }

    // Reply: the member's message (the flag, or a flag after Unfollow). Flag: the flag it's about.
    public record FlagResult(bool Success, string Message, InteractionReply Reply, EpisodeFlag Flag)
    {
        public static FlagResult Fail(string message) => new(false, message, null, null);
    }

    public interface IEpisodeFlagService
    {
        // A library show's episodes that have a file; empty when it can't be read.
        Task<IReadOnlyList<EpisodeInfo>> EpisodesWithFilesAsync(int backendId, int seriesId);

        // A library artist's albums with at least one track file, and an album's tracks that have one; empty when they
        // can't be read.
        Task<IReadOnlyList<LibraryAlbum>> AlbumsWithFilesAsync(int backendId, int artistId);

        Task<IReadOnlyList<TrackInfo>> TracksWithFilesAsync(int backendId, int albumId);

        // /replace, right away, with no admin step: the app drops the file (or an album's track files), marks the grab
        // it came from failed (which blocklists that release) and searches again. The member follows the title's request,
        // recorded first when nobody requested it.
        Task<FlagResult> FlagAsync(RequestarrUser user, Actor actor, ReplacePick pick, FlagReason reason, string note);

        // The member's message about the flag, reposted as the replacement goes on.
        void AttachMessage(int flagId, ulong channelId, ulong messageId);

        // Unfollow on the flag's message: the member stops following the title's request. Fails when it's not their flag.
        Task<FlagResult> UnfollowAsync(int flagId, RequestarrUser user, Actor actor);

        Task CheckAsync();

        // The connection is going: no new copy is waited for any more.
        Task EndAllAsync(BackendInstance instance);
    }

    public class EpisodeFlagService : IEpisodeFlagService, IExecute<EpisodeFlagCheckCommand>
    {
        public const string FlagAction = "episode.flag";
        public const string ResultAction = "episode.flag.result";

        // How long a replacement is waited for before the member and the admins are told none came in.
        public static readonly TimeSpan GiveUpAfter = TimeSpan.FromDays(7);

        // How long the command's own answer may take to be posted.
        private static readonly TimeSpan AnswerTime = TimeSpan.FromMinutes(1);

        private readonly IEpisodeFlagRepository _flags;
        private readonly IBackendService _backends;
        private readonly ISonarrApi _sonarr;
        private readonly ILidarrApi _lidarr;
        private readonly Dictionary<ContentType, IReplaceTarget> _targets;
        private readonly IRequestService _requests;
        private readonly MediaServers.IMatchCheck _matches;
        private readonly MediaServers.IMediaServerFixes _mediaServerFixes;
        private readonly Admin.IAdminFeed _feed;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IRequestarrUserRepository _users;
        private readonly IUserIdentityRepository _identities;
        private readonly IAuditService _audit;
        private readonly Logger _logger;

        public EpisodeFlagService(IEpisodeFlagRepository flags,
                                  IBackendService backends,
                                  ISonarrApi sonarr,
                                  ILidarrApi lidarr,
                                  IEnumerable<IReplaceTarget> targets,
                                  IRequestService requests,
                                  MediaServers.IMatchCheck matches,
                                  MediaServers.IMediaServerFixes mediaServerFixes,
                                  Admin.IAdminFeed feed,
                                  IDiscordGuildGateway gateway,
                                  IRequestarrUserRepository users,
                                  IUserIdentityRepository identities,
                                  IAuditService audit,
                                  Logger logger)
        {
            _flags = flags;
            _backends = backends;
            _sonarr = sonarr;
            _lidarr = lidarr;
            _targets = targets.ToDictionary(t => t.Type);
            _requests = requests;
            _matches = matches;
            _mediaServerFixes = mediaServerFixes;
            _feed = feed;
            _gateway = gateway;
            _users = users;
            _identities = identities;
            _audit = audit;
            _logger = logger;
        }

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        public void Execute(EpisodeFlagCheckCommand message) => CheckAsync().GetAwaiter().GetResult();

        public async Task<IReadOnlyList<EpisodeInfo>> EpisodesWithFilesAsync(int backendId, int seriesId)
        {
            var episodes = await ReadOrEmptyAsync(ContentType.Tv, backendId, instance => _sonarr.GetEpisodesAsync(instance.Config, seriesId));
            return episodes.Where(e => e.EpisodeFileId.HasValue).OrderBy(e => e.SeasonNumber).ThenBy(e => e.EpisodeNumber).ToList();
        }

        public async Task<IReadOnlyList<LibraryAlbum>> AlbumsWithFilesAsync(int backendId, int artistId) =>
            (await ReadOrEmptyAsync(ContentType.Music, backendId, instance => _lidarr.GetAlbumsAsync(instance.Config, artistId)))
            .Where(a => a.TrackFiles > 0).OrderBy(a => a.Year).ThenBy(a => a.Title, StringComparer.OrdinalIgnoreCase).ToList();

        public async Task<IReadOnlyList<TrackInfo>> TracksWithFilesAsync(int backendId, int albumId) =>
            (await ReadOrEmptyAsync(ContentType.Music, backendId, instance => _lidarr.GetTracksAsync(instance.Config, albumId))).Where(t => t.TrackFileId.HasValue).ToList();

        // A list for the command's options: empty when the connection is gone or can't be read.
        private async Task<IReadOnlyList<T>> ReadOrEmptyAsync<T>(ContentType type, int backendId, Func<BackendInstance, Task<List<T>>> read)
        {
            if (Instance(type, backendId) is not { } instance)
            {
                return Array.Empty<T>();
            }

            try
            {
                return await read(instance) ?? new List<T>();
            }
            catch (BackendException ex)
            {
                _logger.Debug(ex, "Reading {0}'s library failed", instance.Name);
                return Array.Empty<T>();
            }
        }

        public async Task<FlagResult> FlagAsync(RequestarrUser user, Actor actor, ReplacePick pick, FlagReason reason, string note)
        {
            if (Instance(pick.Type, pick.BackendId) is not { } instance)
            {
                return FlagResult.Fail(DiscordText.FlagShowNotFound);
            }

            var target = _targets[pick.Type];
            ReplaceReading reading = null;

            try
            {
                // Read before the files go: the import that brought them in names the grab they came from.
                reading = await target.ReadAsync(instance, pick);

                if (reading.NotFound != null)
                {
                    return FlagResult.Fail(reading.NotFound);
                }

                await target.DropAsync(instance, reading);
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Dropping a bad copy's file on {0} failed", instance.Name);
                await FailedAsync(user, actor, pick, reading?.Flag ?? new EpisodeFlag(), (reason, note), instance);
                return FlagResult.Fail(DiscordText.FlagDropFailed(instance.Name));
            }

            var flag = reading.Flag;
            flag.UserId = user.Id;
            flag.BackendId = instance.Id;
            flag.Reason = reason;
            flag.Note = NoteOf(note);
            flag.State = FlagState.Searching;
            flag.Flagged = Clock();

            // The files go first, then the grab is marked failed (so its release is blocked before any search), then the search.
            await BlockAsync(instance, flag, reading.Grab);

            if (!await SearchAsync(instance, flag, target, reading))
            {
                flag.State = FlagState.SearchFailed;
                flag.Finished = Clock();
            }

            _flags.Insert(flag);

            var label = ReplaceLabels.Spoken(flag);
            var why = ReplaceFeedText.Why(flag);
            var result = Result(flag, instance);
            _audit.Record(actor, FlagAction, "title", Subject(flag), $"{label} on {instance.Name}: {why}. Result: {result}");

            if (_requests.FollowTitle(user, actor, reading.Follow) is { } followed)
            {
                flag.FollowedRequestId = followed.Id;
                _flags.SetFields(flag, f => f.FollowedRequestId);
            }

            flag.FeedCardId = await _feed.AskedAsync(Admin.AdminFeedKind.Replace, user.Id, new Admin.AdminFeedNews(label, why, result));
            _flags.SetFields(flag, f => f.FeedCardId);

            return new FlagResult(true, null, MemberMessage(flag, instance, null), flag);
        }

        // Nothing changed: the admins read who wanted what, and why it didn't happen.
        private async Task FailedAsync(RequestarrUser user, Actor actor, ReplacePick pick, EpisodeFlag flag, (FlagReason Reason, string Note) said, BackendInstance instance)
        {
            var isRead = flag.Show != null;
            (flag.Reason, flag.Note) = (said.Reason, NoteOf(said.Note));
            var news = new Admin.AdminFeedNews(isRead ? ReplaceLabels.Spoken(flag) : null, ReplaceFeedText.Why(flag), ReplaceFeedText.NotReplaced(instance.Name));

            if (isRead)
            {
                _audit.Record(actor, FlagAction, "title", $"{instance.Id}:{pick.ItemId}", $"{news.What} on {instance.Name}: {news.Why}. Result: {news.Result}");
            }

            await _feed.FailedAsync(Admin.AdminFeedKind.Replace, user.Id, (instance.Id, pick.ItemId), news);
        }

        private static string NoteOf(string typed) => string.IsNullOrWhiteSpace(typed) ? null : typed.Trim();

        public void AttachMessage(int flagId, ulong channelId, ulong messageId)
        {
            var flag = _flags.Find(flagId);

            if (flag == null)
            {
                return;
            }

            flag.ChannelId = channelId.ToString();
            flag.MessageId = messageId.ToString();
            _flags.SetFields(flag, f => f.ChannelId, f => f.MessageId);
        }

        public async Task<FlagResult> UnfollowAsync(int flagId, RequestarrUser user, Actor actor)
        {
            var flag = _flags.Find(flagId);

            if (flag == null || flag.UserId != user.Id)
            {
                return FlagResult.Fail(DiscordText.FlagNotYours);
            }

            if (flag.FollowedRequestId is { } requestId)
            {
                _requests.Unfollow(requestId, user, actor);
                flag.FollowedRequestId = null;
                _flags.SetFields(flag, f => f.FollowedRequestId);
            }

            return new FlagResult(true, DiscordText.NoLongerFollowing(flag.Show), MemberMessage(flag, _backends.Find(flag.BackendId), null), flag);
        }

        public async Task CheckAsync()
        {
            // Without Discord nobody could be told; the next check picks the change up.
            if (!_gateway.IsConnected)
            {
                return;
            }

            await _feed.CatchUpAsync();

            foreach (var flag in _flags.Watched(Clock() - GiveUpAfter))
            {
                // A flag just made has its message attached once the command's answer is posted: news waits for it.
                if (Instance(flag.ContentType, flag.BackendId) is not { } instance || (flag.MessageId == null && Clock() - flag.Flagged < AnswerTime))
                {
                    continue;
                }

                try
                {
                    var state = await NextStateAsync(flag, instance, _targets[flag.ContentType]);

                    if (state != flag.State)
                    {
                        await MoveAsync(flag, instance, state);
                    }
                }
                catch (BackendException ex)
                {
                    _logger.Debug(ex, "Checking flag {0} on {1} failed; the next check tries again", flag.Id, instance.Name);
                }
            }
        }

        public async Task EndAllAsync(BackendInstance instance)
        {
            foreach (var flag in _flags.Watched(Clock()).Where(f => f.BackendId == instance.Id))
            {
                flag.State = FlagState.NotArrived;
                flag.Finished = Clock();
                _flags.SetFields(flag, f => f.State, f => f.Finished);
                await RepostMemberMessageAsync(flag, instance);
                await _feed.ResultAsync(flag.FeedCardId, Upgrades.UpgradeText.FeedDisconnected(instance.Name));
            }
        }

        // The app's Mark as failed on the grab: the app blocklists that release itself.
        private async Task BlockAsync(BackendInstance instance, EpisodeFlag flag, EpisodeHistoryEvent grab)
        {
            if (grab == null)
            {
                flag.Block = BlockOutcome.NoRecord;
                return;
            }

            try
            {
                await _backends.ApiFor(instance).MarkFailedAsync(instance.Config, grab.Id);
                flag.Block = BlockOutcome.Blocked;
                flag.BlockedRelease = grab.SourceTitle;
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Marking {0} failed on {1} didn't work", grab.SourceTitle, instance.Name);
                flag.Block = BlockOutcome.Failed;
            }
        }

        private async Task<bool> SearchAsync(BackendInstance instance, EpisodeFlag flag, IReplaceTarget target, ReplaceReading reading)
        {
            try
            {
                flag.SearchCommandId = await target.SearchAsync(instance, reading);
                return true;
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Searching for a replacement on {0} failed", instance.Name);
                return false;
            }
        }

        // A new file ends it, whatever came before, unless it's the blocked release again. A grab after the flag means it's on
        // its way, even after a search found nothing (the app may grab one later); a search that ended without one found nothing.
        private async Task<FlagState> NextStateAsync(EpisodeFlag flag, BackendInstance instance, IReplaceTarget target)
        {
            // The command before the history, and the history before the files: what each step leads to is then always seen.
            var search = flag.SearchCommandId is { } id ? await _backends.ApiFor(instance).GetCommandAsync(instance.Config, id) : null;
            var grab = await target.NewestGrabAsync(instance, flag);
            var files = await target.NewFilesAsync(instance, flag);

            var givenUp = flag.IsOpen && Clock() - flag.Flagged > GiveUpAfter;

            if (!givenUp && grab != null && IsSameRelease(grab.SourceTitle, flag.BlockedRelease))
            {
                return await BlockAgainAsync(flag, instance, target, grab, files);
            }

            if (files.Count > 0)
            {
                return FlagState.Replaced;
            }

            await target.KeepMonitoredAsync(instance, flag);

            if (!flag.IsOpen)
            {
                return grab != null ? FlagState.Downloading : flag.State;
            }

            if (givenUp)
            {
                return FlagState.NotArrived;
            }

            if (flag.State == FlagState.Downloading || grab != null)
            {
                return FlagState.Downloading;
            }

            return search switch
            {
                { Done: false } => FlagState.Searching,
                { Failed: true } => FlagState.SearchFailed,
                _ => FlagState.NotFound
            };
        }

        // The app blocks one post of a release, not the release: the same bad copy, posted on another indexer too, can come
        // straight back. That post is then blocked as well, whether it's still downloading or already in, and the search
        // goes on. A step that fails is tried again by the next check.
        private async Task<FlagState> BlockAgainAsync(EpisodeFlag flag, BackendInstance instance, IReplaceTarget target, EpisodeHistoryEvent grab, IReadOnlyList<int> files)
        {
            var api = _backends.ApiFor(instance);
            var queued = grab.DownloadId != null && await api.BlockDownloadAsync(instance.Config, flag.SeriesId, grab.DownloadId);

            // The app lists a download a few seconds after grabbing it; blocked before that, it would still come in.
            if (!queued && files.Count == 0)
            {
                return FlagState.Searching;
            }

            if (!queued)
            {
                await api.MarkFailedAsync(instance.Config, grab.Id);
            }

            if (files.Count > 0)
            {
                await target.DropAsync(instance, new ReplaceReading { Flag = flag, FileIds = files });
            }

            _logger.Info("{0} picked the blocked release again from another post; blocked that too and searching on", instance.Name);
            var searching = await SearchAsync(instance, flag, target, new ReplaceReading { Flag = flag, SearchIds = new[] { flag.EpisodeId } });
            flag.HistoryMark = grab.Id;
            _flags.SetFields(flag, f => f.SearchCommandId, f => f.HistoryMark);

            return searching ? FlagState.Searching : FlagState.SearchFailed;
        }

        // Indexers write one release's name with dots, spaces or underscores.
        private static bool IsSameRelease(string release, string blocked) =>
            blocked != null && string.Equals(LettersAndDigits(release), LettersAndDigits(blocked), StringComparison.OrdinalIgnoreCase);

        private static string LettersAndDigits(string release) => string.Concat((release ?? string.Empty).Where(char.IsLetterOrDigit));

        // Read again first: an Unfollow or the answer's message may have changed the flag while the app was asked.
        private async Task MoveAsync(EpisodeFlag checkedFlag, BackendInstance instance, FlagState state)
        {
            var flag = _flags.Find(checkedFlag.Id);
            flag.State = state;
            flag.Finished = flag.IsOpen ? null : Clock();
            _flags.SetFields(flag, f => f.State, f => f.Finished);

            var result = Result(flag, instance);
            _audit.Record(Actor.System, ResultAction, "title", Subject(flag), $"{ReplaceLabels.Spoken(flag)}: {result}");

            if (state == FlagState.Replaced)
            {
                _matches.Queue(flag.ContentType, flag.BackendId, flag.SeriesId);
                _mediaServerFixes.Follow(PickOf(flag));
            }

            await RepostMemberMessageAsync(flag, instance);
            await _feed.ResultAsync(flag.FeedCardId, result);
        }

        private static string Result(EpisodeFlag flag, BackendInstance instance) => ReplaceFeedText.Result(flag, instance.Name, (int)GiveUpAfter.TotalDays);

        private static string Subject(EpisodeFlag flag) => $"{flag.BackendId}:{flag.SeriesId}";

        private static ReplacePick PickOf(EpisodeFlag flag) => flag.ContentType switch
        {
            ContentType.Tv => new ReplacePick(flag.ContentType, flag.BackendId, flag.SeriesId, Season: flag.SeasonNumber, Episode: flag.EpisodeNumber),
            ContentType.Music => new ReplacePick(flag.ContentType, flag.BackendId, flag.SeriesId, AlbumId: flag.AlbumId ?? 0, TrackId: flag.EpisodeId),
            _ => new ReplacePick(flag.ContentType, flag.BackendId, flag.SeriesId)
        };

        // Each change is news for the member: the newest message in their channel, mentioning them, as a request's is.
        private async Task RepostMemberMessageAsync(EpisodeFlag flag, BackendInstance instance)
        {
            var reply = MemberMessage(flag, instance, Mention(flag.UserId));

            try
            {
                if (ulong.TryParse(flag.ChannelId, out var channel) && ulong.TryParse(flag.MessageId, out var message))
                {
                    flag.MessageId = (await _gateway.RepostAsync(channel, message, reply, _logger)).ToString();
                }
                else if (_users.Find(flag.UserId) is { Status: UserStatus.Active } user && ulong.TryParse(user.PrivateChannelId, out var own))
                {
                    flag.ChannelId = own.ToString();
                    flag.MessageId = (await _gateway.SendMessageAsync(own, reply)).ToString();
                }

                _flags.SetFields(flag, f => f.ChannelId, f => f.MessageId);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Flag {0}: the member's message could not be posted", flag.Id);
            }
        }

        // Just flagged, the member reads what happened in one line; later news names the title, the reason and where it stands.
        private static InteractionReply MemberMessage(EpisodeFlag flag, BackendInstance instance, string mention)
        {
            var lines = flag.State == FlagState.Searching
                ? new List<string> { DiscordText.FlagHeader(flag.State), DiscordText.ReplacingLine(ReplaceLabels.Spoken(flag), flag.Reason, flag.Note, flag.Block == BlockOutcome.Blocked) }
                : new List<string> { DiscordText.FlagHeader(flag.State), DiscordText.FlagShowLine(flag.Show, ReplaceLabels.Part(flag)), DiscordText.FlagReasonLine(flag.Reason, flag.Note), Status(flag, instance) };

            if (flag.Block != BlockOutcome.Blocked || flag.State != FlagState.Searching)
            {
                lines.Add(DiscordText.FlagBlockLine(flag.Block, InstanceName(instance)));
            }

            if (mention != null)
            {
                lines.Insert(0, mention);
            }

            var buttons = new List<InteractionButton>();

            if (flag.FollowedRequestId.HasValue)
            {
                lines.Add(DiscordText.NowFollowing(flag.Show));
                buttons.Add(new InteractionButton { CustomId = $"{ReplaceRoutes.Unfollow}:{flag.Id}", Label = DiscordText.UnfollowLabel });
            }

            return new InteractionReply { Content = string.Join("\n", lines), Buttons = buttons };
        }

        private static string Status(EpisodeFlag flag, BackendInstance instance) =>
            DiscordText.FlagStatus(flag.State, InstanceName(instance), (int)GiveUpAfter.TotalDays);

        // The flag's connection may have been removed since.
        private static string InstanceName(BackendInstance instance) => instance?.Name ?? DiscordText.Downloader;

        private BackendInstance Instance(ContentType type, int backendId) =>
            _backends.Find(backendId) is { Enable: true } instance && instance.Implementation == BackendImplementations.ForContentType(type) ? instance : null;

        private string Mention(int userId)
        {
            var discordId = _identities.GetForUser(userId).FirstOrDefault(i => i.Provider == UserIdentity.DiscordProvider)?.ExternalId;
            return discordId == null ? null : $"<@{discordId}>";
        }
    }

    // How a flag names what it replaced.
    public static class ReplaceLabels
    {
        // Beside the title on the cards: an episode's code and title, a music album (and track); nothing for a movie.
        public static string Part(EpisodeFlag flag) => flag.ContentType switch
        {
            ContentType.Tv => DiscordText.EpisodeLabel(flag.SeasonNumber, flag.EpisodeNumber, flag.EpisodeTitle),
            ContentType.Music when flag.EpisodeId != 0 => $"· {flag.Album} · {flag.EpisodeNumber}. {flag.EpisodeTitle}",
            ContentType.Music => $"· {flag.Album}",
            _ => null
        };

        // In a sentence: "Severance S2E3", "Dune (2021)", "Abbey Road (1969) by The Beatles", "Something from Abbey Road (1969)".
        public static string Spoken(EpisodeFlag flag) => flag.ContentType switch
        {
            ContentType.Tv => $"{flag.Show} S{flag.SeasonNumber}E{flag.EpisodeNumber}",
            ContentType.Music when flag.EpisodeId != 0 => $"{flag.EpisodeTitle} from {flag.Album}",
            ContentType.Music => $"{flag.Album} by {flag.Show}",
            _ => flag.Show
        };
    }

    // The custom IDs of /replace and its message (Unfollow keeps the name /bad-episode's messages have).
    public static class ReplaceRoutes
    {
        public const string Command = "replace";
        public const string Unfollow = "flag-unfollow";

        // Which of several titles a typed one meant.
        public const string Title = "replace-title";

        // The member's card: a season or album, an episode or track, the reason, Replace and Cancel, and the form that
        // asks what's wrong when the reason is Other.
        public const string Part = "replace-part";
        public const string Piece = "replace-piece";
        public const string Reason = "replace-reason";
        public const string Go = "replace-go";
        public const string Cancel = "replace-cancel";
        public const string Note = "replace-note";
        public const string NoteField = "note";
    }
}
