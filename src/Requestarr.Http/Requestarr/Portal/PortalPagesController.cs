using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.Localization;
using Requestarr.Core.Portal;
using Requestarr.Core.Users;

namespace Requestarr.Http.Portal
{
    // The portal's long lists a page at a time (page from 1, pageSize, sortKey, sortDirection ascending or descending),
    // each section of a member's or request's page on its own, so a page never loads every row. Answers
    // { page, pageSize, totalRecords, records }, Servarr's paging format. A section of a member's or request's page is
    // also read with its ID in the query (members/requests?id=5), as the web app's server-side lists send it, and a
    // member's requests with the state or type the page's filter asks for. Needs the API key or a signed-in admin, like
    // the rest of the API.
    public class PortalPagesController : Controller
    {
        private readonly IPortalQueries _portal;
        private readonly IPortalRecords _records;
        private readonly IPortalMediaServerProblems _problems;
        private readonly IPortalLibrary _library;
        private readonly IPortalNotRequested _notRequested;
        private readonly PortalSorts _sorts;

        public PortalPagesController(IPortalQueries portal, IPortalRecords records, IPortalMediaServerProblems problems, IPortalLibrary library, IPortalNotRequested notRequested, ILocalizationService localization)
        {
            _portal = portal;
            _records = records;
            _problems = problems;
            _library = library;
            _notRequested = notRequested;
            _sorts = new PortalSorts(localization.GetLocalizedString);
        }

        // The page the query asks for; page 1 of the default size when it doesn't say.
        public static PortalPageRequest Asked(int? page, int? pageSize, string sortKey, string sortDirection) =>
            new(page ?? 1, pageSize ?? PortalPageRequest.DefaultSize, sortKey, string.Equals(sortDirection, "descending", StringComparison.OrdinalIgnoreCase));

        [HttpGet("/api/v1/portal/members/{id:int}/requests")]
        [HttpGet("/api/v1/portal/members/requests")]
        [Produces("application/json")]
        public IActionResult MemberRequests(int id, [FromQuery] int? page, [FromQuery] int? pageSize, [FromQuery] string sortKey, [FromQuery] string sortDirection, [FromQuery] RequestState? state, [FromQuery] ContentType? contentType) =>
            _portal.Member(id) is { } member ? Json(PortalPaging.Of(RequestStates.Filter(member.Requests, state, contentType), Asked(page, pageSize, sortKey, sortDirection), _sorts.Requests)) : NotFound();

        [HttpGet("/api/v1/portal/members/{id:int}/following")]
        [HttpGet("/api/v1/portal/members/following")]
        [Produces("application/json")]
        public IActionResult MemberFollowing(int id, [FromQuery] int? page, [FromQuery] int? pageSize, [FromQuery] string sortKey, [FromQuery] string sortDirection, [FromQuery] RequestState? state, [FromQuery] ContentType? contentType) =>
            _portal.Member(id) is { } member ? Json(PortalPaging.Of(RequestStates.Filter(member.Following, state, contentType), Asked(page, pageSize, sortKey, sortDirection), _sorts.Requests)) : NotFound();

        [HttpGet("/api/v1/portal/members/{id:int}/removals")]
        [HttpGet("/api/v1/portal/members/removals")]
        [Produces("application/json")]
        public IActionResult MemberRemovals(int id, [FromQuery] int? page, [FromQuery] int? pageSize) =>
            _portal.Member(id) is { } member ? Json(PortalPaging.Of(member.Removals, Asked(page, pageSize, null, null), PortalSorts.None<PortalRemoval>())) : NotFound();

        [HttpGet("/api/v1/portal/members/{id:int}/history")]
        [HttpGet("/api/v1/portal/members/history")]
        [Produces("application/json")]
        public IActionResult MemberHistory(int id, [FromQuery] int? page, [FromQuery] int? pageSize) =>
            _portal.Member(id) is { } member ? Json(PortalPaging.Of(member.History, Asked(page, pageSize, null, null), PortalSorts.None<PortalEvent>())) : NotFound();

        [HttpGet("/api/v1/portal/requests/{id:int}/timeline")]
        [HttpGet("/api/v1/portal/requests/timeline")]
        [Produces("application/json")]
        public IActionResult RequestTimeline(int id, [FromQuery] int? page, [FromQuery] int? pageSize) =>
            _portal.Request(id) is { } request ? Json(PortalPaging.Of(request.Timeline, Asked(page, pageSize, null, null), PortalSorts.None<PortalEvent>())) : NotFound();

        [HttpGet("/api/v1/portal/requests/{id:int}/followers")]
        [HttpGet("/api/v1/portal/requests/followers")]
        [Produces("application/json")]
        public IActionResult RequestFollowers(int id, [FromQuery] int? page, [FromQuery] int? pageSize, [FromQuery] string sortKey, [FromQuery] string sortDirection) =>
            _portal.Request(id) is { } request ? Json(PortalPaging.Of(request.Followers, Asked(page, pageSize, sortKey, sortDirection), PortalSorts.Followers)) : NotFound();

        [HttpGet("/api/v1/portal/queue/items")]
        [Produces("application/json")]
        public IActionResult QueueItems([FromQuery] int? page, [FromQuery] int? pageSize) =>
            Json(PortalPaging.Of(_portal.Queue(), Asked(page, pageSize, null, null), PortalSorts.None<PortalQueueItem>()));

        [HttpGet("/api/v1/portal/outages/history")]
        [Produces("application/json")]
        public IActionResult OutageHistory([FromQuery] int? page, [FromQuery] int? pageSize) =>
            Json(PortalPaging.Of(_records.Outages().History, Asked(page, pageSize, null, null), PortalSorts.None<PortalOutage>()));

        [HttpGet("/api/v1/portal/media-server/problems")]
        [Produces("application/json")]
        public IActionResult MediaServerProblems([FromQuery] int? page, [FromQuery] int? pageSize, [FromQuery] string sortKey, [FromQuery] string sortDirection, [FromQuery] ContentType? contentType, [FromQuery] bool ignored) =>
            Json(PortalPaging.Of(_problems.Rows(contentType, ignored), Asked(page, pageSize, sortKey, sortDirection), PortalSorts.MediaServerProblems));

        [HttpGet("/api/v1/portal/media-server/problems/{id:int}")]
        [Produces("application/json")]
        public async Task<IActionResult> MediaServerProblem(int id) => await _problems.DetailsAsync(id) is { } details ? Json(details) : NotFound();

        [HttpGet("/api/v1/portal/library/not-requested")]
        [Produces("application/json")]
        public async Task<IActionResult> NotRequested([FromQuery] int? page, [FromQuery] int? pageSize, [FromQuery] string sortKey, [FromQuery] string sortDirection, [FromQuery] ContentType? contentType)
        {
            var found = await _notRequested.TitlesAsync(contentType);

            return Json(PortalPaging.Of(found.Titles, Asked(page, pageSize, sortKey, sortDirection), PortalSorts.NotRequested) with { StillReading = found.StillReading });
        }

        // A title in an app's library, which has no request's page: 404 once the app doesn't have it any more.
        [HttpGet("/api/v1/portal/library/{instanceId:int}/{itemId:int}")]
        [Produces("application/json")]
        public async Task<IActionResult> LibraryTitle(int instanceId, int itemId)
        {
            var page = await _library.PageAsync(instanceId, itemId);

            if (page.Error != null)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = page.Error });
            }

            return page.Value == null ? NotFound() : Json(page.Value);
        }

        [HttpGet("/api/v1/portal/library/{instanceId:int}/{itemId:int}/media-server")]
        [Produces("application/json")]
        public async Task<IActionResult> LibraryTitleOnServer(int instanceId, int itemId) => Json(await _library.ServerLookAsync(instanceId, itemId));

        [HttpGet("/api/v1/portal/access-requests/waiting")]
        [Produces("application/json")]
        public IActionResult WaitingToJoin([FromQuery] int? page, [FromQuery] int? pageSize) =>
            Json(PortalPaging.Of(_records.AccessRequests().Waiting, Asked(page, pageSize, null, null), PortalSorts.None<PortalAccessRequest>()));

        [HttpGet("/api/v1/portal/access-requests/paused")]
        [Produces("application/json")]
        public IActionResult PausedToJoin([FromQuery] int? page, [FromQuery] int? pageSize) =>
            Json(PortalPaging.Of(_records.AccessRequests().Paused, Asked(page, pageSize, null, null), PortalSorts.None<PortalBlocked>()));
    }
}
