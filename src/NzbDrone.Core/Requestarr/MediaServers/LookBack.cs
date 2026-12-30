using System;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;

namespace Requestarr.Core.MediaServers
{
    // A title whose files are to be asked whether they're its own: one repaired before the update that asks them, as the audit
    // log had it, or one found with another's. By the app and its ID ("1:55"), or by its name at the start of the line. It's
    // gone once they turned out to be its own.
    public class LookBack : ModelBase
    {
        public string Target { get; set; }
        public string Detail { get; set; }

        public static string TargetOf(int backendId, int itemId) => $"{backendId}:{itemId}";

        public bool IsOf(KnownTitle title) => Target == TargetOf(title.BackendId, title.ItemId) || Detail?.StartsWith($"{title.Name} ", StringComparison.Ordinal) == true;
    }

    public interface ILookBackRepository : IBasicRepository<LookBack>
    {
    }

    public class LookBackRepository : BasicRepository<LookBack>, ILookBackRepository
    {
        public LookBackRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }
    }
}
