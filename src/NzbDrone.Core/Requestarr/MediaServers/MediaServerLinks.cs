using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Audit;
using Requestarr.Core.Discord;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // A member and the account they're linked to. LosesLibraries: what unlinking does to it (MediaServerAccount). Owner:
    // the account as the server has it when it owns the server, which nothing here changes; null for any other. ShareId and
    // Downloads: its share and whether it may download, as the server says now (All, ChoicesFor); null when it doesn't say.
    public record MediaServerLink(int MemberId, string Member, string Account, bool LosesLibraries, MediaServerShare Owner = null, string ShareId = null, bool? Downloads = null);

    // The connected server's accounts nobody is linked to, its owner's first, and everyone who is linked. Owner: null when
    // the server can't say. Error: why the server's own list couldn't be read (only the owner can then be to match; the
    // links are Requestarr's own). OffersDownloads and DownloadsNote: as the server has them (IMediaServer).
    public record MediaServerLinkList(string Server, MediaServerShare Owner, IReadOnlyList<MediaServerShare> Unlinked, IReadOnlyList<MediaServerLink> Linked, string Error,
                                      bool OffersDownloads = false, string DownloadsNote = null);

    // One member's link (null for none) and the accounts it can be changed to: those with a name to link by.
    public record MemberLinkChoices(string Server, MediaServerLink Link, IReadOnlyList<MediaServerShare> Accounts, string Error);

    // Which account on the media server is which member's, for an admin: matched, changed and undone, the same from the
    // server's users page, a member's page and their card in Discord. The shares follow (MediaServerSharing).
    public interface IMediaServerLinks
    {
        // Null while no media server is connected.
        MediaServerLinkList All();

        MemberLinkChoices ChoicesFor(int memberId);

        // Their link, with what the server says of it; null for none.
        MediaServerLink Of(int memberId);

        // Whether they have one, without asking the server.
        bool IsLinked(int memberId);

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

        public const string AlreadyLinked = "That member is already linked.";

        private const string NotConnected = "No media server is connected.";
        private const string NotLinked = "That member isn't linked to an account.";
        private const string CantBeLinked = "That member isn't onboarded, so they can't be linked.";

        private readonly IMediaServerFactory _servers;
        private readonly IMediaServerConnections _connections;
        private readonly IMediaServerDirectory _directory;
        private readonly IMediaServerAccountRepository _accounts;
        private readonly IRequestarrUserRepository _users;
        private readonly IUserIdentityRepository _identities;
        private readonly IUserManagementService _members;
        private readonly IPanelService _panels;
        private readonly IAuditService _audit;
        private readonly IEventAggregator _events;

        public MediaServerLinks(IMediaServerFactory servers,
                                IMediaServerConnections connections,
                                IMediaServerDirectory directory,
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
            _directory = directory;
            _accounts = accounts;
            _users = users;
            _identities = identities;
            _members = members;
            _panels = panels;
            _audit = audit;
            _events = events;
        }

        // Every member as the Members page has them: an admin who never needed a channel of their own is one too.
        public static bool CanBeLinked(RequestarrUser user) => user.Status is UserStatus.Active or UserStatus.Suspended;

        public MediaServerLinkList All()
        {
            if (Connected() is not { } server)
            {
                return null;
            }

            var accounts = _accounts.Linked().Where(a => a.Provider == server.Provider).ToList();
            var names = _users.All().ToDictionary(u => u.Id, u => u.DisplayName);
            IReadOnlyList<MediaServerShare> shares = Array.Empty<MediaServerShare>();
            string error = null;

            try
            {
                shares = server.Shares();
            }
            catch (MediaServerException ex)
            {
                error = ex.Message;
            }

            var owner = _directory.OwnerOf(server.Provider);
            var linked = accounts
                .Where(a => names.ContainsKey(a.UserId.Value))
                .Select(a => WithShare(LinkOf(a, names[a.UserId.Value], owner, () => shares), ShareOf(a, shares)))
                .OrderBy(l => l.Account, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new MediaServerLinkList(server.Provider.ToString(), owner, ToMatch(shares, owner, accounts), linked, error, server.OffersDownloads, server.DownloadsNote);
        }

        public MemberLinkChoices ChoicesFor(int memberId)
        {
            if (All() is not { } all)
            {
                return new MemberLinkChoices(ServerFor(memberId), Of(memberId), Array.Empty<MediaServerShare>(), NotConnected);
            }

            var link = all.Linked.FirstOrDefault(l => l.MemberId == memberId) ?? Of(memberId);

            return new MemberLinkChoices(ServerFor(memberId), link, all.Unlinked.Where(a => a.Unnamed == null).ToList(), all.Error);
        }

        public MediaServerLink Of(int memberId) =>
            AccountOf(memberId) is { } account && _users.Find(memberId) is { } user ? LinkOf(account, user.DisplayName) : null;

        public bool IsLinked(int memberId) => AccountOf(memberId) != null;

        public string ServerFor(int memberId) =>
            ProviderFor(memberId)?.ToString();

        public ServiceResult Link(int memberId, string username, Actor admin)
        {
            if (ProviderFor(memberId) is not { } provider)
            {
                return ServiceResult.Fail(NotConnected);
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

            var link = LinkOf(account, user.DisplayName);

            // Nobody's from now on, and deleted once the server has let its share go, which can wait until it answers.
            account.UserId = null;
            _accounts.SetFields(account, a => a.UserId);
            _audit.Record(admin, UnlinkAction, "user", user.Id.ToString(), $"{account.Provider} {account.Username}");
            AfterUnlink(user);

            return ServiceResult.Ok(DiscordText.MediaServerUnlinked(account.Username, !link.LosesLibraries));
        }

        private void AfterUnlink(RequestarrUser user)
        {
            _panels.RefreshUserPanelAsync(user).GetAwaiter().GetResult();
            _events.PublishEvent(new MediaServerUnlinkedEvent(user.Id));
        }

        private IMediaServer Connected() => _servers.FirstConnected();

        private MediaServerProvider? ProviderFor(int memberId) =>
            AccountOf(memberId)?.Provider ?? _connections.ToLinkOn();

        private MediaServerAccount AccountOf(int memberId) => _accounts.GetForUser(memberId).FirstOrDefault();

        private MediaServerLink LinkOf(MediaServerAccount account, string member) =>
            LinkOf(account, member, _directory.OwnerOf(account.Provider), () => _directory.SharesOf(account.Provider));

        // The account's own share: not the one of the account the member was linked to before.
        private static MediaServerShare ShareOf(MediaServerAccount account, IReadOnlyList<MediaServerShare> shares) =>
            shares.FirstOrDefault(s => s.IsFor(account.Username) || (account.HasOwnShare() && s.Id == account.RemoteShareId));

        private static MediaServerLink WithShare(MediaServerLink link, MediaServerShare share) =>
            share == null || link.Owner != null ? link : link with { ShareId = share.Id, Downloads = share.Downloads };

        // While the server can't say who owns it, an account that did still does.
        private static MediaServerLink LinkOf(MediaServerAccount account, string member, MediaServerShare owner, Func<IReadOnlyList<MediaServerShare>> shares)
        {
            var own = owner ?? (account.WasOwner() ? new MediaServerShare(account.OwnerId, account.Username, string.Empty) { OwnsServer = true } : null);

            return own?.IsOf(account) == true
                ? new(account.UserId.Value, member, account.Username, false, own)
                : new(account.UserId.Value, member, account.Username, LosesLibraries(account, shares));
        }

        // What unlinking does to the account. One whose own share is still to follow the link keeps what the server
        // already shares with it, if anything.
        private static bool LosesLibraries(MediaServerAccount account, Func<IReadOnlyList<MediaServerShare>> shares) =>
            account.HasOwnShare() ? account.LosesLibraries() : !shares().Any(s => s.IsFor(account.Username));

        // The owner, then everyone the server is shared with, who's nobody's account; those without a name last. A share about
        // to end with its link isn't one to pick.
        private List<MediaServerShare> ToMatch(IReadOnlyList<MediaServerShare> shares, MediaServerShare owner, List<MediaServerAccount> linked)
        {
            var ending = _accounts.Unlinked().Where(a => a.LosesLibraries()).Select(a => a.RemoteShareId).ToHashSet();

            return shares
                .Where(s => !ending.Contains(s.Id))
                .Concat(owner == null ? Array.Empty<MediaServerShare>() : new[] { owner })
                .Where(s => !linked.Any(s.IsOf))
                .OrderByDescending(s => s.OwnsServer)
                .ThenBy(s => s.Unnamed != null)
                .ThenBy(s => s.Unnamed ?? s.Account, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private ulong? DiscordId(int memberId) =>
            ulong.TryParse(_identities.GetForUser(memberId).FirstOrDefault(i => i.Provider == UserIdentity.DiscordProvider)?.ExternalId, out var id) ? id : null;
    }
}
