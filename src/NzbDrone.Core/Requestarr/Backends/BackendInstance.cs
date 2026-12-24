using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using NzbDrone.Core.Annotations;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.ThingiProvider;
using NzbDrone.Core.Validation;
using Requestarr.Core.Anime;
using Requestarr.Core.Backends.MediaManagers;
using Requestarr.Core.Editions;
using Requestarr.Core.Upgrades;
using Requestarr.Core.Users;

namespace Requestarr.Core.Backends
{
    public static class BackendImplementations
    {
        public const string Sonarr = "Sonarr";
        public const string Radarr = "Radarr";
        public const string Lidarr = "Lidarr";

        public static string ForContentType(ContentType type) => type switch
        {
            ContentType.Movie => Radarr,
            ContentType.Tv => Sonarr,
            ContentType.Music => Lidarr,
            _ => null
        };
    }

    // What a Sonarr, Radarr or Lidarr is for: a request goes to the instance whose purpose matches what is asked for
    // (BackendService.ForRequest), never by member. Everything ("All other shows", "All other movies"; stored under its
    // first name): whatever no other purpose claims, one per type, and while none has it those requests are paused.
    // Anime: Sonarr only, anime shows. Nothing: an extra instance no new request goes to. SpecialEditions: Sonarr and Radarr,
    // the cuts kept apart from the standard ones (Editions).
    public enum InstancePurpose
    {
        [FieldOption("All other", Hint = "")]
        Everything = 0,

        [FieldOption("Anime", Hint = "")]
        Anime = 1,

        [FieldOption("Nothing yet", Hint = "")]
        Nothing = 2,

        [FieldOption("Special editions", Hint = "")]
        SpecialEditions = 3
    }

    // One configured Sonarr / Radarr / Lidarr instance (row in Backends), any number per type: a Servarr provider
    // (MediaManagers), as Prowlarr's applications are, its settings a BackendSettings.
    public class BackendInstance : ProviderDefinition
    {
        public BackendInstance()
        {
            Enable = true;
            Settings = new BackendSettings();
        }

        // Its settings, typed: the provider's Settings is always a BackendSettings.
        public BackendSettings Config => (BackendSettings)Settings;

        public DateTime Added { get; set; }

        // Connection state. Never connected (FirstConnected empty): users don't see its content type.
        // Lost (DownSince set): users still see the type; its requests say they're paused.
        public DateTime? FirstConnected { get; set; }
        public DateTime? DownSince { get; set; }
        public string DownAlertMessageId { get; set; }

        // This outage: the alert got its "Announce to users" button; the announcement, if an admin pressed it.
        public bool DownAnnounceOffered { get; set; }
        public string DownAnnounceMessageId { get; set; }

        public bool EverConnected => FirstConnected.HasValue;

        // Deleted by an admin: gone from every list and picker, kept so its requests still show where they went. Its name
        // says so ("Sonarr (deleted)"), which frees the old name for a new instance.
        public DateTime? Deleted { get; set; }

        public bool IsDeleted => Deleted.HasValue;
    }

    // A Sonarr, Radarr or Lidarr connection's settings, as Servarr provider settings: each field's label and help are its
    // translations (Backend and the field's name), shown by Servarr's provider forms from the schema. The choices of
    // profile, root folder, series type and default anime language come from the media manager itself (its provider actions).
    public class BackendSettings : IProviderConfig
    {
        [FieldDefinition(0, Label = "BackendUrl", HelpText = "BackendUrlHelpText", Type = FieldType.Url)]
        public string Url { get; set; }

        // Where the admin opens it themselves (a domain behind a proxy, say), for the links on requests; empty when it's
        // the same as Url.
        [FieldDefinition(1, Label = "BackendBrowserUrl", HelpText = "BackendBrowserUrlHelpText", Type = FieldType.Url, Advanced = true)]
        public string BrowserUrl { get; set; }

        [FieldDefinition(2, Label = "BackendApiKey", HelpText = "BackendApiKeyHelpText", Privacy = PrivacyLevel.ApiKey)]
        public string ApiKey { get; set; }

        [FieldDefinition(3, Label = "BackendQualityProfile", HelpText = "BackendQualityProfileHelpText", Type = FieldType.Select, SelectOptionsProviderAction = MediaManagerActions.QualityProfiles)]
        public string QualityProfile { get; set; }

        [FieldDefinition(4, Label = "BackendRootFolder", HelpText = "BackendRootFolderHelpText", Type = FieldType.Select, SelectOptionsProviderAction = MediaManagerActions.RootFolders)]
        public string RootFolder { get; set; }

        // Sonarr only. Standard unless the admin chooses otherwise; an instance saved without one reads as Standard.
        [FieldDefinition(5, Label = "BackendSeriesType", HelpText = "BackendSeriesTypeHelpText", Type = FieldType.Select, SelectOptionsProviderAction = MediaManagerActions.SeriesTypes, Section = MediaManagerActions.SonarrSection, Advanced = true)]
        public string SeriesType
        {
            get => _seriesType ?? StandardSeries;
            set => _seriesType = value;
        }

        public const string StandardSeries = "standard";

        private string _seriesType;

        // What it's for (InstancePurpose), Everything unless set: with one instance of a type, it takes all its requests.
        public InstancePurpose Purpose { get; set; } = InstancePurpose.Everything;

        // The purpose as Servarr's provider form picks it: by number. It isn't saved, so the stored settings keep it by name.
        [FieldDefinition(6, Label = "BackendPurpose", HelpText = "BackendPurposeHelpText", Type = FieldType.Select, SelectOptions = typeof(InstancePurpose))]
        [JsonIgnore]
        public int PurposeChoice
        {
            get => (int)Purpose;
            set => Purpose = (InstancePurpose)value;
        }

        // Kept from before Requestarr chose for itself: Sonarr and Radarr report downloads right away once their own
        // Connect test reaches Requestarr, and on the timer otherwise (AvailabilityService). A provisioning file may still
        // set it (dev and QA).
        [FieldDefinition(7, Label = "BackendPollingOnly", Type = FieldType.Checkbox, Hidden = HiddenType.Hidden)]
        public bool PollingOnly { get; set; }

        // What a new member gets for this instance's type until an admin changes it. An instance saved before this
        // setting existed reads as Needs approval, what every new member got then; a new one starts on Approved
        // automatically (MediaManagerBase.DefaultDefinitions).
        public AccessState DefaultAccess { get; set; } = AccessState.NeedsApproval;

        // The default access as Servarr's provider form picks it: by number, as all of Servarr's choices are. It isn't
        // saved, so the stored settings keep the access by name.
        [FieldDefinition(8, Label = "BackendDefaultAccess", HelpText = "BackendDefaultAccessHelpText", Type = FieldType.Select, SelectOptions = typeof(AccessState))]
        [JsonIgnore]
        public int DefaultAccessChoice
        {
            get => (int)DefaultAccess;
            set => DefaultAccess = (AccessState)value;
        }

        // Sonarr only: anime sub/dub (see AnimeDefaults). On unless the instance opts out.
        [FieldDefinition(9, Label = "BackendAnimeEnabled", HelpText = "BackendAnimeEnabledHelpText", Type = FieldType.Checkbox, Section = MediaManagerActions.AnimeSection)]
        public bool AnimeEnabled { get; set; } = true;

        // The language a new anime request gets here (AnimeDefaults.DubKey or SubKey), beside Series type. Dub is first in
        // the list and what a new instance starts on.
        [FieldDefinition(10, Label = "BackendAnimeLanguage", HelpText = "BackendAnimeLanguageHelpText", Type = FieldType.Select, SelectOptionsProviderAction = MediaManagerActions.AnimeLanguages, Section = MediaManagerActions.SonarrSection)]
        public string AnimeLanguage { get; set; } = AnimeDefaults.DubKey;

        [FieldDefinition(11, Label = "BackendDubRequired", HelpText = "BackendDubRequiredHelpText", Type = FieldType.Tag, Section = MediaManagerActions.AnimeSection, Advanced = true)]
        public IEnumerable<string> DubRequired { get; set; }

        [FieldDefinition(12, Label = "BackendDubIgnored", HelpText = "BackendDubIgnoredHelpText", Type = FieldType.Tag, Section = MediaManagerActions.AnimeSection, Advanced = true)]
        public IEnumerable<string> DubIgnored { get; set; }

        [FieldDefinition(13, Label = "BackendSubRequired", HelpText = "BackendSubRequiredHelpText", Type = FieldType.Tag, Section = MediaManagerActions.AnimeSection, Advanced = true)]
        public IEnumerable<string> SubRequired { get; set; }

        [FieldDefinition(14, Label = "BackendSubIgnored", HelpText = "BackendSubIgnoredHelpText", Type = FieldType.Tag, Section = MediaManagerActions.AnimeSection, Advanced = true)]
        public IEnumerable<string> SubIgnored { get; set; }

        // Lidarr only: the metadata profile new artists get, by name. Its release kinds are the server's default: members
        // get those without approval (ReleaseKinds). Empty: Lidarr's Standard profile, else its first.
        [FieldDefinition(15, Label = "BackendMetadataProfile", HelpText = "BackendMetadataProfileHelpText", Type = FieldType.Select, SelectOptionsProviderAction = MediaManagerActions.MetadataProfiles, Section = MediaManagerActions.LidarrSection)]
        public string MetadataProfile { get; set; }

        // Sonarr and Radarr: whether titles with a series fix get it here (SeriesFixDefaults): the Series Fixes page's
        // Auto Apply ("global", what every connection starts on, so nothing changes on upgrade), or on or off for
        // this connection. A title's own choice overrides it.
        [FieldDefinition(16, Label = "BackendApplySeriesFixes", Type = FieldType.Select, SelectOptionsProviderAction = MediaManagerActions.SeriesFixChoices, Section = MediaManagerActions.SeriesFixSection)]
        public string ApplySeriesFixes { get; set; } = SeriesFixDefaults.Global;

        // What a member's /upgrade may do here, one rule per tier (UpgradeTiers): moving a title up into the tier, and
        // better copies within it. A tier with no rule saved (a connection saved before the setting existed) has its
        // default.
        public List<UpgradeRule> Upgrades { get; set; } = new();

        // The Upgrades rows as Servarr's provider form edits them, two fields a tier (the moving-up choice by number, as
        // all of Servarr's choices are, and the better-copies toggle). They aren't saved: the stored settings keep the rules.
        [FieldDefinition(17, Label = "BackendUpgradeTo", Type = FieldType.Select, SelectOptions = typeof(UpgradeMode), Section = MediaManagerActions.VideoUpgradesSection)]
        [JsonIgnore]
        public int UpgradeTo480p
        {
            get => (int)UpgradeTiers.Rule(Upgrades, UpgradeTiers.Sd).MoveUp;
            set => OwnUpgradeRule(UpgradeTiers.Sd).MoveUp = (UpgradeMode)value;
        }

        [FieldDefinition(18, Label = "BackendUpgradeWithin", Type = FieldType.Checkbox, Section = MediaManagerActions.VideoUpgradesSection)]
        [JsonIgnore]
        public bool UpgradeWithin480p
        {
            get => UpgradeTiers.Rule(Upgrades, UpgradeTiers.Sd).Within;
            set => OwnUpgradeRule(UpgradeTiers.Sd).Within = value;
        }

        [FieldDefinition(19, Label = "BackendUpgradeTo", Type = FieldType.Select, SelectOptions = typeof(UpgradeMode), Section = MediaManagerActions.VideoUpgradesSection)]
        [JsonIgnore]
        public int UpgradeTo720p
        {
            get => (int)UpgradeTiers.Rule(Upgrades, UpgradeTiers.Hd720).MoveUp;
            set => OwnUpgradeRule(UpgradeTiers.Hd720).MoveUp = (UpgradeMode)value;
        }

        [FieldDefinition(20, Label = "BackendUpgradeWithin", Type = FieldType.Checkbox, Section = MediaManagerActions.VideoUpgradesSection)]
        [JsonIgnore]
        public bool UpgradeWithin720p
        {
            get => UpgradeTiers.Rule(Upgrades, UpgradeTiers.Hd720).Within;
            set => OwnUpgradeRule(UpgradeTiers.Hd720).Within = value;
        }

        [FieldDefinition(21, Label = "BackendUpgradeTo", Type = FieldType.Select, SelectOptions = typeof(UpgradeMode), Section = MediaManagerActions.VideoUpgradesSection)]
        [JsonIgnore]
        public int UpgradeTo1080p
        {
            get => (int)UpgradeTiers.Rule(Upgrades, UpgradeTiers.Hd1080).MoveUp;
            set => OwnUpgradeRule(UpgradeTiers.Hd1080).MoveUp = (UpgradeMode)value;
        }

        [FieldDefinition(22, Label = "BackendUpgradeWithin", Type = FieldType.Checkbox, Section = MediaManagerActions.VideoUpgradesSection)]
        [JsonIgnore]
        public bool UpgradeWithin1080p
        {
            get => UpgradeTiers.Rule(Upgrades, UpgradeTiers.Hd1080).Within;
            set => OwnUpgradeRule(UpgradeTiers.Hd1080).Within = value;
        }

        [FieldDefinition(23, Label = "BackendUpgradeTo", Type = FieldType.Select, SelectOptions = typeof(UpgradeMode), Section = MediaManagerActions.VideoUpgradesSection)]
        [JsonIgnore]
        public int UpgradeTo2160p
        {
            get => (int)UpgradeTiers.Rule(Upgrades, UpgradeTiers.Uhd).MoveUp;
            set => OwnUpgradeRule(UpgradeTiers.Uhd).MoveUp = (UpgradeMode)value;
        }

        [FieldDefinition(24, Label = "BackendUpgradeWithin", Type = FieldType.Checkbox, Section = MediaManagerActions.VideoUpgradesSection)]
        [JsonIgnore]
        public bool UpgradeWithin2160p
        {
            get => UpgradeTiers.Rule(Upgrades, UpgradeTiers.Uhd).Within;
            set => OwnUpgradeRule(UpgradeTiers.Uhd).Within = value;
        }

        [FieldDefinition(25, Label = "BackendUpgradeTo", Type = FieldType.Select, SelectOptions = typeof(UpgradeMode), Section = MediaManagerActions.MusicUpgradesSection)]
        [JsonIgnore]
        public int UpgradeToLossy
        {
            get => (int)UpgradeTiers.Rule(Upgrades, UpgradeTiers.Lossy).MoveUp;
            set => OwnUpgradeRule(UpgradeTiers.Lossy).MoveUp = (UpgradeMode)value;
        }

        [FieldDefinition(26, Label = "BackendUpgradeWithin", Type = FieldType.Checkbox, Section = MediaManagerActions.MusicUpgradesSection)]
        [JsonIgnore]
        public bool UpgradeWithinLossy
        {
            get => UpgradeTiers.Rule(Upgrades, UpgradeTiers.Lossy).Within;
            set => OwnUpgradeRule(UpgradeTiers.Lossy).Within = value;
        }

        [FieldDefinition(27, Label = "BackendUpgradeTo", Type = FieldType.Select, SelectOptions = typeof(UpgradeMode), Section = MediaManagerActions.MusicUpgradesSection)]
        [JsonIgnore]
        public int UpgradeToLossless
        {
            get => (int)UpgradeTiers.Rule(Upgrades, UpgradeTiers.Lossless).MoveUp;
            set => OwnUpgradeRule(UpgradeTiers.Lossless).MoveUp = (UpgradeMode)value;
        }

        [FieldDefinition(28, Label = "BackendUpgradeWithin", Type = FieldType.Checkbox, Section = MediaManagerActions.MusicUpgradesSection)]
        [JsonIgnore]
        public bool UpgradeWithinLossless
        {
            get => UpgradeTiers.Rule(Upgrades, UpgradeTiers.Lossless).Within;
            set => OwnUpgradeRule(UpgradeTiers.Lossless).Within = value;
        }

        // How many days a member's /upgrade waits for a better copy before the title goes back to its own quality profile.
        [FieldDefinition(29, Label = "BackendUpgradeGiveUpDays", Type = FieldType.Number, Section = MediaManagerActions.UpgradesSection)]
        public int UpgradeGiveUpDays { get; set; } = UpgradeTiers.DefaultGiveUpDays;

        // Sonarr and Radarr: the cut a request gets when nobody picks one (EditionList). Preferred, not required: a title
        // without it still arrives as its standard cut.
        [FieldDefinition(30, Label = "BackendDefaultVersion", Type = FieldType.Select, SelectOptionsProviderAction = MediaManagerActions.Versions, Section = MediaManagerActions.VersionSection)]
        public string DefaultVersion { get; set; } = EditionList.StandardKey;

        // Sonarr only: where a show's extended episodes go (ExtendedEpisodes).
        [FieldDefinition(31, Label = "BackendExtendedEpisodes", Type = FieldType.Select, SelectOptionsProviderAction = MediaManagerActions.ExtendedEpisodeChoices, Section = MediaManagerActions.ExtendedEpisodesSection)]
        public string ExtendedEpisodes { get; set; } = Editions.ExtendedEpisodes.Replace;

        private UpgradeRule OwnUpgradeRule(string tier)
        {
            Upgrades ??= new List<UpgradeRule>();
            var rule = Upgrades.FirstOrDefault(r => r.Tier == tier);

            if (rule == null)
            {
                rule = UpgradeTiers.Default(tier);
                Upgrades.Add(rule);
            }

            return rule;
        }

        // Checked when it's saved, with its connection tested (InstanceSettingsService), as the settings pages did.
        public NzbDroneValidationResult Validate() => new();
    }

    // All: every instance that isn't deleted, so a deleted one is gone from every list and picker. Known: deleted ones
    // too, for history (where each request went). Find and Get by ID find deleted ones too.
    public interface IBackendRepository : IProviderRepository<BackendInstance>
    {
        BackendInstance FindByName(string name);
        IEnumerable<BackendInstance> Known();
    }

    public class BackendRepository : ProviderRepository<BackendInstance>, IBackendRepository
    {
        public BackendRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public override IEnumerable<BackendInstance> All() => base.All().Where(b => !b.IsDeleted);

        public IEnumerable<BackendInstance> Known() => base.All();

        // A deleted instance's name is free for a new one.
        public BackendInstance FindByName(string name)
        {
            return All().FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));
        }
    }
}
