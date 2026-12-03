using System.Linq;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;

namespace Requestarr.Core.Music
{
    // A MusicBrainz ID (an artist's or an album's) with the number Requestarr knows it by. Requests, follows, removals and
    // the request cards' buttons are keyed by numbers, as shows are by TVDB IDs and movies by TMDB IDs; MusicBrainz IDs
    // are text, so each gets a number of Requestarr's own the first time it's seen. A number never changes.
    public class MusicKey : ModelBase
    {
        public string ForeignId { get; set; }
    }

    public interface IMusicKeyRepository : IBasicRepository<MusicKey>
    {
        MusicKey ForForeignId(string foreignId);
    }

    public class MusicKeyRepository : BasicRepository<MusicKey>, IMusicKeyRepository
    {
        public MusicKeyRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public MusicKey ForForeignId(string foreignId) => Query(k => k.ForeignId == foreignId).FirstOrDefault();
    }

    public interface IMusicKeyService
    {
        // The number for a MusicBrainz ID, given one now if it has none yet.
        int KeyFor(string foreignId);

        // The MusicBrainz ID a number stands for; null for a number never given.
        string ForeignIdOf(int key);
    }

    public class MusicKeyService : IMusicKeyService
    {
        private readonly IMusicKeyRepository _keys;

        public MusicKeyService(IMusicKeyRepository keys)
        {
            _keys = keys;
        }

        public int KeyFor(string foreignId)
        {
            var id = foreignId.Trim().ToLowerInvariant();

            return (_keys.ForForeignId(id) ?? _keys.Insert(new MusicKey { ForeignId = id })).Id;
        }

        public string ForeignIdOf(int key) => _keys.Find(key)?.ForeignId;
    }
}
