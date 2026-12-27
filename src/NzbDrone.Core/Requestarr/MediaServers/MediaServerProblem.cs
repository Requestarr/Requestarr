using System;
using System.Collections.Generic;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    public enum MediaServerProblemState
    {
        // Waits for an admin to press Fix.
        Open,

        // Its turn comes: one is put right at a time, so the server can go on with its own work.
        Queued,
        Working,

        // Put right without anyone asking, until the admins have been told.
        Fixed
    }

    // Something the last check found wrong on the media server: a row on its page.
    public class MediaServerProblem : ModelBase
    {
        public int ServerId { get; set; }
        public ContentType ContentType { get; set; }

        // The app's title it's about; 0 for entries that are no app's.
        public int BackendId { get; set; }
        public int ItemId { get; set; }

        // Those entries: their library and their keys on the server. One alone has lost its files, several
        // are one title, and without any it's the library that has lost many.
        public string Library { get; set; }
        public List<string> Entries { get; set; } = new();

        public string Title { get; set; }
        public string Problem { get; set; }
        public DateTime Found { get; set; }

        public MediaServerProblemState State { get; set; }

        // Put right without anyone asking, once: if that doesn't work it waits for an admin.
        public bool ByItself { get; set; }

        // The admin channel has heard of it.
        public bool Told { get; set; }

        // Why the last try didn't work.
        public string Reason { get; set; }

        // What's putting it right (MediaServerFix).
        public int? FixId { get; set; }

        public bool IsWaiting => State is MediaServerProblemState.Queued or MediaServerProblemState.Working;

        // One row per title, or per set of entries that are no app's.
        public string Key => BackendId > 0 ? $"title {BackendId}:{ItemId}" : $"entries {Library}:{string.Join(",", Entries)}";
    }

    public interface IMediaServerProblemRepository : IBasicRepository<MediaServerProblem>
    {
        // Deletes them, and says so to the open page, which Servarr's own delete doesn't.
        void Remove(List<MediaServerProblem> problems);
    }

    public class MediaServerProblemRepository : BasicRepository<MediaServerProblem>, IMediaServerProblemRepository
    {
        // The open page reads its rows again as they change.
        protected override bool PublishModelEvents => true;

        public MediaServerProblemRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public void Remove(List<MediaServerProblem> problems)
        {
            DeleteMany(problems);
            problems.ForEach(ModelDeleted);
        }
    }
}
