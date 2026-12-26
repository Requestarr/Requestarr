using System;
using System.Collections.Generic;
using System.Linq;

namespace Requestarr.Core.MediaServers
{
    // Whose account is whose, by the server's own list as well as Requestarr's links. A server that can't be reached now
    // lists nobody: linking works without it, and the share follows later.
    public interface IMediaServerDirectory
    {
        IReadOnlyList<MediaServerShare> SharesOf(MediaServerProvider provider);

        // Another member's link to the same account, under this name or, as the server lists it, its other one; or null.
        MediaServerAccount LinkedToAnother(int memberId, MediaServerProvider provider, string username);
    }

    public class MediaServerDirectory : IMediaServerDirectory
    {
        private readonly IMediaServerFactory _servers;
        private readonly IMediaServerAccountRepository _accounts;

        public MediaServerDirectory(IMediaServerFactory servers, IMediaServerAccountRepository accounts)
        {
            _servers = servers;
            _accounts = accounts;
        }

        public IReadOnlyList<MediaServerShare> SharesOf(MediaServerProvider provider)
        {
            try
            {
                var server = _servers.All().Where(d => d.Enable).Select(d => _servers.GetInstance(d)).FirstOrDefault(s => s.Provider == provider);

                return server?.Shares() ?? Array.Empty<MediaServerShare>();
            }
            catch (MediaServerException)
            {
                return Array.Empty<MediaServerShare>();
            }
        }

        public MediaServerAccount LinkedToAnother(int memberId, MediaServerProvider provider, string username)
        {
            var share = SharesOf(provider).LastOrDefault(s => s.IsFor(username));

            return _accounts.Linked().FirstOrDefault(a =>
                a.UserId != memberId && a.Provider == provider &&
                (string.Equals(a.Username, username, StringComparison.OrdinalIgnoreCase) || (share != null && share.IsOf(a))));
        }
    }
}
