using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Anime;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.SeriesFixes;
using Requestarr.Core.Users;

namespace Requestarr.Core.Portal
{
    // A title in a Sonarr or Radarr library with no active request here, that a removal can start on, from the header
    // search. Title: as Sonarr or Radarr has it, without the year (Label adds it), so the search finds it again.
    public record PortalLibraryTitle(int InstanceId, int ItemId, string Instance, string Title, string Label, IReadOnlyList<int> Seasons, string Poster)
    {
        // An artist: its albums with files by name (Seasons stays empty), and removed only whole from the web app.
        public string Parts { get; init; }
        public bool IsWholeOnly { get; init; }
    }

    public interface IPortalActions
    {
        Task<ServiceResult> ApproveAsync(int requestId, Actor admin);
        Task<ServiceResult> DenyAsync(int requestId, string reason, Actor admin);
        Task<ServiceResult> CancelAsync(int requestId, string reason, Actor admin);
        Task<ServiceResult> MarkAvailableAsync(int requestId, Actor admin);
        Task<ServiceResult> SearchAgainAsync(int requestId, Actor admin);
        Task<ServiceResult> RetryAsync(int requestId, Actor admin);
        Task<ServiceResult> AddSeasonsAsync(int requestId, SeasonChoice seasons, Actor admin);

        // The request's title's own settings, from its page's edit window: its series fix on, off or (null) following the
        // server's setting; a fix an admin added before fixes shipped, removed; an anime show's Dub, Sub or (null) its
        // Sonarr's default.
        Task<ServiceResult> ChooseSeriesFixAsync(int requestId, bool? on, Actor admin);
        Task<ServiceResult> RemoveSeriesFixAsync(int requestId, Actor admin);
        Task<ServiceResult> ChooseLanguageAsync(int requestId, AnimeLanguage? language, Actor admin);

        // A member's ask to switch an anime show's language, approved or denied.
        Task<ServiceResult> ApproveLanguageAskAsync(int askId, Actor admin);
        Task<ServiceResult> DenyLanguageAskAsync(int askId, Actor admin);
        Task<ServiceResult> SwitchQualityAsync(int requestId, int qualityId, Actor admin);
        Task<Music.QualityChoices> QualitiesForAsync(int requestId);
        Task<ServiceResult> ApproveQualityAskAsync(int askId, Actor admin);
        Task<ServiceResult> DenyQualityAskAsync(int askId, Actor admin);
        Task<ServiceResult> ApproveUpgradeAskAsync(int askId, Actor admin);
        Task<ServiceResult> DenyUpgradeAskAsync(int askId, Actor admin);

        // Seasons empty: the whole title. Force deletes now instead of asking the requester or holding a vote. A request
        // Sonarr and Radarr don't have (history) runs the same removal on its record: passing drops it from the lists.
        Task<ServiceResult> StartRemovalAsync(int requestId, IReadOnlyCollection<int> seasons, bool force, Actor admin);
        Task<ServiceResult> StartLibraryRemovalAsync(int instanceId, int itemId, IReadOnlyCollection<int> seasons, bool force, Actor admin);
        Task<IReadOnlyList<PortalLibraryTitle>> SearchUnrequestedAsync(string term);

        // Whether a removal deletes in Sonarr or Radarr here; when it doesn't, the web app's confirmations say so.
        bool DeletesFiles { get; }
        Task<ServiceResult> ForceRemovalAsync(int removalId, Actor admin);
        Task<ServiceResult> DropRemovalAsync(int removalId, Actor admin);
        Task<ServiceResult> DeletedByHandAsync(int removalId, Actor admin);

        Task<ServiceResult> CheckInstanceAsync(int instanceId);
        Task<ServiceResult> AnnounceOutageAsync(int instanceId, Actor admin);
    }

    // What an admin does to requests, removals and instances in the portal (docs/admin-portal.md, 5c). Each goes
    // through the same service as its Discord button, with the same rules, so Discord's messages change as if it had
    // been pressed there; Discord names the admin as "name (web app)".
    public class PortalActions : IPortalActions
    {
        private readonly IRequestService _requests;
        private readonly IRemovalService _removals;
        private readonly IBackendService _backends;
        private readonly IConnectionMonitor _monitor;
        private readonly ILanguageSwitchService _languageSwitches;
        private readonly Music.IQualitySwitchService _qualitySwitches;
        private readonly Upgrades.IUpgradeService _upgrades;
        private readonly ISeriesFixService _fixes;

        public PortalActions(IRequestService requests,
                             IRemovalService removals,
                             IBackendService backends,
                             IConnectionMonitor monitor,
                             ILanguageSwitchService languageSwitches,
                             Music.IQualitySwitchService qualitySwitches,
                             Upgrades.IUpgradeService upgrades,
                             ISeriesFixService fixes)
        {
            _requests = requests;
            _removals = removals;
            _backends = backends;
            _monitor = monitor;
            _languageSwitches = languageSwitches;
            _qualitySwitches = qualitySwitches;
            _upgrades = upgrades;
            _fixes = fixes;
        }

        public Task<ServiceResult> ApproveAsync(int requestId, Actor admin) => _requests.ApproveAsync(requestId, admin, NameOf(admin));

        public Task<ServiceResult> DenyAsync(int requestId, string reason, Actor admin) => _requests.DenyAsync(requestId, reason, admin, NameOf(admin));

        public Task<ServiceResult> CancelAsync(int requestId, string reason, Actor admin) => _requests.AdminCancelAsync(requestId, reason, admin, NameOf(admin));

        public Task<ServiceResult> MarkAvailableAsync(int requestId, Actor admin) => _requests.MarkAvailableAsync(requestId, admin, NameOf(admin));

        public Task<ServiceResult> SearchAgainAsync(int requestId, Actor admin) => _requests.SearchAgainAsync(requestId, admin);

        public bool DeletesFiles => _removals.DeletesFiles;

        public Task<ServiceResult> RetryAsync(int requestId, Actor admin) => _requests.RetrySendAsync(requestId, admin);

        // Typed seasons, so each must be one the show has to add, as Discord's picker only offers those.
        public async Task<ServiceResult> AddSeasonsAsync(int requestId, SeasonChoice seasons, Actor admin)
        {
            if (_requests.Find(requestId) is not { } request)
            {
                return ServiceResult.Fail(DiscordText.RequestNotFound);
            }

            if (await _requests.ItemForAsync(request) is not { } item)
            {
                return ServiceResult.Fail(DiscordText.TitleNotFound);
            }

            var addable = RequestCards.AddableSeasons(request, item);
            var unknown = seasons.Seasons.Except(addable).ToList();

            if (unknown.Any())
            {
                return ServiceResult.Fail($"{request.Label} has no season {string.Join(", ", unknown)} to add. It can add: {(addable.Any() ? string.Join(", ", addable) : "none")}.");
            }

            return await _requests.AddSeasonsAsync(requestId, null, true, admin, seasons);
        }

        public Task<ServiceResult> ChooseSeriesFixAsync(int requestId, bool? on, Actor admin) =>
            ForTitle(requestId, (type, id) => _fixes.ChooseAsync(type, id, on, admin));

        public Task<ServiceResult> RemoveSeriesFixAsync(int requestId, Actor admin) =>
            ForTitle(requestId, (type, id) => _fixes.RemoveAddedAsync(type, id, admin));

        public Task<ServiceResult> ChooseLanguageAsync(int requestId, AnimeLanguage? language, Actor admin) =>
            _languageSwitches.ChooseAsync(requestId, language, admin, NameOf(admin));

        private Task<ServiceResult> ForTitle(int requestId, System.Func<ContentType, int, Task<ServiceResult>> act) =>
            _requests.Find(requestId) is { ExternalId: { } id } request ? act(request.ContentType, id) : Task.FromResult(ServiceResult.Fail(DiscordText.RequestNotFound));

        public Task<ServiceResult> ApproveLanguageAskAsync(int askId, Actor admin) => _languageSwitches.ApproveAsync(askId, admin, NameOf(admin));

        public Task<ServiceResult> DenyLanguageAskAsync(int askId, Actor admin) => _languageSwitches.DenyAsync(askId, admin, NameOf(admin));

        public Task<ServiceResult> SwitchQualityAsync(int requestId, int qualityId, Actor admin) => _qualitySwitches.AdminSwitchAsync(requestId, qualityId, admin, NameOf(admin));

        public Task<Music.QualityChoices> QualitiesForAsync(int requestId) => _qualitySwitches.QualitiesForAsync(requestId);

        public Task<ServiceResult> ApproveQualityAskAsync(int askId, Actor admin) => _qualitySwitches.ApproveAsync(askId, admin, NameOf(admin));

        public Task<ServiceResult> DenyQualityAskAsync(int askId, Actor admin) => _qualitySwitches.DenyAsync(askId, admin, NameOf(admin));

        public Task<ServiceResult> ApproveUpgradeAskAsync(int askId, Actor admin) => _upgrades.ApproveAsync(askId, admin, NameOf(admin));

        public Task<ServiceResult> DenyUpgradeAskAsync(int askId, Actor admin) => _upgrades.DenyAsync(askId, admin, NameOf(admin));

        public async Task<ServiceResult> StartRemovalAsync(int requestId, IReadOnlyCollection<int> seasons, bool force, Actor admin)
        {
            if (_requests.Find(requestId) is { } request && RemovalService.IsRecordOnly(request))
            {
                return await _removals.StartRecordByAdminAsync(admin, NameOf(admin), admin.UserId, requestId, seasons ?? new List<int>(), force);
            }

            var target = await _removals.TargetForRequestAsync(requestId);

            if (target.Error != null)
            {
                return new ServiceResult(false, target.Error);
            }

            return await StartLibraryRemovalAsync(target.Value.Instance.Id, target.Value.Title.Id, seasons, force, admin);
        }

        // The web app removes an artist whole: picking albums is Discord's removal card's, by name.
        public Task<ServiceResult> StartLibraryRemovalAsync(int instanceId, int itemId, IReadOnlyCollection<int> seasons, bool force, Actor admin)
        {
            var whole = seasons == null || _backends.Find(instanceId)?.Implementation == BackendImplementations.Lidarr;
            return _removals.StartByAdminAsync(admin, NameOf(admin), admin.UserId, instanceId, itemId, whole ? new List<int>() : seasons, force);
        }

        public async Task<IReadOnlyList<PortalLibraryTitle>> SearchUnrequestedAsync(string term)
        {
            var found = await _removals.SearchLibraryAsync(term ?? string.Empty, unrequestedOnly: true);

            return found.Select(LibraryTitle).ToList();
        }

        private static PortalLibraryTitle LibraryTitle(RemovalTarget target)
        {
            var parts = target.Title.SeasonsWithFiles ?? new List<int>();

            if (target.Type != ContentType.Music)
            {
                return new PortalLibraryTitle(target.Instance.Id, target.Title.Id, target.Instance.Name, target.Title.Title, target.Label, parts, target.Title.PosterUrl);
            }

            return new PortalLibraryTitle(target.Instance.Id, target.Title.Id, target.Instance.Name, target.Title.Title, target.Label, new List<int>(), target.Title.PosterUrl)
            {
                Parts = parts.Count > 0 ? DiscordText.Capitalize(DiscordText.RemovalParts(ContentType.Music, parts, target.AlbumsOf(parts))) : null,
                IsWholeOnly = true
            };
        }

        public Task<ServiceResult> ForceRemovalAsync(int removalId, Actor admin) => _removals.ForceAsync(removalId, admin, NameOf(admin), admin.UserId);

        public Task<ServiceResult> DropRemovalAsync(int removalId, Actor admin) => _removals.DropAsync(removalId, admin, NameOf(admin), admin.UserId);

        public Task<ServiceResult> DeletedByHandAsync(int removalId, Actor admin) => _removals.DeletedByHandAsync(removalId, admin, NameOf(admin), admin.UserId);

        // Check now, as the waiting instance's card has it in Discord.
        public async Task<ServiceResult> CheckInstanceAsync(int instanceId)
        {
            if (_backends.Find(instanceId) is not { } instance)
            {
                return new ServiceResult(false, "That instance no longer exists.");
            }

            var back = await _monitor.CheckAsync(instance);
            return new ServiceResult(back, back ? DiscordText.InstanceBackNow(instance.Name) : DiscordText.StillDown(instance.Name));
        }

        // Announce to users, as the down alert's button has it. The monitor answers in words for the admin; it posted
        // the notice when it names no problem.
        public async Task<ServiceResult> AnnounceOutageAsync(int instanceId, Actor admin)
        {
            var before = _backends.Find(instanceId)?.DownAnnounceMessageId;
            var answer = await _monitor.AnnounceAsync(instanceId, NameOf(admin));

            return new ServiceResult(before == null && _backends.Find(instanceId)?.DownAnnounceMessageId != null, answer);
        }

        // How Discord's cards name the admin: "owner (web app)".
        public static string NameOf(Actor admin) => PortalText.Actor(admin.Description);
    }
}
