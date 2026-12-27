using System.Threading.Tasks;
using Requestarr.Core.Audit;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Portal
{
    // "Fix in Plex" on a request's page. Server: whose name the button has; null when there's nothing to put right (no
    // server connected, or nothing downloaded yet). Message: the last thing said about the newest ask, in Discord's words.
    public record PortalMediaServerFixState(string Server, bool IsRunning, bool Succeeded, string Message);

    public interface IPortalMediaServerFix
    {
        PortalMediaServerFixState StateOf(int requestId);

        // Starts it; StateOf says how it's getting on.
        Task<ServiceResult> StartAsync(int requestId, Actor admin);
    }

    public class PortalMediaServerFix : IPortalMediaServerFix
    {
        private readonly IRequestRepository _requests;
        private readonly IMediaServerFixes _fixes;

        public PortalMediaServerFix(IRequestRepository requests, IMediaServerFixes fixes)
        {
            _requests = requests;
            _fixes = fixes;
        }

        public PortalMediaServerFixState StateOf(int requestId)
        {
            if (Downloaded(requestId) is not { } request)
            {
                return new PortalMediaServerFixState(null, false, false, null);
            }

            var latest = _fixes.LatestFor(request.BackendId.Value, request.ExternalItemId.Value);

            return new PortalMediaServerFixState(_fixes.ServerName, latest?.IsOpen == true, latest?.Succeeded == true, latest?.Message);
        }

        public Task<ServiceResult> StartAsync(int requestId, Actor admin) => Downloaded(requestId) is { } request
            ? _fixes.AskAsync(admin, request.ContentType, request.BackendId.Value, request.ExternalItemId.Value)
            : Task.FromResult(ServiceResult.Fail(MediaServerFixText.NothingDownloaded));

        private Request Downloaded(int requestId) =>
            _requests.Find(requestId) is { BackendId: not null, ExternalItemId: not null } request && (request.Status == RequestStatus.Available || request.AvailableSeasons?.Count > 0) ? request : null;
    }
}
