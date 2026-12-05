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
using Requestarr.Core.TitleSettings;
using Requestarr.Core.Users;

namespace Requestarr.Core.Anime
{
    // Switching an anime show's language, which means a new download: members ask, an admin approves or denies, and
    // admins can switch directly. Sonarr has no request approval, so asks wait in Requestarr's own admin queue, the way
    // requests waiting for approval do.
    public interface ILanguageSwitchService
    {
        // A member asks to switch a show they can see the card of. One ask waits per show; asking again changes nothing.
        Task<ServiceResult> AskAsync(RequestCaller caller, int tvdbId, AnimeLanguage language);

        // The show's tag changes in Sonarr, everyone on it is told, and it's audited.
        Task<ServiceResult> ApproveAsync(int askId, Actor admin, string adminName);

        // The show stays as it is; whoever asked is told.
        Task<ServiceResult> DenyAsync(int askId, Actor admin, string adminName);

        // An admin's own switch of a request's show, with no ask. The language becomes the show's own choice.
        Task<ServiceResult> SwitchAsync(int requestId, AnimeLanguage language, Actor admin, string adminName);

        // An admin's choice for a request's show, on its page in the web app: Dub or Sub whatever its Sonarr's default is,
        // or null to follow the default. The show switches now when that changes its language.
        Task<ServiceResult> ChooseAsync(int requestId, AnimeLanguage? language, Actor admin, string adminName);

        string AskerName(LanguageSwitch ask);
    }

    public class LanguageSwitchService : ILanguageSwitchService, IHandleAsync<ModelEvent<Request>>
    {
        public const string AskAction = "anime.switch.ask";
        public const string SwitchAction = "anime.switch";
        public const string DenyAction = "anime.switch.deny";
        public const string CloseAction = "anime.switch.closed";
        public const string ChoiceAction = "anime.language.choice";

        private readonly ILanguageSwitchRepository _asks;
        private readonly IRequestService _requests;
        private readonly IRequestRepository _requestStore;
        private readonly ITitleSettingRepository _titleSettings;
        private readonly IAnimeService _anime;
        private readonly IBackendService _backends;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IGuildSetupService _guildSetup;
        private readonly IAuditService _audit;
        private readonly IEventAggregator _events;
        private readonly Logger _logger;

        public LanguageSwitchService(ILanguageSwitchRepository asks,
                                     IRequestService requests,
                                     IRequestRepository requestStore,
                                     ITitleSettingRepository titleSettings,
                                     IAnimeService anime,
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
            _titleSettings = titleSettings;
            _anime = anime;
            _backends = backends;
            _gateway = gateway;
            _guildSetup = guildSetup;
            _audit = audit;
            _events = events;
            _logger = logger;
        }

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        public async Task<ServiceResult> AskAsync(RequestCaller caller, int tvdbId, AnimeLanguage language)
        {
            var detail = await _requests.DetailAsync(caller, ContentType.Tv, tvdbId);

            if (detail.Error != null)
            {
                return ServiceResult.Fail(detail.Error);
            }

            var state = detail.Value;
            var label = Titles.WithYear(state.Item.Title, state.Item.Year);

            if (Refusal(state, label, language) is { } refused)
            {
                return refused;
            }

            // Read again right before saving: another click may have asked while Sonarr was being looked up.
            if (_asks.PendingFor(state.Instance.Id, tvdbId) is { } waiting)
            {
                return ServiceResult.Ok(DiscordText.LanguageAskAlreadyWaiting(label, waiting.Language));
            }

            var ask = _asks.Insert(new LanguageSwitch
            {
                BackendId = state.Instance.Id,
                TvdbId = tvdbId,
                Title = state.Item.Title,
                Year = state.Item.Year,
                PosterUrl = state.Item.PosterUrl,
                Language = language,
                UserId = caller.User.Id,
                RequestId = state.Active?.Id,
                Status = LanguageSwitchStatus.Pending,
                Asked = Clock()
            });

            _audit.Record(caller.Actor, AskAction, "title", $"tv:{tvdbId}", $"{label} on {state.Instance.Name}: asked for {DiscordText.Label(language)}");
            await PostCardAsync(ask, caller.Name, state.Instance.Name);
            _events.PublishEvent(new AdminQueueChangedEvent());

            return ServiceResult.Ok(DiscordText.LanguageAsked(label, language));
        }

        // Why there's nothing to ask: sub and dub aren't used for it here, it has no language yet, or it has this one.
        private static ServiceResult Refusal(TitleState state, string label, AnimeLanguage language)
        {
            if (state.Anime == null)
            {
                return ServiceResult.Fail(DiscordText.AnimeOffHere);
            }

            if (state.Language == null)
            {
                return ServiceResult.Fail(DiscordText.LanguageNotSet(label));
            }

            return state.Language == language ? ServiceResult.Fail(DiscordText.LanguageAlreadySet(label, language)) : null;
        }

        public async Task<ServiceResult> ApproveAsync(int askId, Actor admin, string adminName)
        {
            var ask = _asks.Find(askId);

            if (Undecidable(ask) is { } refused)
            {
                return refused;
            }

            // Decided before Sonarr is asked, so a Deny or a second Approve meanwhile changes nothing; reopened if it fails.
            Decide(ask, LanguageSwitchStatus.Approved, admin, adminName);
            var result = await SwitchShowAsync(_backends.Find(ask.BackendId), ask.TvdbId, ask.Label, ask.Language, admin, ask);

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

            Decide(ask, LanguageSwitchStatus.Denied, admin, adminName);
            var asker = AskerName(ask);

            _audit.Record(admin, DenyAction, "title", $"tv:{ask.TvdbId}", $"{ask.Label}: {asker} asked for {DiscordText.Label(ask.Language)}");
            await _requests.NotifyAsync(ask.UserId, DiscordText.LanguageAskDeniedNotice(ask.Label, ask.Language));
            await EditCardAsync(ask);
            _events.PublishEvent(new AdminQueueChangedEvent());

            return ServiceResult.Ok(DiscordText.LanguageAskDenied(ask, asker));
        }

        // Gone, or decided already: a late click changes nothing.
        private static ServiceResult Undecidable(LanguageSwitch ask)
        {
            if (ask == null)
            {
                return ServiceResult.Fail(DiscordText.LanguageAskNotFound);
            }

            return ask.Status == LanguageSwitchStatus.Pending ? null : ServiceResult.Fail(DiscordText.LanguageAskAlreadyDecided(ask));
        }

        public async Task<ServiceResult> SwitchAsync(int requestId, AnimeLanguage language, Actor admin, string adminName)
        {
            var request = _requestStore.Find(requestId);

            if (request == null)
            {
                return ServiceResult.Fail(DiscordText.RequestNotFound);
            }

            if (!RequestCards.CanSwitchLanguage(request))
            {
                return ServiceResult.Fail(DiscordText.LanguageNotSet(request.Label));
            }

            if (request.Language == language)
            {
                return ServiceResult.Fail(DiscordText.LanguageAlreadySet(request.Label, language));
            }

            // An ask waiting for this language is the same switch: it's approved, and whoever asked is told.
            var backendId = request.BackendId ?? 0;

            if (_asks.PendingFor(backendId, request.TvdbId.Value) is { } waiting && waiting.Language == language)
            {
                return await ApproveAsync(waiting.Id, admin, adminName);
            }

            return await SwitchShowAsync(_backends.Find(backendId), request.TvdbId.Value, request.Label, language, admin, null);
        }

        public async Task<ServiceResult> ChooseAsync(int requestId, AnimeLanguage? language, Actor admin, string adminName)
        {
            var request = _requestStore.Find(requestId);

            if (request == null)
            {
                return ServiceResult.Fail(DiscordText.RequestNotFound);
            }

            if (!RequestCards.CanSwitchLanguage(request))
            {
                return ServiceResult.Fail(DiscordText.LanguageNotSet(request.Label));
            }

            var instance = _backends.Find(request.BackendId ?? 0);
            var wanted = language ?? _anime.ConfigFor(instance).DefaultLanguage;

            if (wanted != request.Language && await SwitchAsync(requestId, wanted, admin, adminName) is { Success: false } failed)
            {
                return failed;
            }

            Remember(request.TvdbId.Value, language);

            // In the Edit window's words.
            var how = language.HasValue ? DiscordText.Label(language.Value) : $"Connection Default ({DiscordText.Label(wanted)})";
            _audit.Record(admin, ChoiceAction, "title", $"tv:{request.TvdbId}", $"{request.Label}: {how}");

            return ServiceResult.Ok($"{request.Label}: {how}.");
        }

        // The show's own language from now on: a new request for it gets this one, not the default.
        private void Remember(int tvdbId, AnimeLanguage? language)
        {
            var setting = _titleSettings.For(ContentType.Tv, tvdbId);
            setting.Language = language;
            _titleSettings.Keep(setting);
        }

        // The switch itself: Sonarr's tag first (found by TVDB ID, so a show added moments ago switches too), then every
        // request for the show and its people, the audit log, and the approved ask's asker. A show Sonarr doesn't have
        // switches only while a request for it is open (it's added in the new language); otherwise there's nothing to do.
        private async Task<ServiceResult> SwitchShowAsync(BackendInstance instance, int tvdbId, string label, AnimeLanguage language, Actor admin, LanguageSwitch approved)
        {
            if (instance is not { Enable: true })
            {
                return ServiceResult.Fail(DiscordText.RequestsPausedForNow(ContentType.Tv));
            }

            if (!_anime.ConfigFor(instance).Enabled)
            {
                return ServiceResult.Fail(DiscordText.AnimeOffHere);
            }

            bool inSonarr;

            try
            {
                inSonarr = await _anime.SetLanguageAsync(instance, tvdbId, language);
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Switching {0} to {1} on {2} failed", label, language, instance.Name);
                return ServiceResult.Fail(DiscordText.BackendUnavailable);
            }

            if (!inSonarr && !_requestStore.ForTitle(ContentType.Tv, tvdbId).Any(r => r.BackendId == instance.Id && r.IsActive))
            {
                return ServiceResult.Fail(DiscordText.NothingToSwitch(label, instance.Name));
            }

            var told = await _requests.ApplyLanguageAsync(instance, tvdbId, language);
            Remember(tvdbId, language);
            _audit.Record(admin, SwitchAction, "title", $"tv:{tvdbId}", $"{label} on {instance.Name} now {DiscordText.Label(language)}");

            if (approved != null)
            {
                await TellAskerAsync(approved, told);
            }

            _events.PublishEvent(new AdminQueueChangedEvent());

            return ServiceResult.Ok(DiscordText.LanguageSwitched(label, language, instance.Name));
        }

        // Whoever asked hears it unless their request's message already said so; the ask's card says it's switched.
        private async Task TellAskerAsync(LanguageSwitch ask, IReadOnlyCollection<int> told)
        {
            if (!told.Contains(ask.UserId))
            {
                await _requests.NotifyAsync(ask.UserId, DiscordText.AnimeSwitchedNotice(ask.Label, ask.Language));
            }

            await EditCardAsync(ask);
        }

        private void Decide(LanguageSwitch ask, LanguageSwitchStatus status, Actor admin, string adminName)
        {
            ask.Status = status;
            ask.Decided = Clock();
            ask.DecidedByUserId = admin.UserId;
            ask.DecidedByName = admin.UserId.HasValue ? null : adminName;
            _asks.Update(ask);
        }

        private void Reopen(LanguageSwitch ask)
        {
            ask.Status = LanguageSwitchStatus.Pending;
            ask.Decided = null;
            ask.DecidedByUserId = null;
            ask.DecidedByName = null;
            _asks.Update(ask);
        }

        // A request that ended (cancelled, denied, removed, deleted) takes its waiting ask with it: nothing is left to switch
        // it for, so it leaves the admin queue and whoever asked is told.
        public void HandleAsync(ModelEvent<Request> message)
        {
            if (message.Model == null || (message.Action != ModelAction.Deleted && message.Model.IsActive))
            {
                return;
            }

            if (_asks.PendingForRequest(message.Model.Id) is { } ask)
            {
                CloseAsync(ask).GetAwaiter().GetResult();
            }
        }

        private async Task CloseAsync(LanguageSwitch ask)
        {
            ask.Status = LanguageSwitchStatus.Closed;
            ask.Decided = Clock();
            _asks.Update(ask);

            _audit.Record(Actor.System, CloseAction, "title", $"tv:{ask.TvdbId}", $"{ask.Label}: its request ended before an admin decided");
            await _requests.NotifyAsync(ask.UserId, DiscordText.LanguageAskClosedNotice(ask.Label, ask.Language));
            await EditCardAsync(ask);
            _events.PublishEvent(new AdminQueueChangedEvent());
        }

        public string AskerName(LanguageSwitch ask) => _requests.DisplayName(ask.UserId) ?? $"user {ask.UserId}";

        // The ask's card in the admin channel, with Approve and Deny.
        private async Task PostCardAsync(LanguageSwitch ask, string asker, string instance)
        {
            if (!ulong.TryParse(_guildSetup.GetConfig()?.AdminChannelId, out var channel))
            {
                return;
            }

            try
            {
                var id = await _gateway.SendMessageAsync(channel, new InteractionReply
                {
                    Content = DiscordText.LanguageAskCard(ask, asker, instance),
                    Embeds = new List<InteractionEmbed> { new() { Title = ask.Label, ThumbnailUrl = ask.PosterUrl, Color = RequestCards.PendingColor } },
                    Buttons = new List<InteractionButton>
                    {
                        new() { CustomId = $"{RequestRoutes.ApproveLanguage}:{ask.Id}", Label = DiscordText.ApproveLabel, Style = ButtonStyle.Success },
                        new() { CustomId = $"{RequestRoutes.DenyLanguage}:{ask.Id}", Label = DiscordText.DenyLabel, Style = ButtonStyle.Danger }
                    }
                });

                ask.CardMessageId = id.ToString();
                _asks.Update(ask);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Could not post the card for language switch {0}", ask.Id);
            }
        }

        // Decided: the card says how, without its buttons.
        private async Task EditCardAsync(LanguageSwitch ask)
        {
            if (!ulong.TryParse(ask.CardMessageId, out var card) || !ulong.TryParse(_guildSetup.GetConfig()?.AdminChannelId, out var channel))
            {
                return;
            }

            try
            {
                var by = _requests.DisplayName(ask.DecidedByUserId) ?? ask.DecidedByName;
                await _gateway.EditMessageAsync(channel, card, new InteractionReply { Content = DiscordText.LanguageAskDecidedCard(ask, AskerName(ask), by), KeepEmbeds = true });
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Could not edit the card for language switch {0}", ask.Id);
            }
        }
    }
}
