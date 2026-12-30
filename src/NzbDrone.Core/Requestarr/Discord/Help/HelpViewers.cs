using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Access;
using Requestarr.Core.Anime;
using Requestarr.Core.Announcements;
using Requestarr.Core.Availability;
using Requestarr.Core.Backends;
using Requestarr.Core.Editions;
using Requestarr.Core.Imports;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Metadata;
using Requestarr.Core.Qa;
using Requestarr.Core.Removals;
using Requestarr.Core.Subtitles;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Help
{
    // What a reader of help can use, as this server stands now.
    public interface IHelpViewers
    {
        HelpViewer For(RequestarrUser member);

        // Everything a member could have here: what an admin sees of members' help.
        HelpViewer Everything();

        AdminHelpViewer ForAdmins();
    }

    public class HelpViewers : IHelpViewers
    {
        private readonly IUserMediaAccessRepository _access;
        private readonly IMediaServerAccountRepository _accounts;
        private readonly IHistoryPosting _history;
        private readonly IBackendService _backends;
        private readonly IAnimeService _anime;
        private readonly IMediaServerConnections _mediaServers;
        private readonly IEditionSearch _editions;
        private readonly ISubtitleConnection _subtitles;
        private readonly IMetadataService _metadata;
        private readonly IRemovalSettings _removals;
        private readonly IGuildSetupService _guildSetup;
        private readonly IAccessSettings _accessSettings;
        private readonly IAvailabilitySettingsStore _availability;
        private readonly IReleaseEnvironment _environment;
        private readonly IBugReportSettings _bugReports;

        public HelpViewers(IUserMediaAccessRepository access,
                           IMediaServerAccountRepository accounts,
                           IHistoryPosting history,
                           IBackendService backends,
                           IAnimeService anime,
                           IMediaServerConnections mediaServers,
                           IEditionSearch editions,
                           ISubtitleConnection subtitles,
                           IMetadataService metadata,
                           IRemovalSettings removals,
                           IGuildSetupService guildSetup,
                           IAccessSettings accessSettings,
                           IAvailabilitySettingsStore availability,
                           IReleaseEnvironment environment,
                           IBugReportSettings bugReports)
        {
            _access = access;
            _accounts = accounts;
            _history = history;
            _backends = backends;
            _anime = anime;
            _mediaServers = mediaServers;
            _editions = editions;
            _subtitles = subtitles;
            _metadata = metadata;
            _removals = removals;
            _guildSetup = guildSetup;
            _accessSettings = accessSettings;
            _availability = availability;
            _environment = environment;
            _bugReports = bugReports;
        }

        public HelpViewer Everything() => WithKinds(ContentTypes.Requestable) with { HasOldRequests = true };

        // Kinds: those whose app has connected, that they may ask for.
        public HelpViewer For(RequestarrUser member)
        {
            var access = _access.GetForUser(member.Id);

            return WithKinds(ContentTypes.Offered.Where(t => (access.FirstOrDefault(a => a.ContentType == t)?.State ?? _backends.DefaultAccess(t)) != AccessState.Off)) with
            {
                IsLinked = _accounts.GetForUser(member.Id).Any(),
                HasOldRequests = _history.NotInChannel(member.Id) > 0
            };
        }

        public AdminHelpViewer ForAdmins()
        {
            return new AdminHelpViewer(Everything())
            {
                Apps = _backends.All().Where(b => b.Enable).Select(b => b.Implementation).Distinct().ToList(),
                DaysToAskAgain = _accessSettings.DenialCooldownDays,
                RequesterHas = DiscordText.FastDuration(_removals.RequesterTimeout),
                PollMinutes = _availability.PollMinutes,
                UpdateGuide = NewVersionText.GuideFor(_environment.IconSet == ReleaseEnvironment.Beta),
                AdminRole = AdminHelpViewer.RoleOf(_guildSetup.GetConfig())
            };
        }

        private HelpViewer WithKinds(IEnumerable<ContentType> kinds) => new()
        {
            Kinds = kinds.Where(_backends.EverConnected).ToList(),
            Server = _mediaServers.Help(),
            HasSubtitles = _subtitles.IsConnected,
            Versions = kinds.Where(_editions.CanOffer).ToList(),
            HasDubOrSub = _backends.All().Any(b => _anime.ConfigFor(b).Enabled),
            HasTmdb = _metadata.CastEnabled,
            FilesReports = _bugReports.CanFile,
            Removals = new HelpRemovals(DiscordText.FastDuration(_removals.VoteWindow), _removals.ReminderAfter.HasValue, _removals.DeleteFiles),
            Channels = HelpChannels.Of(_guildSetup.GetConfig())
        };
    }
}
