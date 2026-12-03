using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Datastore.Events;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Music
{
    // Switching an artist's quality profile in Lidarr. Quality is per artist, so a switch reaches everyone on it: a higher
    // one goes ahead at once (Lidarr replaces the files with better ones as it finds them), a lower one waits for an admin,
    // because the files are deleted to free their space and downloaded again. Asks wait in the admin queue, as an anime
    // show's language switch does (Anime.LanguageSwitchService, which this follows).
    public interface IQualitySwitchService
    {
        // A member picks a quality for an artist Lidarr has: higher switches, lower asks. One ask waits per artist.
        Task<ServiceResult> SwitchAsync(RequestCaller caller, int artistKey, int qualityId);

        // The lower quality goes in: the profile, the files deleted, a search; everyone on the artist is told.
        Task<ServiceResult> ApproveAsync(int askId, Actor admin, string adminName);

        // The artist stays as it is; whoever asked is told.
        Task<ServiceResult> DenyAsync(int askId, Actor admin, string adminName);

        // An admin's own switch of a request's artist, either way, with no ask.
        Task<ServiceResult> AdminSwitchAsync(int requestId, int qualityId, Actor admin, string adminName);

        // The quality profiles a music request's Lidarr has, best first, and the one it's on now (the artist's in Lidarr,
        // else the request's, else the connection's), for the web app's quality menu; none when they can't be read.
        Task<QualityChoices> QualitiesForAsync(int requestId);

        string AskerName(QualitySwitch ask);
    }

    public class QualitySwitchService : IQualitySwitchService, IHandleAsync<ModelEvent<Request>>
    {
        public const string AskAction = "music.quality.ask";
        public const string SwitchAction = "music.quality";
        public const string DenyAction = "music.quality.deny";
        public const string CloseAction = "music.quality.closed";

        private readonly IQualitySwitchRepository _asks;
        private readonly IRequestService _requests;
        private readonly IRequestRepository _requestStore;
        private readonly ILidarrApi _lidarr;
        private readonly IBackendService _backends;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IGuildSetupService _guildSetup;
        private readonly IAuditService _audit;
        private readonly IEventAggregator _events;
        private readonly Logger _logger;

        public QualitySwitchService(IQualitySwitchRepository asks,
                                    IRequestService requests,
                                    IRequestRepository requestStore,
                                    ILidarrApi lidarr,
                                    IBackendService backends,
                                    IDiscordGuildGateway gateway,
                                    IGuildSetupService guildSetup,
                                    IAuditService audit,
                                    IEventAggregator events,
                                    Logger logger)
        {
            _asks = asks;
            _requests = requests;
            _requestStore = requestStore;
            _lidarr = lidarr;
            _backends = backends;
            _gateway = gateway;
            _guildSetup = guildSetup;
            _audit = audit;
            _events = events;
            _logger = logger;
        }

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        public async Task<ServiceResult> SwitchAsync(RequestCaller caller, int artistKey, int qualityId)
        {
            var detail = await _requests.DetailAsync(caller, ContentType.Music, artistKey);

            if (detail.Error != null)
            {
                return ServiceResult.Fail(detail.Error);
            }

            var state = detail.Value;
            var artist = state.Item.Title;

            if (state.Item.LibraryId is not { } artistId)
            {
                return ServiceResult.Fail(MusicText.NotInLibraryYet(artist));
            }

            var from = state.QualityRanks.FirstOrDefault(r => r.Id == state.Item.QualityProfileId);
            var to = state.QualityRanks.FirstOrDefault(r => r.Id == qualityId);
            var change = MusicQuality.Compare(from, to);

            if (to == null || change == QualityChange.Same)
            {
                return ServiceResult.Fail(Unchanged(artist, from, to));
            }

            var target = new Target(state.Instance, artistId, artistKey, artist, to);

            if (change == QualityChange.Higher || caller.AsAdmin)
            {
                return await ApplyAsync(target, change == QualityChange.Lower, caller.Actor, null);
            }

            return await AskAsync(caller, state, target, from);
        }

        private static string Unchanged(string artist, QualityRank from, QualityRank to)
        {
            if (to == null)
            {
                return MusicText.QualityGone;
            }

            return from == null || from.Id == to.Id ? MusicText.QualityAlreadySet(artist, to.Name) : MusicText.QualitySameRank(artist, to.Name, from.Name);
        }

        private async Task<ServiceResult> AskAsync(RequestCaller caller, TitleState state, Target target, QualityRank from)
        {
            if (_asks.PendingFor(target.Instance.Id, target.ArtistKey) is { } waiting)
            {
                return ServiceResult.Ok(MusicText.QualityAskAlreadyWaiting(target.Artist, waiting.QualityName));
            }

            var ask = _asks.Insert(new QualitySwitch
            {
                BackendId = target.Instance.Id,
                ArtistId = target.ArtistId,
                ArtistKey = target.ArtistKey,
                Title = target.Artist,
                PosterUrl = state.Item.PosterUrl,
                QualityProfileId = target.Quality.Id,
                QualityName = target.Quality.Name,
                FromName = from?.Name,
                UserId = caller.User.Id,
                RequestId = state.Active?.Id,
                Status = QualitySwitchStatus.Pending,
                Asked = Clock()
            });

            _audit.Record(caller.Actor, AskAction, "title", $"music:{target.ArtistKey}", $"{target.Artist} on {target.Instance.Name}: asked for {target.Quality.Name}");
            await PostCardAsync(ask, caller.Name, target.Instance.Name);
            _events.PublishEvent(new AdminQueueChangedEvent());

            return ServiceResult.Ok(MusicText.QualityAsked(target.Artist, target.Quality.Name));
        }

        public async Task<ServiceResult> ApproveAsync(int askId, Actor admin, string adminName)
        {
            var ask = _asks.Find(askId);

            if (Undecidable(ask) is { } refused)
            {
                return refused;
            }

            // Decided before Lidarr is asked, so a Deny or a second Approve meanwhile changes nothing; reopened if it fails.
            Decide(ask, QualitySwitchStatus.Approved, admin, adminName);
            var quality = new QualityRank(ask.QualityProfileId, ask.QualityName, 0, 0);
            var result = await ApplyAsync(new Target(_backends.Find(ask.BackendId), ask.ArtistId, ask.ArtistKey, ask.Title, quality), true, admin, ask);

            if (!result.Success)
            {
                Reopen(ask);
            }

            return result;
        }

        public async Task<ServiceResult> DenyAsync(int askId, Actor admin, string adminName)
        {
            var ask = _asks.Find(askId);

            if (Undecidable(ask) is { } refused)
            {
                return refused;
            }

            Decide(ask, QualitySwitchStatus.Denied, admin, adminName);
            var asker = AskerName(ask);

            _audit.Record(admin, DenyAction, "title", $"music:{ask.ArtistKey}", $"{ask.Title}: {asker} asked for {ask.QualityName}");
            await _requests.NotifyAsync(ask.UserId, MusicText.QualityAskDeniedNotice(ask.Title, ask.QualityName));
            await EditCardAsync(ask);
            _events.PublishEvent(new AdminQueueChangedEvent());

            return ServiceResult.Ok(MusicText.QualityAskDenied(ask, asker));
        }

        // Gone, or decided already: a late click changes nothing.
        private static ServiceResult Undecidable(QualitySwitch ask)
        {
            if (ask == null)
            {
                return ServiceResult.Fail(MusicText.QualityAskNotFound);
            }

            return ask.Status == QualitySwitchStatus.Pending ? null : ServiceResult.Fail(MusicText.QualityAskAlreadyDecided(ask));
        }

        public async Task<ServiceResult> AdminSwitchAsync(int requestId, int qualityId, Actor admin, string adminName)
        {
            var request = _requestStore.Find(requestId);

            if (request is not { ContentType: ContentType.Music, ArtistKey: not null })
            {
                return ServiceResult.Fail(DiscordText.RequestNotFound);
            }

            var instance = _backends.Find(request.BackendId ?? 0);

            if (instance is not { Enable: true })
            {
                return ServiceResult.Fail(DiscordText.RequestsPausedForNow(ContentType.Music));
            }

            if (await ReadAsync(instance, request) is not ({ } ranks, var artist))
            {
                return ServiceResult.Fail(DiscordText.BackendUnavailable);
            }

            if (ranks.FirstOrDefault(r => r.Id == qualityId) is not { } to)
            {
                return ServiceResult.Fail(MusicText.QualityGone);
            }

            // Lidarr doesn't have the artist yet (a request still waiting, say): it goes in at this quality when it's sent.
            // Once Lidarr has it, the artist's own profile is the one to switch, whatever the request says.
            if (artist?.LibraryId is not { } artistId)
            {
                request.QualityProfileId = to.Id;
                _requestStore.Update(request);
                return ServiceResult.Ok(MusicText.QualityKept(request.Label, to.Name));
            }

            // An ask waiting for this quality is the same switch: it's approved, and whoever asked is told.
            if (_asks.PendingFor(instance.Id, request.ArtistKey.Value) is { } waiting && waiting.QualityProfileId == to.Id)
            {
                return await ApproveAsync(waiting.Id, admin, adminName);
            }

            var from = ranks.FirstOrDefault(r => r.Id == artist.QualityProfileId);
            var change = MusicQuality.Compare(from, to);

            if (change == QualityChange.Same)
            {
                return ServiceResult.Fail(Unchanged(request.Label, from, to));
            }

            return await ApplyAsync(new Target(instance, artistId, request.ArtistKey.Value, request.Label, to), change == QualityChange.Lower, admin, null);
        }

        public async Task<QualityChoices> QualitiesForAsync(int requestId)
        {
            var request = _requestStore.Find(requestId);
            var instance = request is { ContentType: ContentType.Music } ? _backends.Find(request.BackendId ?? 0) : null;

            if (instance is not { Enable: true } || await ReadAsync(instance, request) is not ({ } ranks, var artist))
            {
                return new QualityChoices(Array.Empty<QualityRank>(), null);
            }

            var current = artist?.LibraryId.HasValue == true ? artist.QualityProfileId : request.QualityProfileId;
            current ??= BackendService.ResolveProfile(ranks.Select(r => new NamedItem(r.Id, r.Name)).ToList(), instance.Config.QualityProfile)?.Id;

            return new QualityChoices(ranks.OrderByDescending(r => r.Cutoff).ThenByDescending(r => r.Best).ToList(), current);
        }

        // Lidarr's quality profiles, and the request's artist as Lidarr has it (null when it has no such artist); null
        // when Lidarr can't be read.
        private async Task<(List<QualityRank> Ranks, MediaLookupResult Artist)?> ReadAsync(BackendInstance instance, Request request)
        {
            try
            {
                var ranks = await _lidarr.GetQualityRanksAsync(instance.Config);
                var artist = request.MusicBrainzId == null ? null : await _lidarr.LookupArtistAsync(instance.Config, request.MusicBrainzId);
                return (ranks, artist);
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Reading the quality profiles or the artist on {0} failed", instance.Name);
                return null;
            }
        }

        // The switch itself: the artist's quality profile in Lidarr, for a lower one its files deleted, then a search for
        // the artist; every request for it and its people, the audit log, and the approved ask's asker.
        private async Task<ServiceResult> ApplyAsync(Target target, bool lower, Actor actor, QualitySwitch approved)
        {
            if (target.Instance is not { Enable: true })
            {
                return ServiceResult.Fail(DiscordText.RequestsPausedForNow(ContentType.Music));
            }

            try
            {
                await _lidarr.SetArtistProfilesAsync(target.Instance.Config, target.ArtistId, target.Quality.Id, null);

                if (lower)
                {
                    await _lidarr.DeleteTrackFilesAsync(target.Instance.Config, target.ArtistId);
                }

                await _lidarr.SearchAsync(target.Instance.Config, target.ArtistId);
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Switching {0} to {1} on {2} failed", target.Artist, target.Quality.Name, target.Instance.Name);
                return ServiceResult.Fail(DiscordText.BackendUnavailable);
            }

            var name = target.Quality.Name;
            var (notice, note) = lower
                ? (MusicText.QualityLoweredNotice(target.Artist, name), MusicText.QualityLoweredNote(name))
                : (MusicText.QualityRaisedNotice(target.Artist, name), MusicText.QualityRaisedNote(name));
            var told = await _requests.ApplyQualityAsync(target.Instance, target.ArtistKey, target.Quality.Id, notice, note);
            _audit.Record(actor, SwitchAction, "title", $"music:{target.ArtistKey}", $"{target.Artist} on {target.Instance.Name} now {name}{(lower ? ", files deleted" : string.Empty)}");

            if (approved != null)
            {
                await TellAskerAsync(approved, told);
            }
            else if (_asks.PendingFor(target.Instance.Id, target.ArtistKey) is { } waiting)
            {
                // A waiting ask was made against the quality the artist had: it's out of date now, so it closes.
                await CloseAsync(waiting, $"{target.Artist}: switched to {name} before an admin decided");
            }

            _events.PublishEvent(new AdminQueueChangedEvent());

            return ServiceResult.Ok(MusicText.QualitySwitched(target.Artist, name, target.Instance.Name));
        }

        // Whoever asked hears it unless their request's message already said so; the ask's card says it's switched. Only a
        // lower quality is ever asked for.
        private async Task TellAskerAsync(QualitySwitch ask, IReadOnlyCollection<int> told)
        {
            if (!told.Contains(ask.UserId))
            {
                await _requests.NotifyAsync(ask.UserId, MusicText.QualityLoweredNotice(ask.Title, ask.QualityName));
            }

            await EditCardAsync(ask);
        }

        private void Decide(QualitySwitch ask, QualitySwitchStatus status, Actor admin, string adminName)
        {
            ask.Status = status;
            ask.Decided = Clock();
            ask.DecidedByUserId = admin.UserId;
            ask.DecidedByName = admin.UserId.HasValue ? null : adminName;
            _asks.Update(ask);
        }

        private void Reopen(QualitySwitch ask)
        {
            ask.Status = QualitySwitchStatus.Pending;
            ask.Decided = null;
            ask.DecidedByUserId = null;
            ask.DecidedByName = null;
            _asks.Update(ask);
        }

        // A request that ended takes its waiting ask with it: it leaves the admin queue and whoever asked is told.
        public void HandleAsync(ModelEvent<Request> message)
        {
            if (message.Model == null || (message.Action != ModelAction.Deleted && message.Model.IsActive))
            {
                return;
            }

            if (_asks.PendingForRequest(message.Model.Id) is { } ask)
            {
                CloseAsync(ask, $"{ask.Title}: its request ended before an admin decided").GetAwaiter().GetResult();
            }
        }

        private async Task CloseAsync(QualitySwitch ask, string why)
        {
            ask.Status = QualitySwitchStatus.Closed;
            ask.Decided = Clock();
            _asks.Update(ask);

            _audit.Record(Actor.System, CloseAction, "title", $"music:{ask.ArtistKey}", why);
            await _requests.NotifyAsync(ask.UserId, MusicText.QualityAskClosedNotice(ask.Title, ask.QualityName));
            await EditCardAsync(ask);
            _events.PublishEvent(new AdminQueueChangedEvent());
        }

        public string AskerName(QualitySwitch ask) => _requests.DisplayName(ask.UserId) ?? $"user {ask.UserId}";

        // The ask's card in the admin channel, with Approve and Deny.
        private async Task PostCardAsync(QualitySwitch ask, string asker, string instance)
        {
            if (!ulong.TryParse(_guildSetup.GetConfig()?.AdminChannelId, out var channel))
            {
                return;
            }

            try
            {
                var id = await _gateway.SendMessageAsync(channel, new InteractionReply
                {
                    Content = MusicText.QualityAskCard(ask, asker, instance),
                    Embeds = new List<InteractionEmbed> { new() { Title = ask.Title, ThumbnailUrl = ask.PosterUrl, Color = RequestCards.PendingColor } },
                    Buttons = new List<InteractionButton>
                    {
                        new() { CustomId = $"{MusicRoutes.ApproveQuality}:{ask.Id}", Label = DiscordText.ApproveLabel, Style = ButtonStyle.Success },
                        new() { CustomId = $"{MusicRoutes.DenyQuality}:{ask.Id}", Label = DiscordText.DenyLabel, Style = ButtonStyle.Danger }
                    }
                });

                ask.CardMessageId = id.ToString();
                _asks.Update(ask);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Could not post the card for quality switch {0}", ask.Id);
            }
        }

        // Decided: the card says how, without its buttons.
        private async Task EditCardAsync(QualitySwitch ask)
        {
            if (!ulong.TryParse(ask.CardMessageId, out var card) || !ulong.TryParse(_guildSetup.GetConfig()?.AdminChannelId, out var channel))
            {
                return;
            }

            try
            {
                var by = _requests.DisplayName(ask.DecidedByUserId) ?? ask.DecidedByName;
                await _gateway.EditMessageAsync(channel, card, new InteractionReply { Content = MusicText.QualityAskDecidedCard(ask, AskerName(ask), by), KeepEmbeds = true });
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Could not edit the card for quality switch {0}", ask.Id);
            }
        }

        // The artist in Lidarr a switch is for, and the quality it goes to.
        private sealed record Target(BackendInstance Instance, int ArtistId, int ArtistKey, string Artist, QualityRank Quality);
    }
}
