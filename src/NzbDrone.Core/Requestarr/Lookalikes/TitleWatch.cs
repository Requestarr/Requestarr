using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Users;

namespace Requestarr.Core.Lookalikes
{
    // A title this one can be mistaken for: its own ID (as Request.ExternalId), name and year.
    public class Lookalike : IEmbeddedDocument
    {
        public int ExternalId { get; set; }
        public string Title { get; set; }
        public int? Year { get; set; }

        // It's in the library too, and refuses this one's releases as this one refuses its.
        public bool InLibrary { get; set; }

        public NamedTitle Named() => new(Title, Year) { IsInLibrary = InLibrary };
    }

    // A requested title in an app that has lookalikes: what arrives for it is checked (ArrivalCheck).
    public class TitleWatch : ModelBase
    {
        public ContentType ContentType { get; set; }
        public int BackendId { get; set; }
        public int ItemId { get; set; }
        public List<Lookalike> Lookalikes { get; set; } = new();

        // What has been looked at: its files, and the downloads that got stuck, by the app's IDs for them.
        public List<int> KnownFiles { get; set; } = new();
        public List<string> KnownDownloads { get; set; } = new();

        // The requests that still show what was taken out as there, or on its way.
        public List<int> Due { get; set; } = new();

        // Another title's files the app was asked to delete and still lists.
        public List<int> Taking { get; set; } = new();
    }

    public interface ITitleWatchRepository : IBasicRepository<TitleWatch>
    {
        // Null for a title without lookalikes.
        TitleWatch Find(int backendId, int itemId);
        List<TitleWatch> On(int backendId);
    }

    public class TitleWatchRepository : BasicRepository<TitleWatch>, ITitleWatchRepository
    {
        public TitleWatchRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public TitleWatch Find(int backendId, int itemId) => Query(w => w.BackendId == backendId && w.ItemId == itemId).FirstOrDefault();

        public List<TitleWatch> On(int backendId) => Query(w => w.BackendId == backendId);
    }
}
