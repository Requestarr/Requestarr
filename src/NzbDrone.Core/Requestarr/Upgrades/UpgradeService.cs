using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Upgrades
{
    // /upgrade: a member asks for a better copy of a library title. The connection's Upgrades setting decides, per tier
    // (UpgradePlans): automatic moves the title to the better quality profile and searches at once (the app swaps the
    // files in as it finds them); needs approval waits in the admin queue, as a music quality switch does.
    public interface IUpgradeService
    {
        // What happens to the title (its connection and ID there), in the words the member is answered with.
        Task<ServiceResult> UpgradeAsync(RequestarrUser user, Actor actor, int backendId, int itemId);

        // The ask's upgrade goes ahead; whoever asked is told.
        Task<ServiceResult> ApproveAsync(int askId, Actor admin, string adminName);

        // The title stays as it is; whoever asked is told.
        Task<ServiceResult> DenyAsync(int askId, Actor admin, string adminName);

        string AskerName(UpgradeAsk ask);
    }

    public class UpgradeService : IUpgradeService
    {
        public const string UpgradeAction = "title.upgrade";
        public const string AskAction = "title.upgrade.ask";
        public const string DenyAction = "title.upgrade.deny";

        private readonly IUpgradeAskRepository _asks;
        private readonly IBackendService _backends;
        private readonly IRequestService _requests;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IGuildSetupService _guildSetup;
        private readonly IAuditService _audit;
        private readonly IEventAggregator _events;
        private readonly Logger _logger;

        public UpgradeService(IUpgradeAskRepository asks,
                              IBackendService backends,
                              IRequestService requests,
                              IDiscordGuildGateway gateway,
                              IGuildSetupService guildSetup,
                              IAuditService audit,
                              IEventAggregator events,
                              Logger logger)
        {
            _asks = asks;
            _backends = backends;
            _requests = requests;
            _gateway = gateway;
            _guildSetup = guildSetup;
            _audit = audit;
            _events = events;
            _logger = logger;
        }

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        public async Task<ServiceResult> UpgradeAsync(RequestarrUser user, Actor actor, int backendId, int itemId)
        {
            if (_backends.Find(backendId) is not { Enable: true } instance)
            {
                return ServiceResult.Fail(UpgradeText.TitleNotFound);
            }

            var api = _backends.ApiFor(instance);
            MediaLookupResult item;
            List<TieredProfile> profiles;

            try
            {
                item = await api.GetItemAsync(instance.Config, itemId);
                profiles = QualityTiers.Sort(instance.Implementation, await api.GetQualityProfileDetailsAsync(instance.Config));
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Reading a title or the quality profiles on {0} failed", instance.Name);
                return ServiceResult.Fail(UpgradeText.AppUnavailable(instance.Name));
            }

            if (item == null)
            {
                return ServiceResult.Fail(UpgradeText.TitleNotFound);
            }

            var title = Titles.WithYear(item.Title, item.Year);
            var plan = UpgradePlans.Plan(profiles, item.QualityProfileId, UpgradeTiers.Normalize(instance.Config.Upgrades, instance.Implementation));
            var target = new Target(instance, itemId, title, plan.From, plan.To);

            return plan.Outcome switch
            {
                UpgradeOutcome.Automatic => await ApplyAsync(target, actor),
                UpgradeOutcome.NeedsApproval => await AskAsync(user, actor, target, plan, item.PosterUrl),
                UpgradeOutcome.Disabled => ServiceResult.Ok(UpgradeText.TurnedOff(title)),
                UpgradeOutcome.Best => ServiceResult.Ok(UpgradeText.AlreadyBest(title)),
                _ => ServiceResult.Fail(UpgradeText.UnknownQuality(title))
            };
        }

        private async Task<ServiceResult> AskAsync(RequestarrUser user, Actor actor, Target target, UpgradePlan plan, string posterUrl)
        {
            if (_asks.PendingFor(target.Instance.Id, target.ItemId) != null)
            {
                return ServiceResult.Ok(UpgradeText.AlreadyAsked(target.Title));
            }

            var ask = _asks.Insert(new UpgradeAsk
            {
                BackendId = target.Instance.Id,
                ContentType = ContentTypeOf(target.Instance),
                ItemId = target.ItemId,
                Title = target.Title,
                PosterUrl = posterUrl,
                FromProfileId = target.From.Id,
                FromLabel = target.From.Label,
                ToProfileId = target.To.Id,
                ToLabel = target.To.Label,
                ToTier = target.To.Tier,
                Within = plan.Within,
                UserId = user.Id,
                Status = UpgradeAskStatus.Pending,
                Asked = Clock()
            });

            _audit.Record(actor, AskAction, "title", Subject(ask.BackendId, ask.ItemId), $"{ask.Title} on {target.Instance.Name}: asked for {ask.ToLabel}");
            await PostCardAsync(ask, user.DisplayName, target.Instance.Name);
            _events.PublishEvent(new AdminQueueChangedEvent());

            return ServiceResult.Ok(UpgradeText.Asked(plan));
        }

        public async Task<ServiceResult> ApproveAsync(int askId, Actor admin, string adminName)
        {
            var ask = _asks.Find(askId);

            if (Undecidable(ask) is { } refused)
            {
                return refused;
            }

            // Decided before the app is asked, so a Deny or a second Approve meanwhile changes nothing; reopened if it fails.
            Decide(ask, UpgradeAskStatus.Approved, admin, adminName);
            var from = new TieredProfile(ask.FromProfileId, null, 0, 0, ask.FromLabel);
            var to = new TieredProfile(ask.ToProfileId, ask.ToTier, 0, 0, ask.ToLabel);
            var result = await ApplyAsync(new Target(_backends.Find(ask.BackendId), ask.ItemId, ask.Title, from, to), admin);

            if (!result.Success)
            {
                Decide(ask, UpgradeAskStatus.Pending, null, null);
                return result;
            }

            await _requests.NotifyAsync(ask.UserId, UpgradeText.ApprovedNotice(ask));
            await EditCardAsync(ask);
            _events.PublishEvent(new AdminQueueChangedEvent());

            return ServiceResult.Ok(UpgradeText.Approved(ask));
        }

        public async Task<ServiceResult> DenyAsync(int askId, Actor admin, string adminName)
        {
            var ask = _asks.Find(askId);

            if (Undecidable(ask) is { } refused)
            {
                return refused;
            }

            Decide(ask, UpgradeAskStatus.Denied, admin, adminName);
            var asker = AskerName(ask);

            _audit.Record(admin, DenyAction, "title", Subject(ask.BackendId, ask.ItemId), $"{ask.Title}: {asker} asked for {ask.ToLabel}");
            await _requests.NotifyAsync(ask.UserId, UpgradeText.DeniedNotice(ask));
            await EditCardAsync(ask);
            _events.PublishEvent(new AdminQueueChangedEvent());

            return ServiceResult.Ok(UpgradeText.Denied(ask, asker));
        }

        public string AskerName(UpgradeAsk ask) => _requests.DisplayName(ask.UserId) ?? $"user {ask.UserId}";

        // Gone, or decided already: a late click changes nothing.
        private static ServiceResult Undecidable(UpgradeAsk ask)
        {
            if (ask == null)
            {
                return ServiceResult.Fail(UpgradeText.AskNotFound);
            }

            return ask.Status == UpgradeAskStatus.Pending ? null : ServiceResult.Fail(UpgradeText.AskAlreadyDecided(ask));
        }

        // The upgrade itself: the title's quality profile in the app, then a search, so better files come in and replace
        // the ones there as they're found.
        private async Task<ServiceResult> ApplyAsync(Target target, Actor actor)
        {
            if (target.Instance is not { Enable: true })
            {
                return ServiceResult.Fail(UpgradeText.TitleNotFound);
            }

            try
            {
                var api = _backends.ApiFor(target.Instance);
                await api.SetQualityProfileAsync(target.Instance.Config, target.ItemId, target.To.Id);
                await api.SearchAsync(target.Instance.Config, target.ItemId);
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Upgrading {0} to {1} on {2} failed", target.Title, target.To.Label, target.Instance.Name);
                return ServiceResult.Fail(UpgradeText.AppUnavailable(target.Instance.Name));
            }

            _audit.Record(actor, UpgradeAction, "title", Subject(target.Instance.Id, target.ItemId), $"{target.Title} on {target.Instance.Name}: {target.From.Label} to {target.To.Label}");

            return ServiceResult.Ok(UpgradeText.Upgrading(target.Title, target.From.Label, target.To.Label));
        }

        private void Decide(UpgradeAsk ask, UpgradeAskStatus status, Actor admin, string adminName)
        {
            ask.Status = status;
            ask.Decided = admin == null ? null : Clock();
            ask.DecidedByUserId = admin?.UserId;
            ask.DecidedByName = admin is { UserId: null } ? adminName : null;
            _asks.Update(ask);
        }

        // The ask's card in the admin channel, with Approve and Deny.
        private async Task PostCardAsync(UpgradeAsk ask, string asker, string instance)
        {
            if (!ulong.TryParse(_guildSetup.GetConfig()?.AdminChannelId, out var channel))
            {
                return;
            }

            try
            {
                var id = await _gateway.SendMessageAsync(channel, new InteractionReply
                {
                    Content = UpgradeText.AskCard(ask, asker, instance),
                    Embeds = new List<InteractionEmbed> { new() { Title = ask.Title, ThumbnailUrl = ask.PosterUrl, Color = RequestCards.PendingColor } },
                    Buttons = new List<InteractionButton>
                    {
                        new() { CustomId = $"{UpgradeRoutes.Approve}:{ask.Id}", Label = DiscordText.ApproveLabel, Style = ButtonStyle.Success },
                        new() { CustomId = $"{UpgradeRoutes.Deny}:{ask.Id}", Label = DiscordText.DenyLabel, Style = ButtonStyle.Danger }
                    }
                });

                ask.CardMessageId = id.ToString();
                _asks.SetFields(ask, a => a.CardMessageId);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Could not post the card for upgrade ask {0}", ask.Id);
            }
        }

        // Decided: the card says how, without its buttons.
        private async Task EditCardAsync(UpgradeAsk ask)
        {
            if (!ulong.TryParse(ask.CardMessageId, out var card) || !ulong.TryParse(_guildSetup.GetConfig()?.AdminChannelId, out var channel))
            {
                return;
            }

            try
            {
                var by = _requests.DisplayName(ask.DecidedByUserId) ?? ask.DecidedByName;
                await _gateway.EditMessageAsync(channel, card, new InteractionReply { Content = UpgradeText.AskDecidedCard(ask, AskerName(ask), by), KeepEmbeds = true });
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Could not edit the card for upgrade ask {0}", ask.Id);
            }
        }

        private static ContentType ContentTypeOf(BackendInstance instance) => instance.Implementation switch
        {
            BackendImplementations.Sonarr => ContentType.Tv,
            BackendImplementations.Lidarr => ContentType.Music,
            _ => ContentType.Movie
        };

        private static string Subject(int backendId, int itemId) => $"{backendId}:{itemId}";

        // The title in the app an upgrade is for, and the profiles it goes from and to.
        private sealed record Target(BackendInstance Instance, int ItemId, string Title, TieredProfile From, TieredProfile To);
    }
}
