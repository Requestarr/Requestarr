using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Audit;
using Requestarr.Core.Discord;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // A member and the account they're linked to. LosesLibraries: what unlinking does to it (MediaServerAccount).
    public record MediaServerLink(int MemberId, string Member, string Account, bool LosesLibraries);

    // The connected server's accounts nobody is linked to, and everyone who is linked. Error: why the server's own list
    // couldn't be read (its accounts then empty; the links are Requestarr's own).
    public record MediaServerLinkList(string Server, IReadOnlyList<MediaServerShare> Unlinked, IReadOnlyList<MediaServerLink> Linked, string Error);

    // One member's link (null for none) and the accounts it can be changed to.
    public record MemberLinkChoices(string Server, MediaServerLink Link, IReadOnlyList<MediaServerShare> Accounts, string Error);

    // Which account on the media server is which member's, for an admin: matched, changed and undone, the same from the
    // server's users page, a member's page and their card in Discord. The shares follow (MediaServerSharing).
    public interface IMediaServerLinks
    {
        // Null while no media server is connected.
        MediaServerLinkList All();

        MemberLinkChoices ChoicesFor(int memberId);

        // Their link as Requestarr has it, without asking the server; null for none.
        MediaServerLink Of(int memberId);

        // The server a member's link is on, or could be on: null with none connected and no link.
        string ServerFor(int memberId);

        // Links the member to the account, instead of the one they had. An account the server already shares keeps that
        // share; any other gets an invite.
        ServiceResult Link(int memberId, string username, Actor admin);

        // Gives a member's link to another member. The account keeps its share, and nobody is invited.
        ServiceResult Move(int memberId, int toMemberId, Actor admin);

        ServiceResult Unlink(int memberId, Actor admin);
    }

    public class MediaServerLinks : IMediaServerLinks
    {
        public const string RelinkAction = "mediaserver.relink";
        public const string UnlinkAction = "mediaserver.unlink";

        private const string NotConnected = "No media server is connected.";
        private const string NotLinked = "That member isn't linked to an account.";
        private const string AlreadyLinked = "That member is already linked.";
        private const string CantBeLinked = "That member has no channel in Requestarr, so they can't be linked.";

        private readonly IMediaServerFactory _servers;
        private readonly IMediaServerConnections _connections;
        private readonly IMediaServerAccountRepository _accounts;
        private readonly IRequestarrUserRepository _users;
        private readonly IUserIdentityRepository _identities;
        private readonly IUserManagementService _members;
        private readonly IPanelService _panels;
        private readonly IAuditService _audit;
        private readonly IEventAggregator _events;

        public MediaServerLinks(IMediaServerFactory servers,
                                IMediaServerConnections connections,
                                IMediaServerAccountRepository accounts,
                                IRequestarrUserRepository users,
                                IUserIdentityRepository identities,
                                IUserManagementService members,
                                IPanelService panels,
                                IAuditService audit,
                                IEventAggregator events)
        {
            _servers = servers;
            _connections = connections;
            _accounts = accounts;
            _users = users;
            _identities = identities;
            _members = members;
            _panels = panels;
            _audit = audit;
            _events = events;
        }

        // Onboarded and not removed: only they have a channel to hear about their account in.
        public static bool CanBeLinked(RequestarrUser user) => user.Status != UserStatus.Removed && user.PrivateChannelId != null;

        public MediaServerLinkList All()
        {
            if (Connected() is not { } server)
            {
                return null;
            }

            var accounts = _accounts.Linked().Where(a => a.Provider == server.Provider).ToList();
            var names = _users.All().ToDictionary(u => u.Id, u => u.DisplayName);
            var linked = accounts
                .Where(a => names.ContainsKey(a.UserId.Value))
                .Select(a => LinkOf(a, names[a.UserId.Value]))
                .OrderBy(l => l.Account, StringComparer.OrdinalIgnoreCase)
                .ToList();

            try
            {
                return new MediaServerLinkList(server.Provider.ToString(), ToMatch(server, accounts), linked, null);
            }
            catch (MediaServerException ex)
            {
                return new MediaServerLinkList(server.Provider.ToString(), Array.Empty<MediaServerShare>(), linked, ex.Message);
            }
        }

        public MemberLinkChoices ChoicesFor(int memberId)
        {
            var all = All();

            return new MemberLinkChoices(ServerFor(memberId), Of(memberId), all?.Unlinked ?? Array.Empty<MediaServerShare>(), all == null ? NotConnected : all.Error);
        }

        public MediaServerLink Of(int memberId) =>
            AccountOf(memberId) is { } account && _users.Find(memberId) is { } user ? LinkOf(account, user.DisplayName) : null;

        public string ServerFor(int memberId) =>
            (AccountOf(memberId)?.Provider ?? ConnectedProvider())?.ToString();

        public ServiceResult Link(int memberId, string username, Actor admin)
        {
            if ((AccountOf(memberId)?.Provider ?? ConnectedProvider()) is not { } provider)
            {
                return ServiceResult.Fail(NotConnected);
            }

            if (LinkedToAnother(memberId, provider, username?.Trim()) is { } other)
            {
                return ServiceResult.Fail(DiscordText.AccountLinkedToAnother(other.Account, other.Member));
            }

            return DiscordId(memberId) is { } discordId
                ? _members.LinkMediaServer(discordId, provider, username, admin)
                : ServiceResult.Fail(CantBeLinked);
        }

        public ServiceResult Move(int memberId, int toMemberId, Actor admin)
        {
            if (AccountOf(memberId) is not { } account || _users.Find(memberId) is not { } from)
            {
                return ServiceResult.Fail(NotLinked);
            }

            if (_users.Find(toMemberId) is not { } to || !CanBeLinked(to))
            {
                return ServiceResult.Fail(CantBeLinked);
            }

            if (AccountOf(toMemberId) != null)
            {
                return ServiceResult.Fail(AlreadyLinked);
            }

            // The same record, with its share and the libraries that were the account's own: only whose it is changes.
            account.UserId = to.Id;
            _accounts.SetFields(account, a => a.UserId);

            var name = $"{account.Provider} {account.Username}";
            _audit.Record(admin, UnlinkAction, "user", from.Id.ToString(), $"{name}, now {to.DisplayName}'s");
            _audit.Record(admin, RelinkAction, "user", to.Id.ToString(), $"{name}, was {from.DisplayName}'s");
            AfterUnlink(from);
            _panels.RefreshUserPanelAsync(to).GetAwaiter().GetResult();
            _events.PublishEvent(new MediaServerLinkedEvent(to.Id));

            return ServiceResult.Ok(DiscordText.MediaServerLinked(to.DisplayName, account.Username));
        }

        public ServiceResult Unlink(int memberId, Actor admin)
        {
            if (AccountOf(memberId) is not { } account || _users.Find(memberId) is not { } user)
            {
                return ServiceResult.Fail(NotLinked);
            }

            // Nobody's from now on, and deleted once the server has let its share go, which can wait until it answers.
            account.UserId = null;
            _accounts.SetFields(account, a => a.UserId);
            _audit.Record(admin, UnlinkAction, "user", user.Id.ToString(), $"{account.Provider} {account.Username}");
            AfterUnlink(user);

            return ServiceResult.Ok(DiscordText.MediaServerUnlinked(account.Username, IsStillShared(account)));
        }

        private void AfterUnlink(RequestarrUser user)
        {
            _panels.RefreshUserPanelAsync(user).GetAwaiter().GetResult();
            _events.PublishEvent(new MediaServerUnlinkedEvent(user.Id));
        }

        private IMediaServer Connected() =>
            _servers.All()
                .Where(d => d.Enable)
                .Select(d => _servers.GetInstance(d))
                .FirstOrDefault();

        private MediaServerProvider? ConnectedProvider() =>
            _connections.Connected().Select(p => (MediaServerProvider?)p).FirstOrDefault();

        private MediaServerAccount AccountOf(int memberId) => _accounts.GetForUser(memberId).FirstOrDefault();

        private static MediaServerLink LinkOf(MediaServerAccount account, string member) =>
            new(account.UserId.Value, member, account.Username, account.LosesLibraries());

        // Everyone the server is shared with who's nobody's account. Linked by name or email, or by the share itself (its
        // account renamed on the server since). A share about to end with its link isn't one to pick.
        private List<MediaServerShare> ToMatch(IMediaServer server, List<MediaServerAccount> linked)
        {
            var ending = _accounts.Unlinked().Where(a => a.LosesLibraries()).Select(a => a.RemoteShareId).ToHashSet();

            return server.Shares()
                .Where(s => !ending.Contains(s.Id) && !linked.Any(a => IsShareOf(s, a)))
                .OrderBy(s => s.Account, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static bool IsShareOf(MediaServerShare share, MediaServerAccount account) =>
            share.IsFor(account.Username) || share.Id == account.RemoteShareId;

        // Another member linked to the same account, under this name or, as the server lists it, its other one.
        private MediaServerLink LinkedToAnother(int memberId, MediaServerProvider provider, string username)
        {
            var share = SharesOf(provider).LastOrDefault(s => s.IsFor(username));
            var account = _accounts.Linked().FirstOrDefault(a =>
                a.UserId != memberId && a.Provider == provider &&
                (string.Equals(a.Username, username, StringComparison.OrdinalIgnoreCase) || (share != null && IsShareOf(share, a))));

            return account == null ? null : Of(account.UserId.Value);
        }

        // A server that can't be reached now lists nobody here: linking works without it, and its share follows later.
        private IReadOnlyList<MediaServerShare> SharesOf(MediaServerProvider provider)
        {
            try
            {
                return Connected() is { } server && server.Provider == provider ? server.Shares() : Array.Empty<MediaServerShare>();
            }
            catch (MediaServerException)
            {
                return Array.Empty<MediaServerShare>();
            }
        }

        // Whether the server is still shared with an account once it's unlinked, so it's back among those to match.
        private bool IsStillShared(MediaServerAccount account) =>
            account.RemoteShareId == null ? SharesOf(account.Provider).Any(s => s.IsFor(account.Username)) : !account.LosesLibraries();

        private ulong? DiscordId(int memberId) =>
            ulong.TryParse(_identities.GetForUser(memberId).FirstOrDefault(i => i.Provider == UserIdentity.DiscordProvider)?.ExternalId, out var id) ? id : null;
    }
}
