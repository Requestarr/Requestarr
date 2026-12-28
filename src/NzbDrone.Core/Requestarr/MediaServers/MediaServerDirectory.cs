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

        // The account that owns the server; null when that can't be told now.
        MediaServerShare OwnerOf(MediaServerProvider provider);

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

        public IReadOnlyList<MediaServerShare> SharesOf(MediaServerProvider provider) =>
            Ask(provider, server => server.Shares()) ?? Array.Empty<MediaServerShare>();

        public MediaServerShare OwnerOf(MediaServerProvider provider) => Ask(provider, server => server.Owner());

        public MediaServerAccount LinkedToAnother(int memberId, MediaServerProvider provider, string username)
        {
            var share = SharesOf(provider).LastOrDefault(s => s.IsFor(username)) ?? OwnerNamed(provider, username);

            return _accounts.Linked().FirstOrDefault(a =>
                a.UserId != memberId && a.Provider == provider &&
                (string.Equals(a.Username, username, StringComparison.OrdinalIgnoreCase) || (share != null && share.IsOf(a))));
        }

        private MediaServerShare OwnerNamed(MediaServerProvider provider, string username) =>
            OwnerOf(provider) is { } owner && owner.IsFor(username) ? owner : null;

        // Null when it isn't connected or doesn't answer.
        private T Ask<T>(MediaServerProvider provider, Func<IMediaServer, T> ask)
            where T : class
        {
            try
            {
                var server = _servers.All().Where(d => d.Enable).Select(d => _servers.GetInstance(d)).FirstOrDefault(s => s.Provider == provider);

                return server == null ? null : ask(server);
            }
            catch (MediaServerException)
            {
                return null;
            }
        }
    }
}
