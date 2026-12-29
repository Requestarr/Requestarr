using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Users;

namespace Requestarr.Core.Upgrades
{
    public enum UpgradeAskStatus
    {
        Pending = 0,
        Approved = 1,
        Denied = 2
    }

    // A member's /upgrade that the connection's Upgrades setting sends to the admins: it waits in the admin queue, as a
    // music quality switch does (Music.QualitySwitch).
    public class UpgradeAsk : ModelBase
    {
        public int BackendId { get; set; }
        public ContentType ContentType { get; set; }

        // The title in the app (series, movie or artist), with its year, as the library has it.
        public int ItemId { get; set; }
        public string Title { get; set; }
        public string PosterUrl { get; set; }

        // The profile it's on and the one asked for, by ID and in the member's words ("1080p WEB").
        public int FromProfileId { get; set; }
        public string FromLabel { get; set; }
        public int ToProfileId { get; set; }
        public string ToLabel { get; set; }
        public string ToTier { get; set; }

        // A better copy in the same tier, rather than a move up.
        public bool Within { get; set; }

        public int UserId { get; set; }
        public UpgradeAskStatus Status { get; set; }
        public DateTime Asked { get; set; }
        public DateTime? Decided { get; set; }

        // The deciding admin: the member, or by name an admin who isn't one (the web app).
        public int? DecidedByUserId { get; set; }
        public string DecidedByName { get; set; }

        // Its card in the admin channel, and in the admins' feed.
        public string CardMessageId { get; set; }
        public int? FeedCardId { get; set; }
    }

    public interface IUpgradeAskRepository : IBasicRepository<UpgradeAsk>
    {
        List<UpgradeAsk> Pending();

        // The ask still waiting for a title on a connection, if any: there's only ever one.
        UpgradeAsk PendingFor(int backendId, int itemId);
    }

    public class UpgradeAskRepository : BasicRepository<UpgradeAsk>, IUpgradeAskRepository
    {
        // Each change tells the web app's open pages to read again (Requestarr.Http PortalBroadcaster).
        protected override bool PublishModelEvents => true;

        public UpgradeAskRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<UpgradeAsk> Pending() => Query(a => a.Status == UpgradeAskStatus.Pending);

        public UpgradeAsk PendingFor(int backendId, int itemId) =>
            Query(a => a.Status == UpgradeAskStatus.Pending && a.BackendId == backendId && a.ItemId == itemId).FirstOrDefault();
    }
}
