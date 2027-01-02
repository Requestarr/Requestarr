using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Users;

namespace Requestarr.Core.Requests
{
    // Anime only: which audio the series is steered to on its Sonarr instance.
    public enum AnimeLanguage
    {
        Dub = 1,
        Sub = 2
    }

    public enum RequestStatus
    {
        Pending = 0,
        Approved = 1,
        Denied = 2,
        Cancelled = 3,
        Failed = 4,
        Available = 5,

        // Removed from the library by a removal (vote or admin Force); a later request is a fresh one.
        Removed = 6,

        // Imported from another bot's history for a title no Sonarr or Radarr had: kept as history only. Nothing is sent
        // anywhere, and a new request for the title is made as usual. A later import links it once the library has it.
        NotInLibrary = 7
    }

    // What Sonarr / Radarr are doing with a sent request (Status stays Approved until it's all there).
    public enum DownloadProgress
    {
        None = 0,
        Downloading = 1,
        Stalled = 2,
        Failed = 3,

        // Status Available because it was downloaded and imported (not already in the library).
        Imported = 4
    }

    public class Request : ModelBase
    {
        // A library title nobody asked for through Requestarr, recorded so members can follow it (a flagged episode's
        // show): it has no requester, counts against nobody's limits and is nobody's request.
        public const int NoRequester = 0;

        // More than any season has.
        private const int EpisodesPerSeason = 10000;

        public int OwnerUserId { get; set; }
        public ContentType ContentType { get; set; }
        public string Title { get; set; }
        public int? Year { get; set; }
        public int? TmdbId { get; set; }
        public int? TvdbId { get; set; }
        public string MusicBrainzId { get; set; }

        // Music: Requestarr's number for the artist (Music.MusicKeys), its request ID as a TMDB ID is a movie's.
        public int? ArtistKey { get; set; }
        public string ComicVineId { get; set; }
        public string Isbn { get; set; }
        public RequestStatus Status { get; set; }
        public int? BackendId { get; set; }
        public int? QualityProfileId { get; set; }
        public string RootFolderPath { get; set; }

        // TV: the seasons asked for (0 = specials). Music: the albums asked for, by their numbers (Music.MusicKeys), so
        // removals and progress treat an album as they treat a season.
        public List<int> Seasons { get; set; } = new();
        public bool MonitorFutureSeasons { get; set; }

        // Music: the albums asked for, with their titles and kinds for the cards (none when it's all albums).
        public List<Music.RequestAlbum> Albums { get; set; } = new();

        // TV asked for as "All seasons", with new seasons as they air: its cards say all seasons, and there's nothing left
        // to add but specials. Seasons holds every season the series had when it was last sent.
        public bool AllSeasons { get; set; }
        public int? DecidedByUserId { get; set; }

        // The deciding admin's name when they aren't a member (the web app); Discord's cards show it.
        public string DecidedByName { get; set; }
        public string DecisionReason { get; set; }
        public int? ExternalItemId { get; set; }

        // The series fix it was added to Sonarr with (its reason), shown on its card; null without one.
        public string AppliedFix { get; set; }

        // The version picked on its card, by its key in Editions.EditionList; null for the server default.
        public string Edition { get; set; }

        // It went to a Special editions connection, so it says nothing about where the title's other requests go.
        public bool KeptApart { get; set; }

        // How the library's show was before the version picked took its episodes' place; null for any other request.
        public ReplacedShow Replaced { get; set; }

        public DateTime Requested { get; set; }
        public DateTime? Decided { get; set; }
        public DateTime? Fulfilled { get; set; }

        // The user's request message and the admin approval card (Discord message IDs), edited
        // to the real state after a decision. Empty on requests made before they were stored.
        public string MessageChannelId { get; set; }
        public string MessageId { get; set; }
        public string AdminMessageId { get; set; }

        public AnimeLanguage? Language { get; set; }

        // Written by an import from another bot's history (Imports.ImportService): its history is posted in Discord.
        public bool Imported { get; set; }

        // An imported request in the library, until Sonarr or Radarr is first asked about it: what it's doing then was
        // already so before the import, and is recorded without telling anyone.
        public bool FirstCheckDue { get; set; }

        // Until the import's post in the admin channel has covered it (Imports.ImportSummary).
        public bool SummaryDue { get; set; }

        // Download progress, from Sonarr's / Radarr's webhook and the backup poll. TV: the requested
        // seasons whose aired episodes all have files. ProgressSizeLeft / ProgressSince spot a download
        // that stops moving.
        public DownloadProgress Progress { get; set; }
        public string ProgressDetail { get; set; }
        public long? ProgressSizeLeft { get; set; }
        public DateTime? ProgressSince { get; set; }
        public List<int> AvailableSeasons { get; set; } = new();

        // What it still misses of what's out, and how each part's downloads go; null until it has been looked at. And when
        // its app was last asked for the title's history.
        public List<PartWatch> Watched { get; set; }
        public DateTime? HistoryAsked { get; set; }

        // The title's card in the members' feed, and its card in the admin channel while it's in trouble.
        public string FeedMessageId { get; set; }
        public string TroubleMessageId { get; set; }

        // Its card was posted by a version that drew it differently, and hasn't been drawn again yet.
        public bool FeedCardDue { get; set; }

        // How many of the episodes or albums asked for are there, of those out by now.
        public int PartsHave { get; set; }
        public int PartsTotal { get; set; }

        // The episodes a ready show had when it was last looked at, in any season, each by its EpisodeKey: another one is
        // news. Null until it has been looked at.
        public List<int> EpisodesSeen { get; set; }

        // The poster as the backend gave it when the request was made, for the cards' thumbnail.
        public string PosterUrl { get; set; }

        // What the title is (overview, dates, its slug in Sonarr or Radarr); null until it has been looked up.
        public RequestMedia Media { get; set; }

        public int? ExternalId => ContentType switch
        {
            ContentType.Tv => TvdbId,
            ContentType.Music => ArtistKey,
            _ => TmdbId
        };

        public bool IsActive => Status == RequestStatus.Pending || Status == RequestStatus.Approved || Status == RequestStatus.Available;

        // Sent and not finished: Sonarr / Radarr are searching, downloading, or partly there.
        public bool IsTracked => Status == RequestStatus.Approved && ExternalItemId.HasValue;

        // A ready show in the feed: whoever follows it there hears about each new episode, in any season.
        public bool IsWatchedForEpisodes => Status == RequestStatus.Available && ContentType == ContentType.Tv && FeedMessageId != null && ExternalItemId.HasValue;

        // The parts that are out of options.
        public IReadOnlyList<PartWatch> Troubled => Watched?.Where(w => w.IsInTrouble).ToList() ?? new List<PartWatch>();

        // Anything else it asked for is there, or can still come.
        public bool IsPartlyInTrouble => Troubled.Count > 0 && Troubled.Count < Math.Max(Watched.Count, PartsTotal);

        public bool HasRequester => OwnerUserId != NoRequester;

        public string Label => Titles.WithYear(Title, Year);

        public static int EpisodeKey(int season, int episode) => (season * EpisodesPerSeason) + episode;

        public static int SeasonOf(int episodeKey) => episodeKey / EpisodesPerSeason;
    }

    public class RequestSubscriber : ModelBase
    {
        public int RequestId { get; set; }
        public int UserId { get; set; }
        public DateTime Added { get; set; }

        // The follower's own message about this request, reposted when the request changes.
        public string MessageChannelId { get; set; }
        public string MessageId { get; set; }

        // Followed from the members' feed, which never says whose request it is: nothing they get about it does either.
        public bool FromFeed { get; set; }
    }

    public interface IRequestRepository : IBasicRepository<Request>
    {
        List<Request> ForTitle(ContentType type, int externalId);
        List<Request> OwnedBy(int userId);
        List<Request> WithStatus(RequestStatus status);

        // Someone asked for this title, and it's in its app.
        bool IsRequested(int backendId, int itemId);

        // The title's active request on this app.
        Request ActiveOn(int backendId, ContentType type, int externalId);

        // The requests for a title, by its number in its app, that are ready or were before more of it was asked for.
        List<Request> ReadyOn(int backendId, int itemId);

        // Those with a card in the members' feed.
        List<Request> InFeed();
    }

    public class RequestRepository : BasicRepository<Request>, IRequestRepository
    {
        // Each change tells the web app's open pages to read again (Requestarr.Http PortalBroadcaster), as Servarr's
        // resources do.
        protected override bool PublishModelEvents => true;

        // A save of the row can come from before its card was posted, or before its new episodes were told of.
        protected override IReadOnlyCollection<string> SavedApart => new[] { nameof(Request.FeedMessageId), nameof(Request.FeedCardDue), nameof(Request.TroubleMessageId), nameof(Request.EpisodesSeen) };

        public RequestRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<Request> ForTitle(ContentType type, int externalId)
        {
            return type switch
            {
                ContentType.Tv => Query(r => r.ContentType == type && r.TvdbId == externalId),
                ContentType.Music => Query(r => r.ContentType == type && r.ArtistKey == externalId),
                _ => Query(r => r.ContentType == type && r.TmdbId == externalId)
            };
        }

        public Request ActiveOn(int backendId, ContentType type, int externalId) =>
            ForTitle(type, externalId).Where(r => r.BackendId == backendId && r.IsActive).Newest().FirstOrDefault();

        public List<Request> ReadyOn(int backendId, int itemId) =>
            Query(r => r.BackendId == backendId && r.ExternalItemId == itemId).Where(r => r.Status == RequestStatus.Available || (r.Status == RequestStatus.Approved && r.Fulfilled.HasValue)).ToList();

        public List<Request> InFeed() => Query(r => r.FeedMessageId != null);

        public List<Request> OwnedBy(int userId) => Query(r => r.OwnerUserId == userId);

        public List<Request> WithStatus(RequestStatus status) => Query(r => r.Status == status);

        public bool IsRequested(int backendId, int itemId) =>
            backendId > 0 && itemId > 0 && Query(r => r.BackendId == backendId && r.ExternalItemId == itemId).Exists(r => r.HasRequester && r.Status is (RequestStatus.Approved or RequestStatus.Available));
    }

    public interface IRequestSubscriberRepository : IBasicRepository<RequestSubscriber>
    {
        List<RequestSubscriber> ForRequest(int requestId);
        List<RequestSubscriber> ForUser(int userId);
    }

    public class RequestSubscriberRepository : BasicRepository<RequestSubscriber>, IRequestSubscriberRepository
    {
        // Each change tells the web app's open pages to read again (Requestarr.Http PortalBroadcaster), as Servarr's
        // resources do.
        protected override bool PublishModelEvents => true;

        public RequestSubscriberRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<RequestSubscriber> ForRequest(int requestId) => Query(s => s.RequestId == requestId);

        public List<RequestSubscriber> ForUser(int userId) => Query(s => s.UserId == userId);
    }

    public static class Titles
    {
        private static readonly Regex EndsInYear = new(@"\(\d{4}\)\s*$");

        // Backends already put the year in some titles ("Dark Matter (2024)"); never add one after it.
        public static string WithYear(string title, int? year)
        {
            if (!year.HasValue || string.IsNullOrEmpty(title) || EndsInYear.IsMatch(title))
            {
                return title;
            }

            return $"{title} ({year})";
        }
    }

    public static class RequestOrdering
    {
        public static IEnumerable<Request> Newest(this IEnumerable<Request> requests) => requests.OrderByDescending(r => r.Requested).ThenByDescending(r => r.Id);
    }
}
