using System.Collections.Generic;

namespace Requestarr.Core.Provisioning
{
    // Shape of the startup provisioning file (YAML, camelCase keys).
    // Sections marked Phase 1 are parsed and validated now and applied once the matching feature exists.
    public class ProvisioningDocument
    {
        public int Version { get; set; } = 1;
        public GeneralProvisioning General { get; set; }
        public AuthProvisioning Auth { get; set; }

        // Phase 1
        public DiscordProvisioning Discord { get; set; }
        public BackendsProvisioning Backends { get; set; }
        public MediaServersProvisioning MediaServers { get; set; }

        // Optional: cast and episode counts from The Movie Database.
        public TmdbProvisioning Tmdb { get; set; }

        // Optional: how Sonarr and Radarr tell Requestarr about downloads (webhook plus a backup poll).
        public AvailabilityProvisioning Availability { get; set; }

        // Optional: removal vote timings (days). Stored as settings the admin portal can change.
        public RemovalProvisioning Removal { get; set; }

        // Optional: access requests from the welcome channel. Stored as settings the admin portal can change.
        public AccessRequestsProvisioning AccessRequests { get; set; }

        // Optional: the bot's own Discord picture and banner. Stored as settings the admin portal can change.
        public BotProfileProvisioning BotProfile { get; set; }

        // Optional: bug reports from the Report a problem button. Stored as settings the admin portal can change; the
        // GitHub access key is kept in memory only.
        public BugReportsProvisioning BugReports { get; set; }

        // Optional: how long the audit log keeps an entry. Stored as a setting the admin portal can change.
        public AuditLogProvisioning AuditLog { get; set; }

        // Optional: whether imported history goes by itself. Stored as settings the admin portal can change.
        public ImportedHistoryProvisioning ImportedHistory { get; set; }
    }

    public class ImportedHistoryProvisioning
    {
        // In someone's new channel when they're onboarded (default false).
        public bool? WhenOnboarding { get; set; }

        // Does nothing now: it was for the admin feed, which is gone. Kept so a file that still has it loads.
        public bool? InFeed { get; set; }
    }

    public class AuditLogProvisioning
    {
        // 90 days | 6 months | 1 year (default) | 2 years | forever
        public string KeepFor { get; set; }
    }

    public class BugReportsProvisioning
    {
        // File each report as a public GitHub issue (default false; reports are only posted and kept then).
        public bool? FileIssues { get; set; }

        // A GitHub access key that can only read and write issues on the repository; use a ${VAR} reference.
        public string GithubToken { get; set; }

        // owner/name (default Requestarr/Requestarr).
        public string Repository { get; set; }

        // At most this many reports per person in a day (default 5), and this many minutes between two (default 2).
        public int? ReportsPerDay { get; set; }
        public int? MinutesBetween { get; set; }
    }

    public class BotProfileProvisioning
    {
        // Requestarr sets the bot's picture and banner and updates them when a release changes them (default true).
        public bool? KeepUpToDate { get; set; }

        // Replace a picture or banner someone else chose too, instead of leaving it (default false).
        public bool? TakeOver { get; set; }
    }

    public class AccessRequestsProvisioning
    {
        // Days someone waits after a denial before they can ask again (default 7; 0 lets them ask right away).
        public int? DenialCooldownDays { get; set; }

        public AccessSpamProvisioning Spam { get; set; }
    }

    // Clicks on the welcome buttons that can't do anything (a request already open, a cooldown, the status again).
    public class AccessSpamProvisioning
    {
        // Only clicks within this many minutes count (default 60).
        public int? WindowMinutes { get; set; }

        // This many counted clicks: a short cooldown (default 5 clicks, 1 minute).
        public int? ShortCooldownClicks { get; set; }
        public int? ShortCooldownMinutes { get; set; }

        // This many: a long cooldown (default 10 clicks, 24 hours).
        public int? LongCooldownClicks { get; set; }
        public int? LongCooldownHours { get; set; }

        // This many more within so many hours of the long cooldown: blocked until the admin lifts it (default 5, 24).
        public int? BlockClicks { get; set; }
        public int? BlockWithinHours { get; set; }
    }

    public class AvailabilityProvisioning
    {
        // The address Sonarr and Radarr use to reach Requestarr, with any URL base, for example
        // http://requestarr:9797 on the same Docker network. Left out: polling only.
        public string WebhookUrl { get; set; }

        // Minutes between backup polls (default 15, at least 5).
        public int? PollMinutes { get; set; }
    }

    public class RemovalProvisioning
    {
        // How long a removal vote stays open (default 7).
        public int? VoteDays { get; set; }

        // How long the requester has to answer an admin's removal before silence counts as yes (default 7).
        public int? RequesterTimeoutDays { get; set; }

        // Which day of that the requester is reminded (default 5).
        public int? ReminderDay { get; set; }

        // Whether a removal deletes the title and its files in Sonarr or Radarr (default false: an admin deletes it by
        // hand, from the admin queue).
        public bool? DeleteFiles { get; set; }
    }

    public class TmdbProvisioning
    {
        // A v4 API Read Access Token or a v3 API key; empty disables cast.
        public string ApiKey { get; set; }
    }

    public class GeneralProvisioning
    {
        public string InstanceName { get; set; }
        public string LogLevel { get; set; }
        public string UrlBase { get; set; }
        public bool? AnalyticsEnabled { get; set; }
        public bool? LaunchBrowser { get; set; }
        public string Theme { get; set; }

        // Every name Requestarr is reached by, comma-separated: the browser's, and the names other apps such as Sonarr
        // call it by. Requests for any other name are turned away.
        public string AllowedHosts { get; set; }
    }

    public class AuthProvisioning
    {
        // none | basic | forms | external
        public string Method { get; set; }

        // enabled | disabledForLocalAddresses
        public string Required { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }
        public string ApiKey { get; set; }
    }

    public class DiscordProvisioning
    {
        public string BotToken { get; set; }
        public string ApplicationId { get; set; }
        public string GuildId { get; set; }
        public string AdminRoleId { get; set; }

        // Role created on first connect when no adminRoleId is given; members holding it are admins.
        public string AdminRoleName { get; set; }
        public string AdminChannelId { get; set; }
        public string AdminQueueChannelId { get; set; }
        public List<string> RequestCategoryIds { get; set; } = new();
    }

    // Each backend type takes a list, so any number of instances per type.
    public class BackendsProvisioning
    {
        public List<BackendInstanceProvisioning> Sonarr { get; set; } = new();
        public List<BackendInstanceProvisioning> Radarr { get; set; } = new();
        public List<BackendInstanceProvisioning> Lidarr { get; set; } = new();
    }

    public class BackendInstanceProvisioning
    {
        public string Name { get; set; }
        public string Url { get; set; }

        // Optional: where an admin's browser reaches the instance, for links to its pages.
        public string BrowserUrl { get; set; }
        public string ApiKey { get; set; }
        public bool Enabled { get; set; } = true;

        // What it's for: everything | anime | specialEditions | nothing (InstancePurpose). Default: true is the older way
        // to say everything, still read.
        public string Purpose { get; set; }
        public bool Default { get; set; }
        public bool PollingOnly { get; set; }

        // What a new member gets for the type when this is their instance: off | approval | auto, as the member card
        // words it. Optional; approval when left out.
        public string DefaultAccess { get; set; }
        public string QualityProfile { get; set; }
        public string RootFolder { get; set; }

        // Sonarr only: standard | anime | daily
        public string SeriesType { get; set; }

        // Lidarr only: the metadata profile new artists get, by name; its release kinds need no approval. Optional:
        // Lidarr's Standard profile when left out.
        public string MetadataProfile { get; set; }

        // Sonarr and Radarr: whether titles here get their series fix: global (the server's setting, the default) | on | off.
        public string ApplySeriesFixes { get; set; }

        // Sonarr and Radarr: the version a request gets when nobody picks one, by its key in EditionList (standard, the
        // default | extended | directors ...); Sonarr has only standard and extended.
        public string DefaultVersion { get; set; }

        // Sonarr only: replace (the default) | separate.
        public string ExtendedEpisodes { get; set; }
        public List<string> Tags { get; set; } = new();

        // Sonarr only: anime sub/dub. Optional; on with the defaults when left out.
        public AnimeProvisioning Anime { get; set; }
    }

    public class AnimeProvisioning
    {
        // false: sub/dub is not used on this instance (anime is still added as Anime type).
        public bool? Enabled { get; set; }

        // The language new anime requests get: dub (default) | sub
        public string Language { get; set; }

        // From before the default language: dub | sub | first, read as the language (first as dub) when Language is left
        // out, so a file written then still works.
        public string Priority { get; set; }
        public AnimeTermsProvisioning Dub { get; set; }
        public AnimeTermsProvisioning Sub { get; set; }
    }

    // Release terms for one language's Sonarr release profile. Leave a list out to keep the default.
    public class AnimeTermsProvisioning
    {
        public List<string> Required { get; set; }
        public List<string> Ignored { get; set; }
    }

    public class MediaServersProvisioning
    {
        public List<MediaServerProvisioning> Plex { get; set; } = new();
        public List<MediaServerProvisioning> Jellyfin { get; set; } = new();
    }

    public class MediaServerProvisioning
    {
        public string Name { get; set; }
        public string Url { get; set; }
        public string Token { get; set; }
    }
}
