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

    // The connected server's name (as its provider is called), its unlinked users with the members to pick from, and
    // everyone linked. Error: why the server's list couldn't be read (its users then empty).
    public record PortalServerUsers(string Server, IReadOnlyList<PortalServerUser> Users, IReadOnlyList<PortalLinkableMember> Members,
                                    IReadOnlyList<MediaServerLink> Linked, string Error = null);

    public interface IPortalServerUsers
    {
        // Null while no media server is connected.
        PortalServerUsers List();

        // Links the member to the server's account. An account the server already shares keeps that share: no invite.
        ServiceResult Link(int memberId, string username, Actor admin);
    }

    // The media server's users page: everyone shared on the server who isn't a member's account yet, each with the
    // member whose name matches, to link in one go without inviting anyone again; and below them, everyone linked.
    public class PortalServerUsersService : IPortalServerUsers
    {
        private readonly IMediaServerLinks _links;
        private readonly IRequestarrUserRepository _users;
        private readonly IUserIdentityRepository _identities;

        public PortalServerUsersService(IMediaServerLinks links, IRequestarrUserRepository users, IUserIdentityRepository identities)
        {
            _links = links;
            _users = users;
            _identities = identities;
        }

        public PortalServerUsers List()
        {
            if (_links.All() is not { } all)
            {
                return null;
            }

            var members = Linkable(all.Linked);
            var suggested = ServerUserMatching.Suggest(all.Unlinked, members.Select(m => (m.Member.Id, m.Names)).ToList());

            // In the server's order (by name) within each kind of match.
            var users = all.Unlinked
                .Select(s => suggested.TryGetValue(s.Id, out var pick)
                    ? new PortalServerUser(s.Id, s.Username, s.Email, pick.MemberId, pick.Match)
                    : new PortalServerUser(s.Id, s.Username, s.Email, null, ServerUserMatch.None))
                .OrderByDescending(u => u.Match)
                .ToList();

            var linkable = members.Select(m => new PortalLinkableMember(m.Member.Id, m.Member.DisplayName)).ToList();

            return new PortalServerUsers(all.Server, users, linkable, all.Linked, all.Error);
        }

        // A link made here never replaces one: that's what changing it is for.
        public ServiceResult Link(int memberId, string username, Actor admin) =>
            _links.Of(memberId) == null ? _links.Link(memberId, username, admin) : ServiceResult.Fail(MediaServerLinks.AlreadyLinked);

        // Members who can be linked and aren't, and the names they're known by.
        private List<(RequestarrUser Member, IReadOnlyList<string> Names)> Linkable(IReadOnlyList<MediaServerLink> linked)
        {
            var taken = linked.Select(l => l.MemberId).ToHashSet();
            var discordNames = _identities.All()
                .Where(i => i.Provider == UserIdentity.DiscordProvider)
                .GroupBy(i => i.UserId)
                .ToDictionary(g => g.Key, g => g.Select(i => i.Username).ToList());

            return _users.All()
                .Where(u => MediaServerLinks.CanBeLinked(u) && !taken.Contains(u.Id))
                .OrderBy(u => u.DisplayName, StringComparer.OrdinalIgnoreCase)
                .Select(u => (u, (IReadOnlyList<string>)new[] { u.DisplayName }.Concat(discordNames.GetValueOrDefault(u.Id) ?? new List<string>()).ToList()))
                .ToList();
        }
    }
}
