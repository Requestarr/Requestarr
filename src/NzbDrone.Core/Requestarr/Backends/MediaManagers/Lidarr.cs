using NzbDrone.Core.Configuration;
using Requestarr.Core.Settings;

namespace Requestarr.Core.Backends.MediaManagers
{
    // Lidarr: requests for artists and their albums go here.
    public class Lidarr : MediaManagerBase
    {
        public Lidarr(IInstanceSettingsService instances, IBackendRepository repository, IConfigService config)
            : base(instances, repository, config)
        {
        }
    }
}
