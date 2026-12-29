using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Users;

namespace Requestarr.Core.Upgrades
{
    // Finished: a better copy came. GaveUp: none did in the connection's time. Ended: another upgrade took over, or the
    // title was removed or given another profile meanwhile.
    public enum TitleUpgradeStatus
    {
        Running = 0,
        Finished = 1,
        GaveUp = 2,
        Ended = 3
    }

    // A file as it was when an upgrade started.
    public class UpgradeFile : IEmbeddedDocument
    {
        public int Id { get; set; }
        public int QualityId { get; set; }
    }

    // One title's upgrade: the temporary profile it's on, and what it goes back to.
    public class TitleUpgrade : ModelBase
    {
        public int BackendId { get; set; }
        public ContentType ContentType { get; set; }

        // The title in the app (series, movie or artist), with its year.
        public int ItemId { get; set; }
        public string Title { get; set; }
        public int UserId { get; set; }

        // The profile it was on, the one picked on the card, and the temporary one it's on meanwhile.
        public int OriginalProfileId { get; set; }
        public int ChosenProfileId { get; set; }
        public int TemporaryProfileId { get; set; }

        // What the member had, and what they asked for, in their words ("1080p WEB-DL").
        public string FromLabel { get; set; }
        public string ToLabel { get; set; }

        public List<UpgradeFile> OldFiles { get; set; } = new();
        public TitleUpgradeStatus Status { get; set; }
        public DateTime Started { get; set; }
        public DateTime? Finished { get; set; }

        // Its card in the admins' feed.
        public int? FeedCardId { get; set; }
    }

    // A quality profile Requestarr made in an app. Only these are ever deleted there.
    public class UpgradeProfile : ModelBase
    {
        public int BackendId { get; set; }
        public int ProfileId { get; set; }
        public string Name { get; set; }
    }

    public interface ITitleUpgradeRepository : IBasicRepository<TitleUpgrade>
    {
        List<TitleUpgrade> Running();
        TitleUpgrade RunningFor(int backendId, int itemId);
    }

    public class TitleUpgradeRepository : BasicRepository<TitleUpgrade>, ITitleUpgradeRepository
    {
        public TitleUpgradeRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<TitleUpgrade> Running() => Query(u => u.Status == TitleUpgradeStatus.Running);

        public TitleUpgrade RunningFor(int backendId, int itemId) =>
            Query(u => u.Status == TitleUpgradeStatus.Running && u.BackendId == backendId && u.ItemId == itemId).LastOrDefault();
    }

    public interface IUpgradeProfileRepository : IBasicRepository<UpgradeProfile>
    {
        List<UpgradeProfile> On(int backendId);
    }

    public class UpgradeProfileRepository : BasicRepository<UpgradeProfile>, IUpgradeProfileRepository
    {
        public UpgradeProfileRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<UpgradeProfile> On(int backendId) => Query(p => p.BackendId == backendId);
    }
}
