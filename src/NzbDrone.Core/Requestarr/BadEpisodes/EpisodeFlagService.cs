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

    // A show in a TV Sonarr's library with at least one episode file.
    public record LibraryShow(BackendInstance Instance, LibraryTitle Title)
    {
        public string Label => Titles.WithYear(Title.Title, Title.Year);
    }

    // The episode a member picked: on which Sonarr, which series, season and episode.
    public record EpisodePick(int BackendId, int SeriesId, int SeasonNumber, int EpisodeNumber);

    // Reply: the member's message (the flag, or a flag after Unfollow). Flag: the flag it's about.
    public record FlagResult(bool Success, string Message, InteractionReply Reply, EpisodeFlag Flag)
    {
        public static FlagResult Fail(string message) => new(false, message, null, null);
    }

    public interface IEpisodeFlagService
    {
        // Shows with episode files in every TV Sonarr, matching what's typed, at most a menu's worth.
        Task<IReadOnlyList<LibraryShow>> FindShowsAsync(string typed);

        // A library show's episodes that have a file; empty when it can't be read.
        Task<IReadOnlyList<EpisodeInfo>> EpisodesWithFilesAsync(int backendId, int seriesId);

        // Right away, with no admin step: Sonarr drops the episode's file, marks the grab it came from failed (which
        // blocklists that release) and searches for the episode again. The member follows the show's request, recorded
        // first when nobody requested it.
        Task<FlagResult> FlagAsync(RequestarrUser user, Actor actor, EpisodePick pick, FlagReason reason, string note);

        // The member's message about the flag, reposted as the replacement goes on.
        void AttachMessage(int flagId, ulong channelId, ulong messageId);

        // Unfollow on the flag's message: the member stops following the show's request. Fails when it's not their flag.
        Task<FlagResult> UnfollowAsync(int flagId, RequestarrUser user, Actor actor);

        Task CheckAsync();
    }

    public class EpisodeFlagService : IEpisodeFlagService, IExecute<EpisodeFlagCheckCommand>
    {
        // How long a replacement is waited for before the member and the admins are told none came in.
        public static readonly TimeSpan GiveUpAfter = TimeSpan.FromDays(7);

        // How long the command's own answer may take to be posted.
        private static readonly TimeSpan AnswerTime = TimeSpan.FromMinutes(1);

        private readonly IEpisodeFlagRepository _flags;
        private readonly IBackendService _backends;
        private readonly ISonarrApi _sonarr;
        private readonly IRequestService _requests;
        private readonly IRequestFeed _feed;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IRequestarrUserRepository _users;
        private readonly IUserIdentityRepository _identities;
        private readonly IAuditService _audit;
        private readonly Logger _logger;

        public EpisodeFlagService(IEpisodeFlagRepository flags,
                                  IBackendService backends,
                                  ISonarrApi sonarr,
                                  IRequestService requests,
                                  IRequestFeed feed,
                                  IDiscordGuildGateway gateway,
                                  IRequestarrUserRepository users,
                                  IUserIdentityRepository identities,
                                  IAuditService audit,
                                  Logger logger)
        {
            _flags = flags;
            _backends = backends;
            _sonarr = sonarr;
            _requests = requests;
            _feed = feed;
            _gateway = gateway;
            _users = users;
            _identities = identities;
            _audit = audit;
            _logger = logger;
        }

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        public void Execute(EpisodeFlagCheckCommand message) => CheckAsync().GetAwaiter().GetResult();

        public async Task<IReadOnlyList<LibraryShow>> FindShowsAsync(string typed)
        {
            var term = (typed ?? string.Empty).Trim();
            var found = new List<LibraryShow>();

            foreach (var instance in _backends.All().Where(b => b.Enable && b.EverConnected && b.Implementation == BackendImplementations.Sonarr))
            {
                try
                {
                    var library = await _sonarr.GetLibraryAsync(instance.Config);
                    found.AddRange(library.Where(t => t.SeasonsWithFiles.Any() && t.Title?.Contains(term, StringComparison.OrdinalIgnoreCase) == true).Select(t => new LibraryShow(instance, t)));
                }
                catch (BackendException ex)
                {
                    _logger.Debug(ex, "Searching {0}'s library failed", instance.Name);
                }
            }

            return found.OrderBy(s => s.Label, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Instance.Name).Take(DiscordLimits.ChoicesPerMenu).ToList();
        }

        public async Task<IReadOnlyList<EpisodeInfo>> EpisodesWithFilesAsync(int backendId, int seriesId)
        {
            if (Sonarr(backendId) is not { } instance)
            {
                return Array.Empty<EpisodeInfo>();
            }

            try
            {
                var episodes = await _sonarr.GetEpisodesAsync(instance.Config, seriesId);
                return episodes?.Where(e => e.EpisodeFileId.HasValue).OrderBy(e => e.SeasonNumber).ThenBy(e => e.EpisodeNumber).ToList() ?? new List<EpisodeInfo>();
            }
            catch (BackendException ex)
            {
                _logger.Debug(ex, "Reading {0}'s episodes failed", instance.Name);
                return Array.Empty<EpisodeInfo>();
            }
        }

        public async Task<FlagResult> FlagAsync(RequestarrUser user, Actor actor, EpisodePick pick, FlagReason reason, string note)
        {
            if (Sonarr(pick.BackendId) is not { } instance)
            {
                return FlagResult.Fail(DiscordText.FlagShowNotFound);
            }

            MediaLookupResult show;
            EpisodeInfo episode;
            List<int> inFile;
            List<int> seasons;
            List<EpisodeHistoryEvent> history;

            try
            {
                show = await _sonarr.GetItemAsync(instance.Config, pick.SeriesId);
                var episodes = await _sonarr.GetEpisodesAsync(instance.Config, pick.SeriesId) ?? new List<EpisodeInfo>();
                episode = episodes.FirstOrDefault(e => e.SeasonNumber == pick.SeasonNumber && e.EpisodeNumber == pick.EpisodeNumber && e.EpisodeFileId.HasValue);

                if (show == null || episode == null)
                {
                    return FlagResult.Fail(show == null ? DiscordText.FlagShowNotFound : DiscordText.FlagEpisodeNotFound);
                }

                // One file can hold several episodes (S01E01E02): all of them go with it, so all are searched for.
                inFile = episodes.Where(e => e.EpisodeFileId == episode.EpisodeFileId).Select(e => e.Id).ToList();
                seasons = episodes.Where(e => e.EpisodeFileId.HasValue).Select(e => e.SeasonNumber).Distinct().Order().ToList();

                // Read before the file goes: the import that brought this file in names the grab it came from.
                history = await _sonarr.GetSeasonHistoryAsync(instance.Config, pick.SeriesId, pick.SeasonNumber);
                await _sonarr.DeleteEpisodeFileAsync(instance.Config, episode.EpisodeFileId.Value);
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Dropping a flagged episode's file on {0} failed", instance.Name);
                return FlagResult.Fail(DiscordText.FlagDropFailed(instance.Name));
            }

            var flag = NewFlag(user, pick, show, episode, history, reason, note);

            // The file goes first, then the grab is marked failed (so its release is blocked before any search), then the search.
            await BlockAsync(instance, flag, GrabOf(history, episode));
            await SearchAsync(instance, flag, inFile);
            _flags.Insert(flag);

            var detail = $"{flag.Show} {EpisodeLabel(flag)} on {instance.Name}: {DiscordText.FlagReasonLabel(reason)}; {flag.Block}; {flag.State}";
            _audit.Record(actor, "episode.flag", "episode", flag.Id.ToString(), detail);

            if (show.TvdbId is { } tvdbId &&
                await _requests.FollowShowAsync(user, actor, new LibrarySeries(instance.Id, pick.SeriesId, tvdbId, show.Title, show.Year, show.PosterUrl, seasons)) is { } followed)
            {
                flag.FollowedRequestId = followed.Id;
                _flags.SetFields(flag, f => f.FollowedRequestId);
            }

            await PostFeedCardAsync(flag, instance);

            return new FlagResult(true, null, MemberMessage(flag, instance, null), flag);
        }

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
                await _requests.UnfollowAsync(requestId, user, actor);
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

            foreach (var flag in _flags.Watched(Clock() - GiveUpAfter))
            {
                // A flag just made has its message attached once the command's answer is posted: news waits for it.
                if (Sonarr(flag.BackendId) is not { } instance || (flag.MessageId == null && Clock() - flag.Flagged < AnswerTime))
                {
                    continue;
                }

                try
                {
                    var state = await NextStateAsync(flag, instance);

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

        private EpisodeFlag NewFlag(RequestarrUser user, EpisodePick pick, MediaLookupResult show, EpisodeInfo episode, List<EpisodeHistoryEvent> history, FlagReason reason, string note) => new()
        {
            UserId = user.Id,
            BackendId = pick.BackendId,
            SeriesId = pick.SeriesId,
            EpisodeId = episode.Id,
            OldFileId = episode.EpisodeFileId ?? 0,
            TvdbId = show.TvdbId,
            EpisodeMonitored = episode.Monitored,
            Show = Titles.WithYear(show.Title, show.Year),
            SeasonNumber = episode.SeasonNumber,
            EpisodeNumber = episode.EpisodeNumber,
            EpisodeTitle = episode.Title,
            Reason = reason,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            State = FlagState.Searching,
            HistoryMark = history.Select(e => e.Id).DefaultIfEmpty(0).Max(),
            Flagged = Clock()
        };

        // The grab the file came from: the import that brought this very file in, then the grab of the same download. A
        // download client that gives no download ID (a blackhole folder) leaves the import without one: then the newest
        // grab of the same release name. None for a file imported by hand, or when Sonarr's history no longer has it.
        private static EpisodeHistoryEvent GrabOf(IReadOnlyList<EpisodeHistoryEvent> history, EpisodeInfo episode)
        {
            var import = history.FirstOrDefault(e => e.EpisodeId == episode.Id && Is(e, EpisodeHistoryEvents.Imported) && e.FileId == episode.EpisodeFileId);

            if (import == null)
            {
                return null;
            }

            var grabs = history.Where(e => e.EpisodeId == episode.Id && Is(e, EpisodeHistoryEvents.Grabbed));

            return import.DownloadId != null
                ? grabs.FirstOrDefault(e => e.DownloadId == import.DownloadId)
                : grabs.FirstOrDefault(e => e.SourceTitle != null && string.Equals(e.SourceTitle, import.SourceTitle, StringComparison.OrdinalIgnoreCase));
        }

        private static bool Is(EpisodeHistoryEvent historyEvent, string type) => string.Equals(historyEvent.EventType, type, StringComparison.OrdinalIgnoreCase);

        // Sonarr's Mark as failed on the grab: Sonarr blocklists that release itself.
        private async Task BlockAsync(BackendInstance instance, EpisodeFlag flag, EpisodeHistoryEvent grab)
        {
            if (grab == null)
            {
                flag.Block = BlockOutcome.NoRecord;
                return;
            }

            try
            {
                await _sonarr.MarkFailedAsync(instance.Config, grab.Id);
                flag.Block = BlockOutcome.Blocked;
                flag.BlockedRelease = grab.SourceTitle;
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Marking {0} failed on {1} didn't work", grab.SourceTitle, instance.Name);
                flag.Block = BlockOutcome.Failed;
            }
        }

        private async Task SearchAsync(BackendInstance instance, EpisodeFlag flag, IReadOnlyCollection<int> episodeIds)
        {
            try
            {
                flag.SearchCommandId = await _sonarr.SearchEpisodesAsync(instance.Config, episodeIds);
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Searching for a flagged episode on {0} failed", instance.Name);
                flag.State = FlagState.SearchFailed;
                flag.Finished = Clock();
            }
        }

        // A new file for the episode ends it, whatever came before. A grab after the flag means it's on its way, even after
        // a search found nothing (Sonarr may grab one later); a search that ended without one found nothing.
        private async Task<FlagState> NextStateAsync(EpisodeFlag flag, BackendInstance instance)
        {
            var episode = (await _sonarr.GetEpisodesAsync(instance.Config, flag.SeriesId))?.FirstOrDefault(e => e.Id == flag.EpisodeId);

            if (episode?.EpisodeFileId is { } file && file != flag.OldFileId)
            {
                return FlagState.Replaced;
            }

            await KeepMonitoredAsync(flag, instance, episode);

            if (!flag.IsOpen)
            {
                return await GrabbedSinceFlagAsync(flag, instance) ? FlagState.Downloading : flag.State;
            }

            if (Clock() - flag.Flagged > GiveUpAfter)
            {
                return FlagState.NotArrived;
            }

            if (flag.State == FlagState.Downloading)
            {
                return FlagState.Downloading;
            }

            // The command before the history: a grab the search makes before it ends is then always seen.
            var search = flag.SearchCommandId is { } id ? await _sonarr.GetCommandAsync(instance.Config, id) : null;

            if (await GrabbedSinceFlagAsync(flag, instance))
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

        private async Task<bool> GrabbedSinceFlagAsync(EpisodeFlag flag, BackendInstance instance) =>
            (await _sonarr.GetSeasonHistoryAsync(instance.Config, flag.SeriesId, flag.SeasonNumber))
            .Any(e => e.Id > flag.HistoryMark && e.EpisodeId == flag.EpisodeId && Is(e, EpisodeHistoryEvents.Grabbed));

        // Sonarr may stop monitoring an episode when its file is deleted; a later grab needs it monitored, as it was.
        private async Task KeepMonitoredAsync(EpisodeFlag flag, BackendInstance instance, EpisodeInfo episode)
        {
            if (flag.EpisodeMonitored && episode is { Monitored: false })
            {
                await _sonarr.SetEpisodeMonitoredAsync(instance.Config, flag.EpisodeId, true);
            }
        }

        // Read again first: an Unfollow or the answer's message may have changed the flag while Sonarr was asked.
        private async Task MoveAsync(EpisodeFlag checkedFlag, BackendInstance instance, FlagState state)
        {
            var flag = _flags.Find(checkedFlag.Id);
            flag.State = state;
            flag.Finished = flag.IsOpen ? null : Clock();
            _flags.SetFields(flag, f => f.State, f => f.Finished);

            _audit.Record(Actor.System, "episode.flag.result", "episode", flag.Id.ToString(), $"{flag.Show}: {state}");
            await RepostMemberMessageAsync(flag, instance);
            await PostFeedCardAsync(flag, instance);
        }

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

        private async Task PostFeedCardAsync(EpisodeFlag flag, BackendInstance instance)
        {
            var member = _users.Find(flag.UserId)?.DisplayName ?? $"user {flag.UserId}";
            var card = new InteractionReply
            {
                Content = string.Join("\n",
                    DiscordText.FlagFeedHeader(member),
                    DiscordText.FlagShowLineAt(flag.Show, EpisodeLabel(flag), instance.Name),
                    DiscordText.FlagReasonLine(flag.Reason, flag.Note),
                    DiscordText.FlagFeedBlockLine(flag.Block, flag.BlockedRelease, instance.Name),
                    DiscordText.FlagHeader(flag.State),
                    Status(flag, instance))
            };

            if (await _feed.PostCardAsync(flag.FeedMessageId, card) is { } posted)
            {
                flag.FeedMessageId = posted;
                _flags.SetFields(flag, f => f.FeedMessageId);
            }
        }

        private static InteractionReply MemberMessage(EpisodeFlag flag, BackendInstance instance, string mention)
        {
            var lines = new List<string>
            {
                DiscordText.FlagHeader(flag.State),
                DiscordText.FlagShowLine(flag.Show, EpisodeLabel(flag)),
                DiscordText.FlagReasonLine(flag.Reason, flag.Note),
                Status(flag, instance),
                DiscordText.FlagBlockLine(flag.Block, InstanceName(instance))
            };

            if (mention != null)
            {
                lines.Insert(0, mention);
            }

            var buttons = new List<InteractionButton>();

            if (flag.FollowedRequestId.HasValue)
            {
                lines.Add(DiscordText.NowFollowing(flag.Show));
                buttons.Add(new InteractionButton { CustomId = $"{BadEpisodeRoutes.Unfollow}:{flag.Id}", Label = DiscordText.UnfollowLabel });
            }

            return new InteractionReply { Content = string.Join("\n", lines), Buttons = buttons };
        }

        private static string Status(EpisodeFlag flag, BackendInstance instance) =>
            DiscordText.FlagStatus(flag.State, InstanceName(instance), (int)GiveUpAfter.TotalDays);

        // The flag's Sonarr may have been removed since.
        private static string InstanceName(BackendInstance instance) => instance?.Name ?? DiscordText.Downloader;

        private static string EpisodeLabel(EpisodeFlag flag) => DiscordText.EpisodeLabel(flag.SeasonNumber, flag.EpisodeNumber, flag.EpisodeTitle);

        private BackendInstance Sonarr(int backendId) => _backends.Find(backendId) is { Enable: true, Implementation: BackendImplementations.Sonarr } instance ? instance : null;

        private string Mention(int userId)
        {
            var discordId = _identities.GetForUser(userId).FirstOrDefault(i => i.Provider == UserIdentity.DiscordProvider)?.ExternalId;
            return discordId == null ? null : $"<@{discordId}>";
        }
    }

    // The custom IDs of the flag's message.
    public static class BadEpisodeRoutes
    {
        public const string Command = "bad-episode";
        public const string Unfollow = "flag-unfollow";
    }
}
