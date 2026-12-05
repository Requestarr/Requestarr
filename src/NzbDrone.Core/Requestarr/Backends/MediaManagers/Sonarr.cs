using NzbDrone.Core.Configuration;
using Requestarr.Core.Settings;

namespace Requestarr.Core.Backends.MediaManagers
{
    // Sonarr: requests for shows and seasons go here.
    public class Sonarr : MediaManagerBase
    {
        public Sonarr(IInstanceSettingsService instances, IBackendRepository repository, IConfigService config)
            : base(instances, repository, config)
        {
        }
    }
}
