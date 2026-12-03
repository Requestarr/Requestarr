using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;

namespace Requestarr.Core.Music
{
    public enum QualitySwitchStatus
    {
        Pending = 0,
        Approved = 1,
        Denied = 2,

        // Its request ended (cancelled, denied, removed) before an admin decided: nothing is left to switch it for.
        Closed = 3
    }

    // A member asking for an artist's music in a lower quality. It replaces the files everyone on the artist has, so it
    // waits for an admin in the admin queue, like an anime show's language switch.
    public class QualitySwitch : ModelBase
    {
        public int BackendId { get; set; }

        // The artist in Lidarr, and Requestarr's number for it (a music request's external ID).
        public int ArtistId { get; set; }
        public int ArtistKey { get; set; }
        public string Title { get; set; }
        public string PosterUrl { get; set; }

        // The quality profile asked for, and the one the artist had when it was asked, by name as Lidarr had them.
        public int QualityProfileId { get; set; }
        public string QualityName { get; set; }
        public string FromName { get; set; }

        // Who asked.
        public int UserId { get; set; }

        // The artist's request here: its page in the web app, and who is told.
        public int? RequestId { get; set; }

        public QualitySwitchStatus Status { get; set; }
        public DateTime Asked { get; set; }
        public DateTime? Decided { get; set; }

        // The deciding admin: the member, or by name an admin who isn't one (the web app).
        public int? DecidedByUserId { get; set; }
        public string DecidedByName { get; set; }

        // Its card in the admin channel.
        public string CardMessageId { get; set; }
    }

    public interface IQualitySwitchRepository : IBasicRepository<QualitySwitch>
    {
        List<QualitySwitch> Pending();

        // The ask still waiting for an artist on an instance, if any: there's only ever one.
        QualitySwitch PendingFor(int backendId, int artistKey);

        // The ask still waiting that's about this request, if any.
        QualitySwitch PendingForRequest(int requestId);
    }

    public class QualitySwitchRepository : BasicRepository<QualitySwitch>, IQualitySwitchRepository
    {
        // Each change tells the web app's open pages to read again (Requestarr.Http PortalBroadcaster).
        protected override bool PublishModelEvents => true;

        public QualitySwitchRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<QualitySwitch> Pending() => Query(s => s.Status == QualitySwitchStatus.Pending);

        public QualitySwitch PendingFor(int backendId, int artistKey) =>
            Query(s => s.Status == QualitySwitchStatus.Pending && s.BackendId == backendId && s.ArtistKey == artistKey).FirstOrDefault();

        public QualitySwitch PendingForRequest(int requestId) =>
            Query(s => s.Status == QualitySwitchStatus.Pending && s.RequestId == requestId).FirstOrDefault();
    }
}
