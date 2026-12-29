using System;
using System.Collections.Generic;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Portal
{
    // What the admin portal's pages show (docs/admin-portal.md): read views of requests, members and the queue, built
    // from Requestarr's own records. Names are as Discord shows them.
    // Avatar: their Discord picture's address, or null for Discord's default one.
    public record PortalPerson(int Id, string Name, string Avatar, string Handle);

    // One request: its requester, and everyone who asked for the same title after them (its followers). Actions: what an
    // admin can do to it now, the same list its own page has; RemovalId: its open removal, which the removal actions act on.
    public record PortalRequest(int Id, string Title, int? Year, ContentType ContentType, RequestStatus Status, DownloadProgress Progress, PortalPerson Requester,
                                IReadOnlyList<PortalPerson> Followers, int? InstanceId, string Instance, IReadOnlyList<int> Seasons, DateTime Requested, DateTime? Decided, DateTime? Fulfilled,
                                PortalMedia Media, IReadOnlyList<string> Actions, int? RemovalId)
    {
        // A member's ask to switch its anime show's language, waiting for an admin, which approveSwitch and denySwitch act on.
        public int? LanguageAskId { get; init; }

        // A member's ask to lower its artist's quality, waiting for an admin, which approveQuality and denyQuality act on.
        public int? QualityAskId { get; init; }

        // Music: the albums asked for, by name, or all of them (Seasons holds Requestarr's numbers for them); null for
        // other types, whose seasons say it.
        public string Parts { get; init; }
    }

    // A follower on a request's own page, with when they followed it.
    public record PortalFollower(PortalPerson Person, DateTime Followed);

    // What the title is, as its card in Discord shows it: the poster, overview and dates, its page on The Movie Database or
    // TheTVDB, and the Sonarr or Radarr it opens in, with its page there or why it has none. Values not known are left out.
    public record PortalMedia(string Poster, string Overview, DateTime? InCinemas, DateTime? DigitalRelease, DateTime? PhysicalRelease, DateTime? FirstAired,
                              string Network, string Page, string OpenUrl, string OpenIn, TitleLinkProblem? OpenProblem);

    // Something that happened, from the audit log: when, what, who did it and any detail (a reason, seasons).
    public record PortalEvent(DateTime At, string What, string Who, string Detail);

    // Keeps: the members who pressed Keep it on its vote. IsOpen: an admin can still force or drop it. RecordOnly: Sonarr
    // and Radarr don't have the title, so passing drops the request from Requestarr's lists and nothing is deleted.
    public record PortalRemoval(int Id, RemovalStatus Status, IReadOnlyList<int> Seasons, DateTime Created, DateTime? Closed, string StartedBy, string ClosedBy,
                                IReadOnlyList<string> Keeps, bool IsOpen, bool RecordOnly)
    {
        // Music: the albums it takes, by name; null for the whole title and for other types.
        public string Parts { get; init; }
    }

    // Where a title's own page is: the instance it's in and its ID there.
    public record PortalLibraryRef(int InstanceId, int ItemId)
    {
        // Null for a title no app has.
        public static PortalLibraryRef Of(int? instanceId, int? itemId) => instanceId > 0 && itemId > 0 ? new PortalLibraryRef(instanceId.Value, itemId.Value) : null;
    }

    // An open removal of a title nobody requested through Requestarr, which has no request page: its own card in
    // Discord.
    public record PortalTitleRemoval(string Title, PortalRemoval Removal, PortalLibraryRef Library);

    // Actions: what an admin can do to it now, as its card in Discord offers (approve, deny, available, cancel,
    // searchAgain, retry, addSeasons, approveSwitch and denySwitch, remove, forceRemoval or deletedByHand, dropRemoval).
    // SeriesFix and Language: the title's own settings, on its page's edit window (an anime show's Dub or Sub there
    // replaces the card's switch). HistoryTrimmedAfter: how long the audit log keeps
    // an entry now ("1 year", or "forever" once trimmed before) when its first events were trimmed; otherwise null.
    // Followers: everyone following it with when they followed, earliest first; the list views show only a count.
    public record PortalRequestDetail(PortalRequest Request, string DecisionReason, string ProgressDetail, IReadOnlyList<int> AvailableSeasons, string PosterUrl,
                                      PortalRemoval LatestRemoval, IReadOnlyList<PortalEvent> Timeline, IReadOnlyList<string> Actions, string HistoryTrimmedAfter,
                                      IReadOnlyList<PortalFollower> Followers, string AppliedFix)
    {
        // Music: the albums there so far, by name (AvailableSeasons holds Requestarr's numbers for them).
        public string AvailableParts { get; init; }

        // The version picked on its card, in words; null when nobody picked one.
        public string Version { get; init; }

        public PortalSeriesFix SeriesFix { get; init; }
        public PortalLanguage Language { get; init; }
    }

    // A title's series fix, read-only: its name and description from the list, and what it requires and keeps out.
    // Choice: the admin's for the title, or null to follow its connection's Apply series fixes (ConnectionDefault); On:
    // whether it's used now. Added: an admin added it in the app before fixes shipped, so it can be removed.
    public record PortalSeriesFix(string Name, string Description, IReadOnlyList<string> MustContain, IReadOnlyList<string> MustNotContain, bool? Choice,
                                  bool ConnectionDefault, bool On, bool Added);

    // An anime show's Dub or Sub: what it has now, its Sonarr's default, and the admin's choice for the show (null: it
    // follows the default).
    public record PortalLanguage(AnimeLanguage Current, AnimeLanguage Default, AnimeLanguage? Choice);

    // A member's access to one content type: its level and their limit (requests per so many days).
    public record PortalAccess(ContentType ContentType, AccessState State, int? QuotaLimit, int? QuotaDays);

    // Added: when they were added, or for someone known only from an import, their earliest imported request (their
    // earliest follow when they only followed; the import itself is just when Requestarr heard of it). FirstRequest and LastRequest: their own requests'; ByType: how
    // many of their requests are of each type. MediaAccount: the account they're linked to on the media server, or
    // null.
    public record PortalMember(int Id, string Name, string DiscordName, string DiscordId, UserStatus Status, DateTime Added, IReadOnlyList<PortalAccess> Access,
                               int Requests, int Active, int Pending, int Following, string Avatar, DateTime? FirstRequest, DateTime? LastRequest,
                               IReadOnlyList<PortalTypeCount> ByType, string Banner = null, string Accent = null, int ImportedRequests = 0, string MediaAccount = null);

    public record PortalTypeCount(ContentType ContentType, int Count);

    // MediaServer: the server their account is on ("Plex"), or null while they aren't linked. HistoryTrimmedAfter: as
    // on a request's page. ImportedFrom: where an imported person's history came from ("#media-requests in The
    // CheaZiest"), or null.
    public record PortalMemberDetail(PortalMember Member, IReadOnlyList<PortalRequest> Requests, IReadOnlyList<PortalRequest> Following,
                                     IReadOnlyList<PortalRemoval> Removals, string MediaServer, IReadOnlyList<PortalEvent> History, string HistoryTrimmedAfter,
                                     string ImportedFrom);

    // One thing waiting on an admin, as the admin channel's queue has it. Kind: request, trouble, mediaServerLink,
    // instanceDown, removal, accessRequest or languageSwitch; RequestId or MemberId says which page it opens.
    public record PortalQueueItem(string Key, string Kind, DateTime Since, string Title, string Who, int? RequestId, int? MemberId, string WhoAvatar = null,
                                  string WhoHandle = null)
    {
        // A removal of a request Sonarr and Radarr don't have: Force drops it from Requestarr's lists and deletes nothing.
        public bool RecordOnly { get; init; }

        // The title, when the item is about one without a request.
        public PortalLibraryRef Library { get; init; }
    }
}
