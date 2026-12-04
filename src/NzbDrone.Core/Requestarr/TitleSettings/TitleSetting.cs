using System.Linq;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.TitleSettings
{
    // An admin's choices for one title, set on its page in the web app: each overrides what the title would otherwise
    // follow, and none means it follows that.
    public class TitleSetting : ModelBase
    {
        public ContentType ContentType { get; set; }

        // The title's own ID: TheTVDB's for a show, TMDB's for a movie.
        public int ExternalId { get; set; }

        // Its series fix turned on or off, whatever the server's "Automatically apply series fixes" says.
        public bool? SeriesFix { get; set; }

        // An anime show's Dub or Sub, whatever its Sonarr's default language is.
        public AnimeLanguage? Language { get; set; }

        public bool IsEmpty => SeriesFix == null && Language == null;
    }

    public interface ITitleSettingRepository : IBasicRepository<TitleSetting>
    {
        // The title's choices; an empty one (it follows everything) when it has none.
        TitleSetting For(ContentType type, int externalId);

        // Stores the choices, or drops the row once it has none left.
        void Keep(TitleSetting setting);
    }

    public class TitleSettingRepository : BasicRepository<TitleSetting>, ITitleSettingRepository
    {
        public TitleSettingRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public TitleSetting For(ContentType type, int externalId) =>
            Query(s => s.ContentType == type && s.ExternalId == externalId).FirstOrDefault() ?? new TitleSetting { ContentType = type, ExternalId = externalId };

        public void Keep(TitleSetting setting)
        {
            if (!setting.IsEmpty)
            {
                Upsert(setting);
            }
            else if (setting.Id > 0)
            {
                Delete(setting.Id);
                setting.Id = 0;
            }
        }
    }
}
