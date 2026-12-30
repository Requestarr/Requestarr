using System.Collections.Generic;
using NzbDrone.Common.Http.Proxy;
using NzbDrone.Core.Security;

namespace NzbDrone.Core.Configuration
{
    public interface IConfigService
    {
        void SaveConfigDictionary(Dictionary<string, object> configValues);

        bool IsDefined(string key);

        //History
        int HistoryCleanupDays { get; set; }

        // Requestarr removal votes (days); read through Requestarr.Core.Removals.RemovalSettings
        int RemovalVoteDays { get; set; }
        int RemovalRequesterTimeoutDays { get; set; }
        bool RemovalDeleteFiles { get; set; }
        bool AutoApplySeriesFixes { get; set; }
        bool OnboardPostHistory { get; set; }

        // The Requestarr version that last started on this database (Requestarr.Core.Updates.UpdateBackup reads it
        // before migrating)
        string LastRunVersion { get; set; }
        int RemovalReminderDay { get; set; }
        int AccessDenialCooldownDays { get; set; }
        int AccessSpamWindowMinutes { get; set; }
        int AccessShortCooldownClicks { get; set; }
        int AccessShortCooldownMinutes { get; set; }
        int AccessLongCooldownClicks { get; set; }
        int AccessLongCooldownHours { get; set; }
        int AccessBlockClicks { get; set; }
        int AccessBlockWithinHours { get; set; }

        // Requestarr's bot picture and banner; read through Requestarr.Core.Discord.BotProfileSettings
        bool BotProfileKeepUpToDate { get; set; }
        bool BotProfileTakeOver { get; set; }
        string BotProfileAvatarSet { get; set; }
        string BotProfileBannerSet { get; set; }

        // Since when no TV or movie instance takes all other requests (round-trip time), empty while one does; read
        // through Requestarr.Core.Admin.NoAllOtherSource
        string TvAllOtherMissingSince { get; set; }
        string MovieAllOtherMissingSince { get; set; }
        string MusicAllOtherMissingSince { get; set; }

        // The changelog entries this server has posted in its what's new cards (their IDs, comma-separated); read through
        // Requestarr.Core.Announcements.AnnouncementService
        string ChangelogPostedEntries { get; set; }

        // QA and dev: the version cards each Discord channel got (Requestarr.Core.Announcements.PostedCards)
        string ChangelogPostedCards { get; set; }

        // Whether the admins are told when a newer version is out, and the message that told them (JSON,
        // Requestarr.Core.Announcements.ToldVersion)
        bool TellNewVersions { get; set; }
        string NewVersionTold { get; set; }

        // The Discord servers the bot has been in (JSON); read through Requestarr.Core.Discord.Gateway.DiscordServers
        string DiscordKnownServers { get; set; }

        // Whether the first-run setup's Sonarr or Radarr step was skipped; read through Requestarr.Core.Settings.SetupService
        bool SetupInstanceSkipped { get; set; }

        // How long Requestarr's audit log keeps an entry; read through Requestarr.Core.Audit.AuditSettings
        string AuditLogKeepFor { get; set; }
        string AuditLogTrimmedBefore { get; set; }

        // Which server this is when its stack doesn't say (Requestarr.Core.Announcements.ReleaseEnvironment): production or beta
        string ServerRole { get; set; }

        // Requestarr's settings that the provisioning file keeps in memory only; saved here when there is no file
        // (beta and production), read through Requestarr.Core.Settings.StoredSettings
        string DiscordBotToken { get; set; }
        string DiscordApplicationId { get; set; }
        string DiscordGuildId { get; set; }
        string DiscordAdminRoleId { get; set; }
        string DiscordAdminRoleName { get; set; }
        string AvailabilityWebhookUrl { get; set; }
        int AvailabilityPollMinutes { get; set; }

        //UI
        int FirstDayOfWeek { get; set; }
        string CalendarWeekColumnHeader { get; set; }

        string ShortDateFormat { get; set; }
        string LongDateFormat { get; set; }
        string TimeFormat { get; set; }
        bool ShowRelativeDates { get; set; }
        bool EnableColorImpairedMode { get; set; }
        string UILanguage { get; set; }

        //Internal
        string PlexClientIdentifier { get; }

        //Forms Auth
        string RijndaelPassphrase { get; }
        string HmacPassphrase { get; }
        string RijndaelSalt { get; }
        string HmacSalt { get; }

        //Link Protection
        string DownloadProtectionKey { get; }

        //Proxy
        bool ProxyEnabled { get; }
        ProxyType ProxyType { get; }
        string ProxyHostname { get; }
        int ProxyPort { get; }
        string ProxyUsername { get; }
        string ProxyPassword { get; }
        string ProxyBypassFilter { get; }
        bool ProxyBypassLocalAddresses { get; }

        // Backups
        string BackupFolder { get; }
        int BackupInterval { get; }
        int BackupRetention { get; }

        // Indexers
        bool LogIndexerResponse { get; set; }

        CertificateValidationType CertificateValidation { get; }
        string ApplicationUrl { get; }
    }
}
