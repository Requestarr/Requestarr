using System.Collections.Generic;
using NzbDrone.Core.Datastore;

namespace Requestarr.Core.Backends
{
    // What a show in Sonarr is set to look for: its quality profile, whether it's monitored, what it does with new seasons
    // (Sonarr's own word for it), and the seasons monitored.
    public class ShowMonitoring : IEmbeddedDocument
    {
        public int? QualityProfileId { get; set; }
        public bool Monitored { get; set; }
        public string NewItems { get; set; }
        public List<int> Seasons { get; set; } = new();
    }
}
