using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Configuration;
using Requestarr.Core.Audit;
using Requestarr.Core.Availability;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord;
using Requestarr.Core.Provisioning;
using Requestarr.Core.Requests;
using Requestarr.Core.Upgrades;

namespace Requestarr.Core.Settings
{
    // What deleting an instance would do, for its confirm: the requests still waiting on it, whether it takes its type's
    // other requests (they stop until an admin gives that to another), and whether it's the type's only instance.
    public record InstanceDeletionPreview(string Name, string Implementation, int OpenRequests, bool TakesAllOther, bool IsLast);

    // LeftThere: what the admin must undo in it by hand, because it couldn't be reached (Requestarr's Connect entry, titles
    // on its upgrade profiles), or null.
    public record InstanceDeleteResult(bool Deleted, string Problem, string LeftThere, int OpenRequests);

    public interface IInstanceDeletion
    {
        InstanceDeletionPreview Preview(int id);
        Task<InstanceDeleteResult> DeleteAsync(int id, Actor actor);
    }

    // Deletes a Sonarr or Radarr, as Sonarr deletes a provider, but keeps its history: its row stays as deleted (gone
    // from every list and picker), and every request that went to it still shows where it went. Requestarr's Connect
    // entry in it is removed when it can be reached, and titles waiting on an /upgrade go back to their own quality
    // profiles; Requestarr's anime tags and fix profiles stay on the series that use them. Requests still waiting on it
    // are marked as needing a new home, so the admin queue lists them.
    public class InstanceDeletion : IInstanceDeletion
    {
        public const string DeleteAction = "instance.delete";

        private readonly IBackendService _backends;
        private readonly IBackendRepository _repository;
        private readonly IRequestRepository _requests;
        private readonly IProvisioningService _provisioning;
        private readonly IConfigFileProvider _configFile;
        private readonly ITitleUpgradeService _upgrades;
        private readonly IEpisodeFlagService _replacements;
        private readonly IAuditService _audit;
        private readonly Logger _logger;

        public InstanceDeletion(IBackendService backends,
                                IBackendRepository repository,
                                IRequestRepository requests,
                                IProvisioningService provisioning,
                                IConfigFileProvider configFile,
                                ITitleUpgradeService upgrades,
                                IEpisodeFlagService replacements,
                                IAuditService audit,
                                Logger logger)
        {
            _backends = backends;
            _repository = repository;
            _requests = requests;
            _provisioning = provisioning;
            _configFile = configFile;
            _upgrades = upgrades;
            _replacements = replacements;
            _audit = audit;
            _logger = logger;
        }

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        public InstanceDeletionPreview Preview(int id)
        {
            var instance = _repository.Find(id);

            if (instance == null || instance.IsDeleted)
            {
                return null;
            }

            var takesAllOther = _backends.AllOther(DiscordText.TypeOf(instance))?.Id == instance.Id;

            return new InstanceDeletionPreview(instance.Name, instance.Implementation, OpenRequests(instance).Count, takesAllOther, !Others(instance).Any());
        }

        public async Task<InstanceDeleteResult> DeleteAsync(int id, Actor actor)
        {
            var instance = _repository.Find(id);

            if (Problem(instance) is { } problem)
            {
                return new InstanceDeleteResult(false, problem, null, 0);
            }

            var titles = await _upgrades.EndAllAsync(instance);
            await _replacements.EndAllAsync(instance);
            var webhook = await RemoveWebhookAsync(instance);
            var leftThere = string.Join(" ", new[] { TitlesLeft(instance, titles), webhook }.Where(p => p != null));
            var open = OpenRequests(instance);

            foreach (var request in open)
            {
                request.Status = RequestStatus.Failed;
                request.DecisionReason = NeedsNewHome;
                _requests.Update(request);
            }

            var described = Described(instance, open.Count);
            instance.Name = DeletedName(instance);
            instance.Deleted = Clock();
            instance.Enable = false;
            instance.Config.Purpose = InstancePurpose.Nothing;
            instance.DownSince = null;
            _repository.Update(instance);

            _audit.Record(actor, DeleteAction, "instance", instance.Id.ToString(), described);
            await _backends.CheckAllAsync();

            return new InstanceDeleteResult(true, null, leftThere.Length > 0 ? leftThere : null, open.Count);
        }

        // On the member's own request message too, so it names no server.
        public const string NeedsNewHome = "Needs a new home: where it was sent was deleted. Retry sends it where it belongs now.";

        // "Sonarr (deleted)", or "Sonarr (deleted 2)" when an earlier deleted Sonarr has that name already.
        private string DeletedName(BackendInstance instance)
        {
            var taken = _repository.Known().Select(b => b.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var name = $"{instance.Name} (deleted)";

            for (var n = 2; taken.Contains(name); n++)
            {
                name = $"{instance.Name} (deleted {n})";
            }

            return name;
        }

        private string Problem(BackendInstance instance)
        {
            if (_provisioning.UsesFile)
            {
                return AppSettingsService.ProvisionedProblem;
            }

            return instance == null || instance.IsDeleted ? "That instance no longer exists." : null;
        }

        private static string TitlesLeft(BackendInstance instance, IReadOnlyList<string> titles) => titles.Count == 0
            ? null
            : $"Give these another quality profile in {instance.Name} yourself, they're still on Requestarr's upgrade profiles: {string.Join(", ", titles)}.";

        private async Task<string> RemoveWebhookAsync(BackendInstance instance)
        {
            try
            {
                await _backends.ApiFor(instance).RemoveWebhookAsync(instance.Config, WebhookTokens.For(_configFile.ApiKey, instance.Id));
                return null;
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Couldn't remove Requestarr's webhook from {0}", instance.Name);
                return $"Requestarr couldn't reach {instance.Name} to remove its Connect entry there, so remove \"Requestarr\" under {instance.Implementation}'s Settings, then Connect, yourself.";
            }
        }

        // Requests not finished yet: waiting for approval, or sent and not there yet.
        private List<Request> OpenRequests(BackendInstance instance) =>
            _requests.WithStatus(RequestStatus.Pending).Concat(_requests.WithStatus(RequestStatus.Approved)).Where(r => r.BackendId == instance.Id).ToList();

        // The type's other instances that aren't deleted.
        private IEnumerable<BackendInstance> Others(BackendInstance instance) =>
            _repository.All().Where(o => o.Id != instance.Id && o.Implementation == instance.Implementation);

        private static string Described(BackendInstance instance, int open)
        {
            var parts = new List<string> { $"{instance.Name}: deleted" };

            if (open > 0)
            {
                parts.Add($"{open} open request{(open == 1 ? string.Empty : "s")} need a new home");
            }

            return string.Join("; ", parts);
        }
    }
}
