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

    // Someone the media server is shared with, or who owns it, who isn't linked to a member: their account, and the member
    // suggested. Id: their share's. Unnamed: what's known of one with no name or email, who can't be linked; null for any
    // other. Downloads: whether they may download, as the server says now; null when it doesn't say.
    public record PortalServerUser(string Id, string Username, string Email, int? MemberId, ServerUserMatch Match, bool OwnsServer = false, string Unnamed = null, bool? Downloads = null);

    // A member who can be linked and has no account on the server yet.
    public record PortalLinkableMember(int Id, string Name);

    // The connected server's name (as its provider is called), its unlinked users with the members to pick from, and
    // everyone linked. OwnerKnown: whether the server said who owns it. Error: why the server's list couldn't be read.
    // OffersDownloads and DownloadsNote: whether each person has a download switch, and what to know beside them.
    public record PortalServerUsers(string Server, bool OwnerKnown, IReadOnlyList<PortalServerUser> Users, IReadOnlyList<PortalLinkableMember> Members,
                                    IReadOnlyList<MediaServerLink> Linked, string Error = null, bool OffersDownloads = false, string DownloadsNote = null);

    public interface IPortalServerUsers
    {
        // Null while no media server is connected.
        PortalServerUsers List();

        // Links the member to the server's account. An account the server already shares keeps that share: no invite.
        ServiceResult Link(int memberId, string username, Actor admin);
    }

    // The media server's users page: its owner and everyone it's shared with who isn't a member's account yet, each with the
    // member whose name matches, to link in one go without inviting anyone again; the members without an account; and
    // everyone linked.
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

            // The owner first; the rest in the server's order (by name) within each kind of match.
            var users = all.Unlinked
                .Select(s => suggested.TryGetValue(s.Id, out var pick)
                    ? new PortalServerUser(s.Id, s.Username, s.Email, pick.MemberId, pick.Match, s.OwnsServer, Downloads: s.Downloads)
                    : new PortalServerUser(s.Id, s.Username, s.Email, null, ServerUserMatch.None, s.OwnsServer, s.Unnamed, s.Downloads))
                .OrderByDescending(u => u.OwnsServer)
                .ThenByDescending(u => u.Match)
                .ToList();

            var linkable = members.Select(m => new PortalLinkableMember(m.Member.Id, m.Member.DisplayName)).ToList();

            var isOwnerKnown = all.Owner != null || all.Linked.Any(l => l.Owner != null);

            return new PortalServerUsers(all.Server, isOwnerKnown, users, linkable, all.Linked, all.Error, all.OffersDownloads, all.DownloadsNote);
        }

        // A link made here never replaces one: that's what changing it is for.
        public ServiceResult Link(int memberId, string username, Actor admin) =>
            _links.IsLinked(memberId) ? ServiceResult.Fail(MediaServerLinks.AlreadyLinked) : _links.Link(memberId, username, admin);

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
