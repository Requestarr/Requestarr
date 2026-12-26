using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Users;

namespace Requestarr.Core.Removals
{
    // Buttons on removal messages and cards.
    public static class RemovalRoutes
    {
        public const string Answer = "rm-ans";          // rm-ans:{proposal}:{y|n}, the requester's prompt
        public const string Keep = "rm-keep";           // rm-keep:{proposal}, a voter's prompt
        public const string Unkeep = "rm-unkeep";       // rm-unkeep:{proposal}
        public const string User = "rm-user";           // rm-user:{request}, the requester's request message
        public const string UserScope = "rm-user-scope"; // rm-user-scope:{request}, seasons menu
        public const string UserGo = "rm-user-go";      // rm-user-go:{request}:{scope}
        public const string Feed = "rm-feed";           // rm-feed:{request}, Delete on a request card
        public const string Admin = "rm-adm";           // rm-adm:{backend}:{item}, the admin's removal card
        public const string AdminScope = "rm-adm-scope"; // rm-adm-scope:{backend}:{item}, seasons menu
        public const string AdminGo = "rm-adm-go";      // rm-adm-go:{backend}:{item}:{scope}
        public const string AdminForce = "rm-adm-force"; // rm-adm-force:{backend}:{item}:{scope}, asks first
        public const string AdminForceYes = "rm-adm-force-yes";
        public const string Force = "rm-force";         // rm-force:{proposal}, on cards (asks first)
        public const string ForceYes = "rm-force-yes";  // rm-force-yes:{proposal}
        public const string Drop = "rm-drop";           // rm-drop:{proposal}
        public const string ByHand = "rm-by-hand";      // rm-by-hand:{proposal}, "I deleted it" while deleting is off
        public const string Search = "rm-search";       // the admin panel's Remove a title
        public const string SearchForm = "rm-search-form";
        public const string SearchField = "term";
        public const string Pick = "rm-pick";           // the search results menu, value {backend}:{item} or h:{request}

        // A title Sonarr and Radarr don't have (Not in library, usually imported): its removal only leaves Requestarr's lists.
        public const string History = "rm-hist";             // rm-hist:{request}, the admin's removal card
        public const string HistoryGo = "rm-hist-go";        // rm-hist-go:{request}
        public const string HistoryForce = "rm-hist-force";  // rm-hist-force:{request}, asks first
        public const string HistoryForceYes = "rm-hist-force-yes";
        public const string HistoryChoice = "h";             // a search result's value: h:{request}

        // A season or album scope in a custom ID: "all", or "1.2.3". Albums go by Requestarr's numbers for them, which run
        // into the thousands: in base 36, all the same width with no dots, behind a "b" and that width ("b3a1kb2c" is two
        // numbers of three digits). A whole menu's worth fits Discord's 100 characters up to 46655; past that the menu
        // takes fewer at once (MostThatFit).
        private const string Base36Prefix = "b";
        private const string Base36Digits = "0123456789abcdefghijklmnopqrstuvwxyz";
        private const int LongestPlainNumber = 99;

        public static string Encode(IReadOnlyCollection<int> seasons)
        {
            if (seasons == null || seasons.Count == 0)
            {
                return "all";
            }

            var ordered = seasons.OrderBy(s => s).ToList();

            if (ordered[^1] <= LongestPlainNumber)
            {
                return string.Join(".", ordered);
            }

            var width = ToBase36(ordered[^1]).Length;
            return $"{Base36Prefix}{width}{string.Concat(ordered.Select(s => ToBase36(s).PadLeft(width, '0')))}";
        }

        // How many of these parts can be chosen together and still fit in so many characters: the longest of them, as many
        // as fit (at least one, which always does).
        public static int MostThatFit(IReadOnlyCollection<int> parts, int room)
        {
            var longestFirst = parts.OrderByDescending(p => p).ToList();
            var count = longestFirst.Count;

            while (count > 1 && Encode(longestFirst.Take(count).ToList()).Length > room)
            {
                count--;
            }

            return count;
        }

        public static List<int> Decode(string scope)
        {
            if (scope == null || scope == "all")
            {
                return new List<int>();
            }

            var parts = scope.StartsWith(Base36Prefix, StringComparison.Ordinal)
                ? scope[(Base36Prefix.Length + 1)..].Chunk(scope[Base36Prefix.Length] - '0').Select(digits => FromBase36(new string(digits)))
                : scope.Split('.', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse);

            return parts.Distinct().OrderBy(s => s).ToList();
        }

        private static string ToBase36(int value)
        {
            var text = string.Empty;

            do
            {
                text = Base36Digits[value % Base36Digits.Length] + text;
                value /= Base36Digits.Length;
            }
            while (value > 0);

            return text;
        }

        private static int FromBase36(string text) => text.Aggregate(0, (value, digit) => (value * Base36Digits.Length) + Base36Digits.IndexOf(digit));
    }

    public enum RemovalStatus
    {
        // Admin-initiated, owned title: the requester is asked first (silence counts as yes at the timeout).
        AwaitingRequester = 0,

        // Every user with access to the type can flag Keep it until the window closes.
        Voting = 1,

        // Called off: the admin dropped it, or the requester's No was dropped.
        Cancelled = 2,

        // Deleted on an admin's Force.
        Forced = 3,

        // Deleted: the window closed with no keep flags.
        Deleted = 4,

        // The requester said No: kept, and waits on the admin (Force or drop).
        Declined = 5,

        // The window closed with keep flags: kept, and waits on the admin (Force or drop).
        Flagged = 6,

        // Kept after flags; the admin dropped it.
        Kept = 7,

        // Sonarr or Radarr refused the deletion: waits on the admin (Force retries, or drop).
        Failed = 8,

        // Agreed (by vote or Force) while deleting files is off on this server: nothing was deleted, and it waits on the
        // admin to delete it by hand (then "I deleted it"), or to drop it.
        DeleteByHand = 9
    }

    public enum RequesterResponse
    {
        Yes = 1,
        No = 2,

        // No answer by the timeout: counts as yes.
        Silent = 3
    }

    // A proposal to remove a title (or some of a show's seasons) from Sonarr / Radarr.
    public class RemovalProposal : ModelBase
    {
        public int? RequestId { get; set; }
        public ContentType ContentType { get; set; }
        public string Title { get; set; }
        public int? Year { get; set; }
        public int? TmdbId { get; set; }
        public int? TvdbId { get; set; }
        public string PosterUrl { get; set; }
        public int? BackendId { get; set; }

        // The title's ID in that instance's library.
        public int? ExternalItemId { get; set; }

        // TV: the seasons to remove; music: the albums, by Requestarr's numbers for them. Empty means the whole title.
        public List<int> Seasons { get; set; } = new();

        // Music: the artist, by Requestarr's number for it, and the albums' names for the messages.
        public int? ArtistKey { get; set; }
        public List<string> Albums { get; set; } = new();

        public int? InitiatedByUserId { get; set; }
        public bool InitiatedByAdmin { get; set; }
        public string InitiatedByName { get; set; }

        // Owned titles: the requester (asked first when an admin starts it), their answer and their prompt.
        public int? RequesterUserId { get; set; }
        public RequesterResponse? RequesterResponse { get; set; }
        public DateTime? Answered { get; set; }
        public DateTime? AnswerBy { get; set; }
        public bool ReminderSent { get; set; }
        public string RequesterChannelId { get; set; }
        public string RequesterMessageId { get; set; }

        public RemovalStatus Status { get; set; }
        public DateTime Created { get; set; }
        public DateTime? VotingStarted { get; set; }
        public DateTime? WindowClosesAt { get; set; }
        public DateTime? Closed { get; set; }

        // Who forced or dropped it, and Sonarr's / Radarr's reason when the deletion failed.
        public int? ClosedByUserId { get; set; }
        public string ClosedByName { get; set; }
        public string Detail { get; set; }

        // Its card in the admin channel.
        public string AdminMessageId { get; set; }

        public bool WholeTitle => Seasons == null || Seasons.Count == 0;

        // A request Sonarr and Radarr don't have (history, usually imported): passing drops the request from
        // Requestarr's lists, and nothing is deleted anywhere.
        public bool RecordOnly => !ExternalItemId.HasValue;

        public string Label => Requests.Titles.WithYear(Title, Year);

        public int? ExternalId => ContentType switch
        {
            ContentType.Tv => TvdbId,
            ContentType.Music => ArtistKey,
            _ => TmdbId
        };

        // Still in progress, or waiting on the admin: blocks another removal of the same seasons.
        public bool IsOpen => Status is RemovalStatus.AwaitingRequester or RemovalStatus.Voting or RemovalStatus.Declined or RemovalStatus.Flagged or RemovalStatus.Failed or RemovalStatus.DeleteByHand;

        // Nothing more happens until an admin forces it, drops it or deletes the title by hand.
        public bool NeedsAdmin => Status is RemovalStatus.Declined or RemovalStatus.Flagged or RemovalStatus.Failed or RemovalStatus.DeleteByHand;

        // Same title on the same instance, and the scopes share a season (the whole title shares all).
        public bool Overlaps(int backendId, int itemId, IReadOnlyCollection<int> seasons) =>
            BackendId == backendId && ExternalItemId == itemId && (WholeTitle || seasons == null || seasons.Count == 0 || Seasons.Intersect(seasons).Any());
    }

    public class RemovalFlag : ModelBase
    {
        public int ProposalId { get; set; }
        public int UserId { get; set; }
        public DateTime FlaggedAt { get; set; }
    }

    // Each user's "still watching?" prompt for a vote, reposted with the outcome when it closes.
    public class RemovalPrompt : ModelBase
    {
        public int ProposalId { get; set; }
        public int UserId { get; set; }
        public string ChannelId { get; set; }
        public string MessageId { get; set; }
        public DateTime Sent { get; set; }
    }

    public interface IRemovalProposalRepository : IBasicRepository<RemovalProposal>
    {
        List<RemovalProposal> ForRequest(int requestId);
        List<RemovalProposal> WithStatus(params RemovalStatus[] statuses);
    }

    public class RemovalProposalRepository : BasicRepository<RemovalProposal>, IRemovalProposalRepository
    {
        // Each change tells the web app's open pages to read again (Requestarr.Http PortalBroadcaster), as Servarr's
        // resources do.
        protected override bool PublishModelEvents => true;

        public RemovalProposalRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<RemovalProposal> ForRequest(int requestId) => Query(p => p.RequestId == requestId);

        public List<RemovalProposal> WithStatus(params RemovalStatus[] statuses) => All().Where(p => statuses.Contains(p.Status)).ToList();
    }

    public interface IRemovalFlagRepository : IBasicRepository<RemovalFlag>
    {
        List<RemovalFlag> ForProposal(int proposalId);
    }

    public class RemovalFlagRepository : BasicRepository<RemovalFlag>, IRemovalFlagRepository
    {
        public RemovalFlagRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<RemovalFlag> ForProposal(int proposalId) => Query(f => f.ProposalId == proposalId);
    }

    public interface IRemovalPromptRepository : IBasicRepository<RemovalPrompt>
    {
        List<RemovalPrompt> ForProposal(int proposalId);
    }

    public class RemovalPromptRepository : BasicRepository<RemovalPrompt>, IRemovalPromptRepository
    {
        public RemovalPromptRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<RemovalPrompt> ForProposal(int proposalId) => Query(p => p.ProposalId == proposalId);
    }
}
