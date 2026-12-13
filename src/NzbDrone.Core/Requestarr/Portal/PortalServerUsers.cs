using System;
using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Audit;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Users;

namespace Requestarr.Core.Portal
{
    // Why a member is suggested for one of the server's users: the same name, a close one, or none found.
    public enum ServerUserMatch
    {
        None,
        Close,
        Same
    }

    // Someone the media server is shared with who isn't linked to a member: their account, and the member suggested.
    public record PortalServerUser(string Id, string Username, string Email, int? MemberId, ServerUserMatch Match);

    // A member who can be linked: onboarded, not removed, with no account on the server yet.
    public record PortalLinkableMember(int Id, string Name);

    // The connected server's name (as its provider is called) with its unlinked users and the members to pick from.
    // Error: why the server's list couldn't be read (its users then empty).
    public record PortalServerUsers(string Server, IReadOnlyList<PortalServerUser> Users, IReadOnlyList<PortalLinkableMember> Members, string Error = null);

    public interface IPortalServerUsers
    {
        // Null while no media server is connected.
        PortalServerUsers List();

        // Links the member to the server's account. An account the server already shares keeps that share: no invite.
        ServiceResult Link(int memberId, string username, Actor admin);
    }

    // The media server's users page: everyone shared on the server who isn't a member's account yet, each with the
    // member whose name matches, to link in one go without inviting anyone again.
    public class PortalServerUsersService : IPortalServerUsers
    {
        private readonly IMediaServerFactory _servers;
        private readonly IMediaServerAccountRepository _accounts;
        private readonly IRequestarrUserRepository _users;
        private readonly IUserIdentityRepository _identities;
        private readonly IPortalMemberActions _members;

        public PortalServerUsersService(IMediaServerFactory servers,
                                        IMediaServerAccountRepository accounts,
                                        IRequestarrUserRepository users,
                                        IUserIdentityRepository identities,
                                        IPortalMemberActions members)
        {
            _servers = servers;
            _accounts = accounts;
            _users = users;
            _identities = identities;
            _members = members;
        }

        public PortalServerUsers List()
        {
            if (Connected() is not { } server)
            {
                return null;
            }

            IReadOnlyList<MediaServerShare> shares;

            try
            {
                shares = server.Shares();
            }
            catch (MediaServerException ex)
            {
                return new PortalServerUsers(server.Provider.ToString(), Array.Empty<PortalServerUser>(), Array.Empty<PortalLinkableMember>(), ex.Message);
            }

            var linked = _accounts.All().Where(a => a.Provider == server.Provider).ToList();

            // Linked by name or email, or by the share itself (its account renamed on the server since).
            var unlinked = shares.Where(s => !linked.Any(a => s.IsFor(a.Username) || s.Id == a.RemoteShareId)).ToList();
            var members = Linkable(linked);
            var suggested = ServerUserMatching.Suggest(unlinked, members.Select(m => (m.Member.Id, m.Names)).ToList());

            var users = unlinked
                .Select(s => suggested.TryGetValue(s.Id, out var pick)
                    ? new PortalServerUser(s.Id, s.Username, s.Email, pick.MemberId, pick.Match)
                    : new PortalServerUser(s.Id, s.Username, s.Email, null, ServerUserMatch.None))
                .OrderByDescending(u => u.Match)
                .ThenBy(u => Shown(u), StringComparer.OrdinalIgnoreCase)
                .ToList();

            var linkable = members.Select(m => new PortalLinkableMember(m.Member.Id, m.Member.DisplayName)).ToList();

            return new PortalServerUsers(server.Provider.ToString(), users, linkable);
        }

        public ServiceResult Link(int memberId, string username, Actor admin)
        {
            if (Connected() is not { } server)
            {
                return ServiceResult.Fail("No media server is connected.");
            }

            // A link made here never replaces one: the member's page changes it.
            return _accounts.Find(memberId, server.Provider) == null
                ? _members.LinkMediaServer(memberId, server.Provider, username, admin)
                : ServiceResult.Fail("That member is already linked.");
        }

        private static string Shown(PortalServerUser user) => string.IsNullOrEmpty(user.Username) ? user.Email : user.Username;

        private IMediaServer Connected() =>
            _servers.All()
                .Where(d => d.Enable)
                .Select(d => _servers.GetInstance(d))
                .FirstOrDefault();

        // Onboarded members, removed ones aside, with no account on this server, and the names they're known by.
        private List<(RequestarrUser Member, IReadOnlyList<string> Names)> Linkable(List<MediaServerAccount> linked)
        {
            var taken = linked.Select(a => a.UserId).ToHashSet();
            var discordNames = _identities.All()
                .Where(i => i.Provider == UserIdentity.DiscordProvider)
                .GroupBy(i => i.UserId)
                .ToDictionary(g => g.Key, g => g.Select(i => i.Username).ToList());

            return _users.All()
                .Where(u => u.Status != UserStatus.Removed && u.PrivateChannelId != null && !taken.Contains(u.Id))
                .OrderBy(u => u.DisplayName, StringComparer.OrdinalIgnoreCase)
                .Select(u => (u, (IReadOnlyList<string>)new[] { u.DisplayName }.Concat(discordNames.GetValueOrDefault(u.Id) ?? new List<string>()).ToList()))
                .ToList();
        }
    }
}
