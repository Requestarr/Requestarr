using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Audit;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // Who may download from the connected media server, changed by an admin for one person or turned off for everyone. The
    // server keeps the setting; Requestarr only records who changed it, for whom and to what.
    public interface IMediaServerDownloads
    {
        ServiceResult Set(string shareId, bool allowed, Actor admin);

        // Everyone who may download now. One the server refuses doesn't stop the rest: the answer names each.
        ServiceResult TurnOffForEveryone(Actor admin);
    }

    public class MediaServerDownloads : IMediaServerDownloads
    {
        public const string SetAction = "mediaserver.downloads";

        private const string NotOffered = "The media server doesn't offer that.";

        private readonly IMediaServerFactory _servers;
        private readonly IMediaServerAccountRepository _accounts;
        private readonly IAuditService _audit;

        public MediaServerDownloads(IMediaServerFactory servers, IMediaServerAccountRepository accounts, IAuditService audit)
        {
            _servers = servers;
            _accounts = accounts;
            _audit = audit;
        }

        public ServiceResult Set(string shareId, bool allowed, Actor admin)
        {
            if (Offering() is not { } server)
            {
                return ServiceResult.Fail(NotOffered);
            }

            try
            {
                if (server.Shares().FirstOrDefault(s => s.Id == shareId) is not { } share)
                {
                    return ServiceResult.Fail(MediaServerText.NoAccessNow);
                }

                Set(server, share, allowed, admin);

                return ServiceResult.Ok(MediaServerText.DownloadsSet(NameOf(share), allowed));
            }
            catch (MediaServerException ex)
            {
                return ServiceResult.Fail(ex.Message);
            }
        }

        public ServiceResult TurnOffForEveryone(Actor admin)
        {
            if (Offering() is not { } server)
            {
                return ServiceResult.Fail(NotOffered);
            }

            IReadOnlyList<MediaServerShare> allowed;

            try
            {
                allowed = server.Shares().Where(s => s.Downloads == true).ToList();
            }
            catch (MediaServerException ex)
            {
                return ServiceResult.Fail(ex.Message);
            }

            var failed = new List<string>();

            foreach (var share in allowed)
            {
                try
                {
                    Set(server, share, false, admin);
                }
                catch (MediaServerException ex)
                {
                    failed.Add($"{NameOf(share)}: {ex.Message}");
                }
            }

            ForgetAllowed();

            var done = MediaServerText.DownloadsOffFor(allowed.Count - failed.Count);

            return failed.Count == 0 ? ServiceResult.Ok(done) : ServiceResult.Fail($"{done} Not changed: {string.Join(" ", failed)}");
        }

        // Someone suspended gets their share back as it was, but not with downloads after this.
        private void ForgetAllowed()
        {
            foreach (var account in _accounts.Linked().Where(a => a.Downloads == true))
            {
                account.Downloads = false;
                _accounts.SetFields(account, a => a.Downloads);
            }
        }

        private IMediaServer Offering() => _servers.FirstConnected() is { OffersDownloads: true } server ? server : null;

        // In the member's own history when the account is one's, otherwise in the server's.
        private void Set(IMediaServer server, MediaServerShare share, bool allowed, Actor admin)
        {
            server.SetDownloads(share, allowed);

            var member = _accounts.Linked().FirstOrDefault(a => a.Provider == server.Provider && share.IsOf(a))?.UserId;
            var (kind, id) = member is { } userId ? ("user", userId) : ("mediaserver", server.Definition.Id);

            _audit.Record(admin, SetAction, kind, id.ToString(), $"{server.Provider} {NameOf(share)}: {MediaServerText.OnOrOff(allowed)}");
        }

        private static string NameOf(MediaServerShare share) => share.Unnamed ?? share.Account;
    }
}
