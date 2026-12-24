using System.Collections.Generic;
using NzbDrone.Core.Datastore;

namespace Requestarr.Core.Requests
{
    // How a library show was before a request for another version changed it: its quality profile, and the seasons asked for
    // that it didn't monitor. Cancelling the request puts these back.
    public class ReplacedShow : IEmbeddedDocument
    {
        public int? QualityProfileId { get; set; }
        public List<int> Unmonitored { get; set; } = new();
    }
}
