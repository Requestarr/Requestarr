using System;
using System.Collections.Generic;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Remakes;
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
        Fixed,

        // An admin says it's to be left alone: hidden, and never put right without anyone asking.
        Ignored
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

        // What each side says, or why it's wrong; what the button does, and what it will do or what the admin can do
        // (LibraryProblem). Empty for a row found before the update that brought them, until the next check.
        public string Says { get; set; }
        public ProblemFix Fix { get; set; }
        public string Plan { get; set; }

        // The title's folder, the files it's about, and the entry on the server they're under now.
        public string Folder { get; set; }
        public List<string> Files { get; set; } = new();
        public string ShownAs { get; set; }
        public string ShownKey { get; set; }

        // Which title the files are, when the two sides disagree, why, and what was found for each.
        public FilesAnswer? Answer { get; set; }
        public string Why { get; set; }
        public List<string> Sides { get; set; } = new();

        // The files that are another title's, by the app's IDs.
        public List<int> WrongFiles { get; set; } = new();

        public DateTime Found { get; set; }

        public MediaServerProblemState State { get; set; }

        // Put right without anyone asking, once: if that doesn't work it waits for an admin.
        public bool ByItself { get; set; }

        // The admin channel has heard of it.
        public bool Told { get; set; }

        // When Fix was last tried, and why it didn't work.
        public DateTime? Tried { get; set; }
        public string Reason { get; set; }

        // Who asked for it with /repair, and hears how it ends.
        public List<RepairAsker> Askers { get; set; } = new();

        // What's putting it right (MediaServerFix).
        public int? FixId { get; set; }

        public bool IsWaiting => State is MediaServerProblemState.Queued or MediaServerProblemState.Working;

        // Fix goes ahead without asking which side is right.
        public bool IsSure => Fix is not (ProblemFix.None or ProblemFix.ChangeAnyway or ProblemFix.Replace);

        // One row per title, per folder no library has, or per set of entries that are no app's.
        public string Key
        {
            get
            {
                if (BackendId > 0)
                {
                    return $"title {BackendId}:{ItemId}";
                }

                return Library == null ? $"folder {ContentType}:{Folder}" : $"entries {Library}:{string.Join(",", Entries)}";
            }
        }
    }

    public interface IMediaServerProblemRepository : IBasicRepository<MediaServerProblem>
    {
        // Deletes them, and says so to the open page, which Servarr's own delete doesn't.
        void Remove(List<MediaServerProblem> problems);

        // An admin said this title is to be left alone.
        bool IsIgnored(int backendId, int itemId);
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

        public bool IsIgnored(int backendId, int itemId) => Query(p => p.BackendId == backendId && p.ItemId == itemId).Exists(p => p.State == MediaServerProblemState.Ignored);
    }
}
