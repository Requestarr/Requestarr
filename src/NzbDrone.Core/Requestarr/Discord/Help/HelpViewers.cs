using System.Linq;
using Requestarr.Core.Anime;
using Requestarr.Core.Backends;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Metadata;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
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
    }

    public class HelpViewers : IHelpViewers
    {
        private readonly IUserMediaAccessRepository _access;
        private readonly IMediaServerAccountRepository _accounts;
        private readonly IRequestRepository _requests;
        private readonly IBackendService _backends;
        private readonly IAnimeService _anime;
        private readonly IMediaServerConnections _mediaServers;
        private readonly ISubtitleConnection _subtitles;
        private readonly IMetadataService _metadata;
        private readonly IRemovalSettings _removals;
        private readonly IGuildSetupService _guildSetup;

        public HelpViewers(IUserMediaAccessRepository access,
                           IMediaServerAccountRepository accounts,
                           IRequestRepository requests,
                           IBackendService backends,
                           IAnimeService anime,
                           IMediaServerConnections mediaServers,
                           ISubtitleConnection subtitles,
                           IMetadataService metadata,
                           IRemovalSettings removals,
                           IGuildSetupService guildSetup)
        {
            _access = access;
            _accounts = accounts;
            _requests = requests;
            _backends = backends;
            _anime = anime;
            _mediaServers = mediaServers;
            _subtitles = subtitles;
            _metadata = metadata;
            _removals = removals;
            _guildSetup = guildSetup;
        }

        public HelpViewer Everything() => new()
        {
            Kinds = ContentTypes.Requestable.Where(_backends.EverConnected).ToList(),
            Server = _mediaServers.Help(),
            HasOldRequests = true,
            HasSubtitles = _subtitles.IsConnected,
            HasVersions = _mediaServers.ShowEditions(),
            HasDubOrSub = _backends.All().Any(b => _anime.ConfigFor(b).Enabled),
            HasTmdb = _metadata.CastEnabled,
            Removals = new HelpRemovals(DiscordText.FastDuration(_removals.VoteWindow), _removals.ReminderAfter.HasValue, _removals.DeleteFiles),
            Channels = HelpChannels.Of(_guildSetup.GetConfig())
        };

        // Kinds: those whose app has connected, that they may ask for.
        public HelpViewer For(RequestarrUser member)
        {
            var access = _access.GetForUser(member.Id);

            return Everything() with
            {
                Kinds = ContentTypes.Offered
                    .Where(t => _backends.EverConnected(t) && (access.FirstOrDefault(a => a.ContentType == t)?.State ?? _backends.DefaultAccess(t)) != AccessState.Off)
                    .ToList(),
                IsLinked = _accounts.GetForUser(member.Id).Any(),
                HasOldRequests = _requests.OwnedBy(member.Id).Any(r => r.Imported)
            };
        }
    }
}
