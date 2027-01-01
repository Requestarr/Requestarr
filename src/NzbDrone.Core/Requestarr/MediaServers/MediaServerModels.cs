using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;

namespace Requestarr.Core.MediaServers
{
    public enum MediaServerProvider
    {
        Plex = 1,
        Jellyfin = 2
    }

    public enum ShareStatus
    {
        None = 0,
        Requested = 1,
        Invited = 2,
        Active = 3,
        Revoked = 4
    }

    public enum AccessRequestStatus
    {
        Pending = 0,
        Approved = 1,
        Denied = 2
    }

    public class MediaServerAccount : ModelBase
    {
        // The member it's linked to. Null once an admin unlinked it, until its share is let go on the server
        // (MediaServerSharing), which then deletes the record.
        public int? UserId { get; set; }
        public MediaServerProvider Provider { get; set; }
        public string Username { get; set; }
        public ShareStatus ShareStatus { get; set; }
        public DateTime Added { get; set; }

        // The share on the media server (null while nothing is shared), the account it went to (a relink to another
        // account moves it) and the libraries it holds, by the server's keys.
        public string RemoteShareId { get; set; }
        public string SharedWith { get; set; }
        public List<string> SharedLibraries { get; set; } = new();

        // The libraries the share already had when Requestarr took it over (a friend the admin shared before): kept
        // whatever the member's access, so Requestarr only ever removes libraries it added itself.
        public List<string> KeptLibraries { get; set; } = new();

        // The account's own ID while it owns the server: renamed there, it's still the owner's and never invited.
        public string OwnerId { get; set; }

        // Whether they could download when their share last ended for a while (suspended, or all their access off): they get
        // it back so. Null once it's back, or when they're new to the server.
        public bool? Downloads { get; set; }

        // Why the last update of the share failed, or that it waits for an invite to be accepted (InviteNotAccepted); set until
        // one goes through (MediaServerSharing tries again).
        public string ShareError { get; set; }

        // While an invite waits: one accepted before this isn't news, and gets no setup steps (MediaServerInvites). Null
        // for one sent since they came; when it was first noticed, for one that waits under another name.
        public DateTime? SetupFrom { get; set; }

        // What letting its share go does: one Requestarr made ends, and the account loses every library with it; one it
        // took over goes back to the libraries that were the account's own.
        public bool LosesLibraries() => RemoteShareId != null && KeptLibraries is not { Count: > 0 };

        // It owned the server when that was last asked, and nobody has changed the account since.
        public bool WasOwner() => OwnerId != null && SharedWith == Username;

        // Whether its share went to the account it names: not while a change to another account is still to reach the
        // server, when the share is the old account's.
        public bool HasOwnShare() => RemoteShareId != null && SharedWith == Username;
    }

    public class MediaServerAccessRequest : ModelBase
    {
        public int UserId { get; set; }
        public MediaServerProvider Provider { get; set; }
        public string Username { get; set; }

        // The account asked for owned the server when they asked.
        public bool OwnsServer { get; set; }
        public AccessRequestStatus Status { get; set; }
        public int? DecidedByUserId { get; set; }
        public DateTime Requested { get; set; }
        public DateTime? Decided { get; set; }
    }

    public interface IMediaServerAccountRepository : IBasicRepository<MediaServerAccount>
    {
        MediaServerAccount Find(int userId, MediaServerProvider provider);
        List<MediaServerAccount> GetForUser(int userId);
        List<MediaServerAccount> Linked();

        // Unlinked by an admin, their share not let go on the server yet.
        List<MediaServerAccount> Unlinked();
        List<MediaServerAccount> WithShareErrors();
    }

    public class MediaServerAccountRepository : BasicRepository<MediaServerAccount>, IMediaServerAccountRepository
    {
        public MediaServerAccountRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public MediaServerAccount Find(int userId, MediaServerProvider provider)
        {
            return Query(a => a.UserId == userId && a.Provider == provider).SingleOrDefault();
        }

        public List<MediaServerAccount> GetForUser(int userId)
        {
            return Query(a => a.UserId == userId);
        }

        public List<MediaServerAccount> Linked()
        {
            return Query(a => a.UserId != null);
        }

        public List<MediaServerAccount> Unlinked()
        {
            return Query(a => a.UserId == null);
        }

        public List<MediaServerAccount> WithShareErrors()
        {
            return Query(a => a.ShareError != null && a.UserId != null);
        }
    }

    public interface IMediaServerAccessRequestRepository : IBasicRepository<MediaServerAccessRequest>
    {
        List<MediaServerAccessRequest> GetPendingForUser(int userId);
    }

    public class MediaServerAccessRequestRepository : BasicRepository<MediaServerAccessRequest>, IMediaServerAccessRequestRepository
    {
        public MediaServerAccessRequestRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<MediaServerAccessRequest> GetPendingForUser(int userId)
        {
            return Query(r => r.UserId == userId && r.Status == AccessRequestStatus.Pending);
        }
    }
}
