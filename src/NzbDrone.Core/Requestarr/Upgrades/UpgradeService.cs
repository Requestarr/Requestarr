using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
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
    // /upgrade: a member picks a better copy of a library title on its card. The connection's Upgrades setting decides,
    // per tier, what the card offers (UpgradeMenus): automatic starts the upgrade at once (TitleUpgradeService); needs
    // approval waits in the admin queue, as a music quality switch does.
    public interface IUpgradeService
    {
        // The title (its connection and ID there) and every step up it can take; a message instead when there's none.
        Task<UpgradeView> ViewAsync(int backendId, int itemId);

        // The step up to the profile picked on the card, checked against the setting again, in the member's words.
        Task<ServiceResult> UpgradeAsync(RequestarrUser user, Actor actor, int backendId, int itemId, int profileId);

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
        private readonly ITitleUpgradeRepository _upgrades;
        private readonly ITitleUpgradeService _titles;
        private readonly IBackendService _backends;
        private readonly IRequestService _requests;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IGuildSetupService _guildSetup;
        private readonly Admin.IAdminFeed _feed;
        private readonly IAuditService _audit;
        private readonly IEventAggregator _events;
        private readonly Logger _logger;

        public UpgradeService(IUpgradeAskRepository asks,
                              ITitleUpgradeRepository upgrades,
                              ITitleUpgradeService titles,
                              IBackendService backends,
                              IRequestService requests,
                              IDiscordGuildGateway gateway,
                              IGuildSetupService guildSetup,
                              Admin.IAdminFeed feed,
                              IAuditService audit,
                              IEventAggregator events,
                              Logger logger)
        {
            _asks = asks;
            _upgrades = upgrades;
            _titles = titles;
            _backends = backends;
            _requests = requests;
            _gateway = gateway;
            _guildSetup = guildSetup;
            _feed = feed;
            _audit = audit;
            _events = events;
            _logger = logger;
        }

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        public async Task<UpgradeView> ViewAsync(int backendId, int itemId)
        {
            if (_backends.Find(backendId) is not { Enable: true } instance)
            {
                return UpgradeView.Refused(UpgradeText.TitleNotFound);
            }

            var api = _backends.ApiFor(instance);

            try
            {
                var item = await api.GetItemAsync(instance.Config, itemId);

                if (item == null)
                {
                    return UpgradeView.Refused(UpgradeText.TitleNotFound);
                }

                var profiles = await api.GetQualityProfileDetailsAsync(instance.Config);
                var files = await api.GetFilesAsync(instance.Config, itemId);
                var menu = Menu(instance, itemId, item.QualityProfileId ?? 0, profiles, files);
                var title = Titles.WithYear(item.Title, item.Year);

                if (menu.From == null)
                {
                    return UpgradeView.Refused(UpgradeText.UnknownQuality(title));
                }

                return menu.Options.Count == 0 ? UpgradeView.Refused(UpgradeText.AlreadyBest(title)) : new UpgradeView(instance, itemId, title, item.PosterUrl, menu, null);
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Reading a title or the quality profiles on {0} failed", instance.Name);
                return UpgradeView.Refused(UpgradeText.AppUnavailable(instance.Name)) with { Away = instance.Name };
            }
        }

        // What the title has is what its files are; with none yet, what its profile gets (the one it was on, while an upgrade
        // runs). The steps up are the owner's own profiles: the ones Requestarr made are never a choice.
        private UpgradeMenu Menu(BackendInstance instance, int itemId, int profileId, IReadOnlyList<JObject> profiles, IReadOnlyList<LibraryFile> files)
        {
            var tiered = QualityTiers.Sort(instance.Implementation, profiles);
            var has = QualityTiers.MostHave(instance.Implementation, files);
            var ownProfileId = _upgrades.RunningFor(instance.Id, itemId)?.OriginalProfileId ?? profileId;
            var from = has != null
                ? QualityTiers.OfQuality(instance.Implementation, profileId, has)
                : tiered.FirstOrDefault(p => p.Id == ownProfileId);
            var offered = profiles.Where(p => !RequestarrProfiles.IsRequestarrs((string)p["name"]) && (has == null || IsAbove(instance.Implementation, p, has))).Select(p => (int)p["id"]).ToHashSet();

            return UpgradeMenus.Menu(tiered.Where(p => offered.Contains(p.Id)).ToList(), from, UpgradeTiers.Normalize(instance.Config.Upgrades, instance.Implementation));
        }

        private static bool IsAbove(string implementation, JObject profile, JObject quality) =>
            QualityTiers.QualityOf(implementation, profile) is { } gets &&
            RequestarrProfiles.Place(profile, RequestarrProfiles.IdOf(gets)) > RequestarrProfiles.Place(profile, RequestarrProfiles.IdOf(quality));

        public async Task<ServiceResult> UpgradeAsync(RequestarrUser user, Actor actor, int backendId, int itemId, int profileId)
        {
            var view = await ViewAsync(backendId, itemId);

            if (view.Message != null)
            {
                if (view.Away != null)
                {
                    await _feed.FailedAsync(Admin.AdminFeedKind.Upgrade, user.Id, (backendId, itemId), new Admin.AdminFeedNews(null, UpgradeText.FeedWhyUnread, UpgradeText.FeedAway(view.Away)));
                }

                return ServiceResult.Fail(view.Message);
            }

            // What the card offered may have changed since: only a step the setting allows now goes ahead.
            if (view.Menu.Find(profileId) is not { } option)
            {
                return ServiceResult.Fail(UpgradeText.ChoiceGone);
            }

            var target = new Target(view.Instance, itemId, view.Title, view.Menu.From, option.To);

            return option.NeedsApproval ? await AskAsync(user, actor, target, option, view.PosterUrl) : await StartAsync(target, user.Id, actor);
        }

        private async Task<ServiceResult> AskAsync(RequestarrUser user, Actor actor, Target target, UpgradeOption option, string posterUrl)
        {
            if (_asks.PendingFor(target.Instance.Id, target.ItemId) != null)
            {
                return ServiceResult.Ok(UpgradeText.AlreadyAsked(target.Title));
            }

            // Before the ask: an admin may answer it before Discord has the card.
            var card = _feed.Add(Admin.AdminFeedKind.Upgrade, user.Id, NewsOf(target, UpgradeText.FeedWaiting));
            var ask = _asks.Insert(new UpgradeAsk
            {
                BackendId = target.Instance.Id,
                ContentType = DiscordText.TypeOf(target.Instance),
                ItemId = target.ItemId,
                Title = target.Title,
                PosterUrl = posterUrl,
                FromProfileId = target.From.Id,
                FromLabel = target.From.Label,
                ToProfileId = target.To.Id,
                ToLabel = target.To.Label,
                ToTier = target.To.Tier,
                Within = option.Within,
                UserId = user.Id,
                Status = UpgradeAskStatus.Pending,
                Asked = Clock(),
                FeedCardId = card
            });

            _audit.Record(actor, AskAction, "title", Subject(ask.BackendId, ask.ItemId), $"{ask.Title} on {target.Instance.Name}: {UpgradeText.FeedWhy(target.From.Label, ask.ToLabel)}");
            await _feed.PostAsync(card);
            await PostCardAsync(ask, user.DisplayName, target.Instance.Name);
            _events.PublishEvent(new AdminQueueChangedEvent());

            return ServiceResult.Ok(UpgradeText.Asked(option));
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
            var result = await ApplyAsync(new Target(_backends.Find(ask.BackendId), ask.ItemId, ask.Title, from, to), ask.UserId, admin);

            if (!result.Success)
            {
                Decide(ask, UpgradeAskStatus.Pending, null, null);
                return result;
            }

            KeepCard(ask.BackendId, ask.ItemId, ask.FeedCardId);
            await _feed.ResultAsync(ask.FeedCardId, UpgradeText.FeedApproved(DeciderName(ask)));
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
            await _feed.ResultAsync(ask.FeedCardId, UpgradeText.FeedDenied(DeciderName(ask)));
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

        private string DeciderName(UpgradeAsk ask) => _requests.DisplayName(ask.DecidedByUserId) ?? ask.DecidedByName;

        private static Admin.AdminFeedNews NewsOf(Target target, string result) => new(target.Title, UpgradeText.FeedWhy(target.From.Label, target.To.Label), result);

        // One that needs nobody's OK. The admins see it too, and why it didn't start.
        private async Task<ServiceResult> StartAsync(Target target, int userId, Actor actor)
        {
            var result = await ApplyAsync(target, userId, actor);
            var card = await _feed.AskedAsync(Admin.AdminFeedKind.Upgrade, userId, NewsOf(target, result.Success ? UpgradeText.FeedSearching : result.Message));

            if (result.Success)
            {
                KeepCard(target.Instance.Id, target.ItemId, card);
            }

            return result;
        }

        // How the running upgrade ends goes on this card.
        private void KeepCard(int backendId, int itemId, int? card)
        {
            if (_upgrades.RunningFor(backendId, itemId) is { } upgrade)
            {
                upgrade.FeedCardId = card;
                _upgrades.SetFields(upgrade, u => u.FeedCardId);
            }
        }

        // The upgrade itself, for the member who asked.
        private async Task<ServiceResult> ApplyAsync(Target target, int userId, Actor actor)
        {
            if (target.Instance is not { Enable: true })
            {
                return ServiceResult.Fail(UpgradeText.TitleNotFound);
            }

            try
            {
                var started = await _titles.StartAsync(new UpgradeStart(target.Instance, target.ItemId, target.Title, userId, target.To.Id, target.From.Label, target.To.Label));

                if (started != UpgradeStarted.Yes)
                {
                    return ServiceResult.Fail(started == UpgradeStarted.Gone ? UpgradeText.ChoiceGone : UpgradeText.AlreadyThere(target.Title, target.To.Label));
                }
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Upgrading {0} to {1} on {2} failed", target.Title, target.To.Label, target.Instance.Name);
                return ServiceResult.Fail(UpgradeText.AppUnavailable(target.Instance.Name));
            }

            _audit.Record(actor, UpgradeAction, "title", Subject(target.Instance.Id, target.ItemId), $"{target.Title} on {target.Instance.Name}: {target.From.Label} to {target.To.Label}");

            return ServiceResult.Ok(UpgradeText.Upgrading(target.Title, target.To.Label));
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
                await _gateway.EditMessageAsync(channel, card, new InteractionReply { Content = UpgradeText.AskDecidedCard(ask, AskerName(ask), DeciderName(ask)), KeepEmbeds = true });
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Could not edit the card for upgrade ask {0}", ask.Id);
            }
        }

        public static string Subject(int backendId, int itemId) => $"{backendId}:{itemId}";

        // The title in the app an upgrade is for, and the profiles it goes from and to.
        private sealed record Target(BackendInstance Instance, int ItemId, string Title, TieredProfile From, TieredProfile To);
    }

    // A title on its connection and the steps up its card offers; Message instead when there's nothing to offer.
    public record UpgradeView(BackendInstance Instance, int ItemId, string Title, string PosterUrl, UpgradeMenu Menu, string Message)
    {
        // The app that couldn't be reached; null when that isn't why.
        public string Away { get; init; }

        public static UpgradeView Refused(string message) => new(null, 0, null, null, null, message);
    }
}
