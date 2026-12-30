using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Common.Messaging;
using NzbDrone.Core.HealthCheck;
using NzbDrone.Core.Localization;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Backends.MediaManagers;
using Requestarr.Core.Editions;
using Requestarr.Core.Music;
using Requestarr.Core.Provisioning;
using Requestarr.Core.Users;

namespace Requestarr.Core.Backends
{
    public record BackendCheckResult(int BackendId, string Name, bool Ok, string Error, int? QualityProfileId);

    // What an instance offers a request (its quality profiles and root folders, and Lidarr's metadata profiles), or why
    // it can't be used.
    public record BackendProbe(string Error, IReadOnlyList<NamedItem> QualityProfiles, IReadOnlyList<string> RootFolders)
    {
        public IReadOnlyList<MetadataProfileInfo> MetadataProfiles { get; init; } = Array.Empty<MetadataProfileInfo>();

        public static BackendProbe Failed(string error) => new(error, Array.Empty<NamedItem>(), Array.Empty<string>());
    }

    public class BackendsCheckedEvent : IEvent
    {
    }

    public interface IBackendService
    {
        // Every instance that isn't deleted (BackendRepository keeps deleted ones for history).
        List<BackendInstance> All();
        BackendInstance Find(int id);
        BackendInstance FindByName(string name);

        // The type's instance for all other requests, else its first one turned on (its Special editions one last): where
        // titles are looked up, and whose default access new members get. Never where a request goes (ForRequest).
        BackendInstance Default(ContentType type);

        // The type's instance for all other requests (Everything) while it's turned on, or null: those requests are then
        // paused, never handed to another instance.
        BackendInstance AllOther(ContentType type);

        // Where a request goes, by what is asked for: anime to the Anime Sonarr when one is turned on, everything else
        // (and anime without one) to the type's instance for all other requests; null while that one is off or deleted.
        BackendInstance ForRequest(ContentType type, bool isAnime);

        // The type's Special editions instance while it's turned on, or null.
        BackendInstance SpecialEditions(ContentType type);

        // What a member gets for a type until an admin sets it: the default access of the type's instance for all other
        // requests (even while it's off, so a pause changes nobody's access), or off when the type has no instance on.
        AccessState DefaultAccess(ContentType type);
        void SyncFromProvisioning(BackendsProvisioning backends);
        Task<BackendCheckResult> CheckAsync(BackendInstance instance);

        // Reaches an instance that may not be saved yet: an error when it isn't the right app or version.
        Task<BackendProbe> ProbeAsync(string implementation, BackendSettings settings);
        Task CheckAllAsync();
        IReadOnlyCollection<BackendCheckResult> LastResults { get; }
        IBackendApi ApiFor(BackendInstance instance);

        // Whether a content type has an enabled instance that has ever connected. Users only see
        // types that have one; admins can grant any type ahead of time.
        bool EverConnected(ContentType type);

        // The type's instances that are down right now (lost connection).
    }

    public class BackendService : IBackendService, IHandleAsync<ProvisioningCompletedEvent>
    {
        public static readonly IReadOnlyDictionary<string, int> MinimumMajorVersion = new Dictionary<string, int>
        {
            { BackendImplementations.Sonarr, 4 },
            { BackendImplementations.Radarr, 5 },
            { BackendImplementations.Lidarr, 2 }
        };

        private readonly IBackendRepository _repository;
        private readonly IRadarrApi _radarr;
        private readonly ISonarrApi _sonarr;
        private readonly ILidarrApi _lidarr;
        private readonly IEventAggregator _eventAggregator;
        private readonly Logger _logger;
        private readonly ConcurrentDictionary<int, BackendCheckResult> _results = new();

        public BackendService(IBackendRepository repository, IRadarrApi radarr, ISonarrApi sonarr, ILidarrApi lidarr, IEventAggregator eventAggregator, Logger logger)
        {
            _repository = repository;
            _radarr = radarr;
            _sonarr = sonarr;
            _lidarr = lidarr;
            _eventAggregator = eventAggregator;
            _logger = logger;
        }

        public IReadOnlyCollection<BackendCheckResult> LastResults => _results.Values.ToList();

        public List<BackendInstance> All() => _repository.All().ToList();

        public BackendInstance Find(int id) => _repository.Find(id);

        public BackendInstance FindByName(string name) => _repository.FindByName(name);

        public BackendInstance Default(ContentType type)
        {
            var implementation = BackendImplementations.ForContentType(type);
            var candidates = _repository.All().Where(b => b.Enable && b.Implementation == implementation).OrderBy(b => b.Id).ToList();

            return candidates.FirstOrDefault(b => b.Config.Purpose == InstancePurpose.Everything)
                   ?? candidates.FirstOrDefault(b => b.Config.Purpose != InstancePurpose.SpecialEditions)
                   ?? candidates.FirstOrDefault();
        }

        public BackendInstance AllOther(ContentType type) => InUseFor(type, InstancePurpose.Everything);

        public BackendInstance ForRequest(ContentType type, bool isAnime) =>
            type == ContentType.Tv && isAnime ? InUseFor(type, InstancePurpose.Anime) ?? AllOther(type) : AllOther(type);

        public BackendInstance SpecialEditions(ContentType type) => InUseFor(type, InstancePurpose.SpecialEditions);

        // The type's instance turned on for a purpose, or null.
        private BackendInstance InUseFor(ContentType type, InstancePurpose purpose)
        {
            var implementation = BackendImplementations.ForContentType(type);

            return _repository.All().Where(b => b.Enable && b.Implementation == implementation && b.Config.Purpose == purpose).MinBy(b => b.Id);
        }

        public AccessState DefaultAccess(ContentType type)
        {
            if (Default(type) is not { } inUse)
            {
                return AccessState.Off;
            }

            var implementation = BackendImplementations.ForContentType(type);
            var allOther = _repository.All().Where(b => b.Implementation == implementation && b.Config.Purpose == InstancePurpose.Everything).MinBy(b => b.Id);

            return (allOther ?? inUse).Config.DefaultAccess;
        }

        public IBackendApi ApiFor(BackendInstance instance) => instance.Implementation switch
        {
            BackendImplementations.Radarr => _radarr,
            BackendImplementations.Sonarr => _sonarr,
            BackendImplementations.Lidarr => _lidarr,
            _ => null
        };

        // The provisioning file is the source of truth for backends: listed instances are
        // created or updated by name; instances no longer listed are disabled (kept for history).
        public void SyncFromProvisioning(BackendsProvisioning backends)
        {
            var listed = new List<(string Implementation, BackendInstanceProvisioning Instance, InstancePurpose Purpose)>();
            listed.AddRange(WithPurposes(BackendImplementations.Sonarr, backends?.Sonarr));
            listed.AddRange(WithPurposes(BackendImplementations.Radarr, backends?.Radarr));
            listed.AddRange(WithPurposes(BackendImplementations.Lidarr, backends?.Lidarr));

            var existing = _repository.All().ToList();

            foreach (var (implementation, entry, purpose) in listed)
            {
                var instance = existing.FirstOrDefault(b => string.Equals(b.Name, entry.Name, StringComparison.OrdinalIgnoreCase)) ??
                               new BackendInstance { Name = entry.Name, Added = DateTime.UtcNow };

                instance.Implementation = implementation;
                instance.Enable = entry.Enabled;
                instance.Settings = new BackendSettings
                {
                    Url = entry.Url,
                    BrowserUrl = string.IsNullOrWhiteSpace(entry.BrowserUrl) ? null : entry.BrowserUrl.Trim(),
                    ApiKey = entry.ApiKey,
                    QualityProfile = entry.QualityProfile,
                    RootFolder = entry.RootFolder,
                    SeriesType = entry.SeriesType,
                    MetadataProfile = string.IsNullOrWhiteSpace(entry.MetadataProfile) ? null : entry.MetadataProfile.Trim(),
                    Purpose = purpose,
                    PollingOnly = entry.PollingOnly,
                    ApplySeriesFixes = implementation == BackendImplementations.Lidarr ? SeriesFixDefaults.Global : SeriesFixDefaults.Key(entry.ApplySeriesFixes),
                    DefaultVersion = EditionList.DefaultFor(implementation, entry.DefaultVersion).Key,
                    ExtendedEpisodes = ExtendedEpisodes.Key(implementation == BackendImplementations.Sonarr ? entry.ExtendedEpisodes : null),
                    DefaultAccess = Discord.Handlers.HandlerSupport.ParseLevel(entry.DefaultAccess?.Trim()) ?? AccessState.AutoApprove,
                    AnimeEnabled = entry.Anime?.Enabled ?? true,
                    AnimeLanguage = Anime.AnimeDefaults.LanguageKey(Anime.AnimeDefaults.ParseLanguage(entry.Anime?.Language ?? entry.Anime?.Priority)),
                    DubRequired = entry.Anime?.Dub?.Required,
                    DubIgnored = entry.Anime?.Dub?.Ignored,
                    SubRequired = entry.Anime?.Sub?.Required,
                    SubIgnored = entry.Anime?.Sub?.Ignored
                };

                _repository.Upsert(instance);
            }

            foreach (var stale in existing.Where(b => !listed.Any(l => string.Equals(l.Instance.Name, b.Name, StringComparison.OrdinalIgnoreCase)) && b.Enable))
            {
                stale.Enable = false;
                _repository.Update(stale);
                _logger.Info("Backend '{0}' is no longer in the provisioning file; disabled", stale.Name);
            }
        }

        public void HandleAsync(ProvisioningCompletedEvent message)
        {
            CheckAllAsync().GetAwaiter().GetResult();
        }

        public async Task CheckAllAsync()
        {
            _results.Clear();

            foreach (var instance in _repository.All().Where(b => b.Enable && ApiFor(b) != null))
            {
                await CheckAsync(instance);
            }

            _eventAggregator.PublishEvent(new BackendsCheckedEvent());
        }

        // Connection, version, quality profile, root folder, and (Lidarr) metadata profile.
        public async Task<BackendCheckResult> CheckAsync(BackendInstance instance)
        {
            BackendCheckResult result;

            try
            {
                var probe = await ProbeAsync(instance.Implementation, instance.Config);
                var profile = ResolveProfile(probe.QualityProfiles, instance.Config.QualityProfile);
                var root = instance.Config.RootFolder ?? (probe.RootFolders.Count > 0 ? probe.RootFolders[0] : null);

                if (probe.Error != null)
                {
                    result = Fail(instance, probe.Error);
                }
                else if (profile == null)
                {
                    result = Fail(instance, $"quality profile '{instance.Config.QualityProfile}' not found (available: {string.Join(", ", probe.QualityProfiles.Select(p => p.Name))})");
                }
                else if (root == null || !probe.RootFolders.Any(r => SamePath(r, root)))
                {
                    result = Fail(instance, $"root folder '{root}' not found (available: {string.Join(", ", probe.RootFolders)})");
                }
                else if (instance.Implementation == BackendImplementations.Lidarr && ResolveMetadataProfile(probe.MetadataProfiles, instance.Config.MetadataProfile) == null)
                {
                    result = Fail(instance, $"metadata profile '{instance.Config.MetadataProfile}' not found (available: {string.Join(", ", probe.MetadataProfiles.Select(p => p.Name))})");
                }
                else
                {
                    result = new BackendCheckResult(instance.Id, instance.Name, true, null, profile.Id);
                }
            }
            catch (Exception ex)
            {
                result = Fail(instance, ex.Message);
            }

            if (!result.Ok)
            {
                _logger.Warn("Backend '{0}' check failed: {1}", instance.Name, result.Error);
            }
            else if (!instance.FirstConnected.HasValue)
            {
                instance.FirstConnected = DateTime.UtcNow;
                _repository.SetFields(instance, i => i.FirstConnected);
            }

            _results[instance.Id] = result;
            return result;
        }

        public async Task<BackendProbe> ProbeAsync(string implementation, BackendSettings settings)
        {
            var api = ApiFor(new BackendInstance { Implementation = implementation });
            var status = await api.GetStatusAsync(settings);
            var minimum = MinimumMajorVersion[implementation];

            if (!string.Equals(status.AppName, implementation, StringComparison.OrdinalIgnoreCase))
            {
                return BackendProbe.Failed($"{settings.Url} is {status.AppName}, not {implementation}");
            }

            if (status.Version.Major < minimum)
            {
                return BackendProbe.Failed($"{implementation} {status.Version} is not supported; version {minimum} or later is required");
            }

            // A temporary /upgrade profile is gone again soon, so it's no choice for new titles.
            var profiles = (await api.GetQualityProfilesAsync(settings)).Where(p => !Upgrades.RequestarrProfiles.IsTemporary(p.Name)).ToList();

            return new BackendProbe(null, profiles, await api.GetRootFoldersAsync(settings))
            {
                MetadataProfiles = implementation == BackendImplementations.Lidarr ? await _lidarr.GetMetadataProfilesAsync(settings) : Array.Empty<MetadataProfileInfo>()
            };
        }

        public bool EverConnected(ContentType type)
        {
            var implementation = BackendImplementations.ForContentType(type);
            return implementation != null && All().Any(b => b.Enable && b.Implementation == implementation && b.FirstConnected.HasValue);
        }

        // One type's entries with what each is for, keeping each purpose to one instance: a later entry claiming a taken
        // purpose (or one its app has no use for) is for nothing, and with none for everything the first one for nothing takes it.
        private IEnumerable<(string Implementation, BackendInstanceProvisioning Instance, InstancePurpose Purpose)> WithPurposes(string implementation, List<BackendInstanceProvisioning> entries)
        {
            var listed = entries ?? new List<BackendInstanceProvisioning>();
            var purposes = listed.Select(ProvisionedPurpose).ToList();
            var taken = new HashSet<InstancePurpose>();

            for (var i = 0; i < purposes.Count; i++)
            {
                if (purposes[i] != InstancePurpose.Nothing && (!HasUseFor(implementation, purposes[i]) || !taken.Add(purposes[i])))
                {
                    _logger.Warn("Provisioning: {0} '{1}' is for nothing: {2} is taken by an earlier one or isn't for {0}", implementation, listed[i].Name, purposes[i]);
                    purposes[i] = InstancePurpose.Nothing;
                }
            }

            var spare = purposes.IndexOf(InstancePurpose.Nothing);

            if (!taken.Contains(InstancePurpose.Everything) && spare >= 0)
            {
                purposes[spare] = InstancePurpose.Everything;
            }

            return listed.Select((entry, i) => (implementation, entry, purposes[i]));
        }

        private static bool HasUseFor(string implementation, InstancePurpose purpose) => purpose switch
        {
            InstancePurpose.Anime => implementation == BackendImplementations.Sonarr,
            InstancePurpose.SpecialEditions => implementation != BackendImplementations.Lidarr,
            _ => true
        };

        // A provisioning file's purpose: everything | anime | specialEditions | nothing. Files written before purposes said
        // Default instead, which still reads as Everything.
        private static InstancePurpose ProvisionedPurpose(BackendInstanceProvisioning entry)
        {
            if (Enum.TryParse<InstancePurpose>(entry.Purpose?.Trim(), true, out var purpose))
            {
                return purpose;
            }

            return entry.Default ? InstancePurpose.Everything : InstancePurpose.Nothing;
        }

        public static NamedItem ResolveProfile(IReadOnlyList<NamedItem> profiles, string wanted)
        {
            if (string.IsNullOrWhiteSpace(wanted))
            {
                return profiles.Count > 0 ? profiles[0] : null;
            }

            return profiles.FirstOrDefault(p => string.Equals(p.Name, wanted, StringComparison.OrdinalIgnoreCase)) ??
                   (int.TryParse(wanted, out var id) ? profiles.FirstOrDefault(p => p.Id == id) : null);
        }

        // A Lidarr's metadata profile, by name or ID; one not chosen is Lidarr's Standard profile, else its first.
        public static MetadataProfileInfo ResolveMetadataProfile(IReadOnlyList<MetadataProfileInfo> profiles, string wanted)
        {
            if (string.IsNullOrWhiteSpace(wanted))
            {
                return profiles.FirstOrDefault(p => string.Equals(p.Name, ReleaseKinds.StandardProfile, StringComparison.OrdinalIgnoreCase)) ?? (profiles.Count > 0 ? profiles[0] : null);
            }

            return profiles.FirstOrDefault(p => string.Equals(p.Name, wanted, StringComparison.OrdinalIgnoreCase)) ??
                   (int.TryParse(wanted, out var id) ? profiles.FirstOrDefault(p => p.Id == id) : null);
        }

        private static bool SamePath(string a, string b) => string.Equals(a.TrimEnd('/', '\\'), b.TrimEnd('/', '\\'), StringComparison.OrdinalIgnoreCase);

        private static BackendCheckResult Fail(BackendInstance instance, string error) => new(instance.Id, instance.Name, false, error, null);
    }

    [CheckOn(typeof(BackendsCheckedEvent))]
    public class BackendHealthCheck : HealthCheckBase
    {
        private readonly IBackendService _backends;

        public BackendHealthCheck(IBackendService backends, ILocalizationService localizationService)
            : base(localizationService)
        {
            _backends = backends;
        }

        public override HealthCheck Check()
        {
            var failed = _backends.LastResults.Where(r => !r.Ok).ToList();

            if (!failed.Any())
            {
                return new HealthCheck(GetType());
            }

            var message = string.Join("; ", failed.Select(f => $"{f.Name}: {f.Error}"));

            return new HealthCheck(GetType(), HealthCheckResult.Error, HealthCheckReason.BackendUnavailable, $"Backend check failed. {message}", HealthCheck.Troubleshooting);
        }
    }
}
