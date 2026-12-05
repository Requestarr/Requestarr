using NzbDrone.Core.Configuration;
using Requestarr.Core.Settings;

namespace Requestarr.Core.Backends.MediaManagers
{
    // Radarr: requests for films go here.
    public class Radarr : MediaManagerBase
    {
        public Radarr(IInstanceSettingsService instances, IBackendRepository repository, IConfigService config)
            : base(instances, repository, config)
        {
        }
    }
}
