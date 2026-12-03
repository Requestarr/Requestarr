using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.ThingiProvider;

namespace Requestarr.Core.MediaServers
{
    // One connected media server (a row in MediaServers): a Servarr provider, as the media managers are. Its settings are
    // the provider's own (PlexSettings for Plex).
    public class MediaServerDefinition : ProviderDefinition
    {
        public MediaServerDefinition()
        {
            Enable = true;
        }
    }

    public interface IMediaServerRepository : IProviderRepository<MediaServerDefinition>
    {
    }

    public class MediaServerRepository : ProviderRepository<MediaServerDefinition>, IMediaServerRepository
    {
        public MediaServerRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }
    }
}
