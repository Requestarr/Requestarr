using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Requests;

namespace Requestarr.Core.Anime
{
    public enum LanguageSwitchStatus
    {
        Pending = 0,
        Approved = 1,
        Denied = 2,

        // Its request ended (cancelled, denied, removed) before an admin decided: nothing is left to switch it for.
        Closed = 3
    }

    // A member asking for an anime show to switch language on its Sonarr. A switch means a new download, so it waits for
    // an admin, in the admin queue like a request waiting for approval.
    public class LanguageSwitch : ModelBase
    {
        public int BackendId { get; set; }
        public int TvdbId { get; set; }
        public string Title { get; set; }
        public int? Year { get; set; }
        public string PosterUrl { get; set; }

        // The language asked for.
        public AnimeLanguage Language { get; set; }

        // Who asked.
        public int UserId { get; set; }

        // The show's request here, when it has one: its page in the web app.
        public int? RequestId { get; set; }

        public LanguageSwitchStatus Status { get; set; }
        public DateTime Asked { get; set; }
        public DateTime? Decided { get; set; }

        // The deciding admin: the member, or by name an admin who isn't one (the web app).
        public int? DecidedByUserId { get; set; }
        public string DecidedByName { get; set; }

        // Its card in the admin channel.
        public string CardMessageId { get; set; }

        public string Label => Titles.WithYear(Title, Year);
    }

    public interface ILanguageSwitchRepository : IBasicRepository<LanguageSwitch>
    {
        List<LanguageSwitch> Pending();

        // The ask still waiting for a show on an instance, if any: there's only ever one.
        LanguageSwitch PendingFor(int backendId, int tvdbId);

        // The ask still waiting that's about this request, if any.
        LanguageSwitch PendingForRequest(int requestId);
    }

    public class LanguageSwitchRepository : BasicRepository<LanguageSwitch>, ILanguageSwitchRepository
    {
        // Each change tells the web app's open pages to read again (Requestarr.Http PortalBroadcaster).
        protected override bool PublishModelEvents => true;

        public LanguageSwitchRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<LanguageSwitch> Pending() => Query(s => s.Status == LanguageSwitchStatus.Pending);

        public LanguageSwitch PendingFor(int backendId, int tvdbId) =>
            Query(s => s.Status == LanguageSwitchStatus.Pending && s.BackendId == backendId && s.TvdbId == tvdbId).FirstOrDefault();

        public LanguageSwitch PendingForRequest(int requestId) =>
            Query(s => s.Status == LanguageSwitchStatus.Pending && s.RequestId == requestId).FirstOrDefault();
    }
}
