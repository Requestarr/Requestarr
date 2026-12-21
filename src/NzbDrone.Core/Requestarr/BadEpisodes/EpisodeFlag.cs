using System;
using System.Collections.Generic;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Users;

namespace Requestarr.Core.BadEpisodes
{
    // What the member says is wrong with the episode.
    public enum FlagReason
    {
        WrongVersion = 1,
        Picture = 2,
        Audio = 3,
        Other = 4
    }

    // Where the replacement stands. Searching and Downloading are watched every minute; the rest are the end.
    public enum FlagState
    {
        Searching = 0,
        Downloading = 1,
        Replaced = 2,
        NotFound = 3,
        SearchFailed = 4,
        NotArrived = 5
    }

    // What happened to the release the bad file came from.
    public enum BlockOutcome
    {
        // Marked failed in Sonarr, which blocklists it.
        Blocked = 0,

        // Sonarr has no grab for the file (imported by hand, or its history is gone): nothing to block.
        NoRecord = 1,

        // There was a grab, but marking it failed didn't work.
        Failed = 2
    }

    // A member's /replace of a bad copy (an episode, a movie, an album or one of its tracks; /bad-episode's flags before
    // it were all episodes): its file was dropped in the app and another version searched for, with no admin step. Kept
    // so the member and the admin feed hear how the replacement ends.
    public class EpisodeFlag : ModelBase
    {
        public int UserId { get; set; }
        public int BackendId { get; set; }
        public ContentType ContentType { get; set; } = ContentType.Tv;

        // The app's IDs. TV: the series, the episode and its file. A movie: the movie (as both), its file. Music: the
        // artist, the track (0 for the whole album) and the album, and every track file dropped (OldFileId the first).
        public int SeriesId { get; set; }
        public int EpisodeId { get; set; }
        public int OldFileId { get; set; }
        public int? AlbumId { get; set; }
        public List<int> OldFileIds { get; set; } = new();
        public int? TvdbId { get; set; }

        // Whether Sonarr monitored the episode when it was flagged: Sonarr can stop when its file is deleted, and a new
        // version is only grabbed later for a monitored episode, so it's monitored again.
        public bool EpisodeMonitored { get; set; }

        // The title with its year, as the library has it (a show, a movie, an artist); music's album by its label.
        public string Show { get; set; }
        public string Album { get; set; }

        // TV: the episode's season, number and title. Music: the track's number and title.
        public int SeasonNumber { get; set; }
        public int EpisodeNumber { get; set; }
        public string EpisodeTitle { get; set; }
        public FlagReason Reason { get; set; }
        public string Note { get; set; }
        public FlagState State { get; set; }
        public BlockOutcome Block { get; set; }
        public string BlockedRelease { get; set; }

        // The newest history event of the season when it was flagged: a grab after it is the new version.
        public int HistoryMark { get; set; }
        public int? SearchCommandId { get; set; }

        // The show's request the flag made the member follow; null when it made them follow nothing, or they unfollowed.
        public int? FollowedRequestId { get; set; }

        // The member's message about the flag, reposted as it changes, and its card in the admin feed.
        public string ChannelId { get; set; }
        public string MessageId { get; set; }
        public string FeedMessageId { get; set; }
        public DateTime Flagged { get; set; }
        public DateTime? Finished { get; set; }

        public bool IsOpen => State is FlagState.Searching or FlagState.Downloading;
    }

    public interface IEpisodeFlagRepository : IBasicRepository<EpisodeFlag>
    {
        // The flags still watched: open ones, and those that found nothing or failed to search since flaggedSince (a
        // version can still come in later, and the member hears of it).
        List<EpisodeFlag> Watched(DateTime flaggedSince);
    }

    public class EpisodeFlagRepository : BasicRepository<EpisodeFlag>, IEpisodeFlagRepository
    {
        public EpisodeFlagRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<EpisodeFlag> Watched(DateTime flaggedSince) =>
            Query(f => f.State == FlagState.Searching || f.State == FlagState.Downloading ||
                       ((f.State == FlagState.NotFound || f.State == FlagState.SearchFailed) && f.Flagged > flaggedSince));
    }
}
