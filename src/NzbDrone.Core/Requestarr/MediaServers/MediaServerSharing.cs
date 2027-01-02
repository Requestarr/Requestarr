using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Common.Messaging;
using NzbDrone.Core.Datastore.Events;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.ThingiProvider.Events;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // A member's media server account was linked, or relinked to another account: their share follows.
    public class MediaServerLinkedEvent : IEvent
    {
        public MediaServerLinkedEvent(int userId)
        {
            UserId = userId;
        }

        public int UserId { get; }
    }

    // A member's media server account was unlinked, or given to another member.
    public class MediaServerUnlinkedEvent : IEvent
    {
        public MediaServerUnlinkedEvent(int userId)
        {
            UserId = userId;
        }

        public int UserId { get; }
    }

    // The scheduled retry of the shares whose last update failed, and of those of unlinked accounts still to let go.
    public class MediaServerShareCheckCommand : Command
    {
        public override bool SendUpdatesToClient => false;
    }

    // Keeps each linked member's share on the media server in step with them: every library of a type their access allows
    // (needs approval or automatic) while they're active, nothing while they're suspended or removed. It follows every
    // change to a member, their access, their link or the library mapping. An unlinked account's share is let go: it
    // goes back to the libraries it had before Requestarr, or ends when Requestarr made it. The account that owns the
    // server has every library and no share: nothing is ever sent about it. A failed update never holds up the change that
    // caused it: it's logged, kept on the account and tried again by the scheduled check.
    public interface IMediaServerSharing
    {
        Task SyncAsync(int userId);
    }

    public class MediaServerSharing : IMediaServerSharing,
                                      IHandleAsync<ModelEvent<UserMediaAccess>>,
                                      IHandleAsync<ModelEvent<RequestarrUser>>,
                                      IHandleAsync<MediaServerLinkedEvent>,
                                      IHandleAsync<MediaServerUnlinkedEvent>,
                                      IHandleAsync<ProviderAddedEvent<IMediaServer>>,
                                      IHandleAsync<ProviderUpdatedEvent<IMediaServer>>,
                                      IExecute<MediaServerShareCheckCommand>,
                                      IExecute<MediaServerInviteCheckCommand>
    {
        public const string InviteAction = "mediaserver.invite";
        public const string ShareAction = "mediaserver.share";
        public const string UnshareAction = "mediaserver.unshare";
        public const string FailedAction = "mediaserver.share.failed";

        // One update at a time, so two changes close together never invite the same account twice.
        private readonly SemaphoreSlim _lock = new(1, 1);

        // The latest change to each member still settling, numbered in the order they came.
        private readonly ConcurrentDictionary<int, long> _settling = new();

        private readonly IMediaServerAccountRepository _accounts;
        private readonly IRequestarrUserRepository _users;
        private readonly IUserMediaAccessRepository _access;
        private readonly IMediaServerFactory _servers;
        private readonly IMediaServerInvites _invites;
        private readonly IBackendService _backends;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IGuildSetupService _guildSetup;
        private readonly IAuditService _audit;
        private readonly Logger _logger;
        private long _changes;

        public MediaServerSharing(IMediaServerAccountRepository accounts,
                                  IRequestarrUserRepository users,
                                  IUserMediaAccessRepository access,
                                  IMediaServerFactory servers,
                                  IMediaServerInvites invites,
                                  IBackendService backends,
                                  IDiscordGuildGateway gateway,
                                  IGuildSetupService guildSetup,
                                  IAuditService audit,
                                  Logger logger)
        {
            _accounts = accounts;
            _users = users;
            _access = access;
            _servers = servers;
            _invites = invites;
            _backends = backends;
            _gateway = gateway;
            _guildSetup = guildSetup;
            _audit = audit;
            _logger = logger;
        }

        // Changes to one member come in bursts (a save in the web app sets each type's access in turn): the share follows
        // once they've settled, so a passing state, every type off for a moment, never ends a share the member accepted.
        public TimeSpan QuietPeriod { get; set; } = TimeSpan.FromSeconds(5);

        public async Task SyncAsync(int userId)
        {
            await _lock.WaitAsync();

            try
            {
                if (_users.Find(userId) is not { } user)
                {
                    return;
                }

                foreach (var account in _accounts.GetForUser(userId))
                {
                    await SyncAccountAsync(user, account);
                }
            }
            finally
            {
                _lock.Release();
            }
        }

        public void HandleAsync(ModelEvent<UserMediaAccess> message) => Sync(message.Model?.UserId);

        public void HandleAsync(ModelEvent<RequestarrUser> message) => Sync(message.Model?.Id);

        public void HandleAsync(MediaServerLinkedEvent message) => Sync(message.UserId);

        public void HandleAsync(MediaServerUnlinkedEvent message) => LetGoOfUnlinked();

        // A media server connected, or its library mapping changed: everyone linked to it.
        public void HandleAsync(ProviderAddedEvent<IMediaServer> message) => SyncAll(_accounts.Linked());

        public void HandleAsync(ProviderUpdatedEvent<IMediaServer> message) => SyncAll(_accounts.Linked());

        public void Execute(MediaServerShareCheckCommand message)
        {
            LetGoOfUnlinked();

            // A move to another account that was cut short left no error.
            SyncAll(_accounts.Linked().Where(a => a.ShareError != null || a.IsMoving()));
        }

        // With the lock held: a share changing meanwhile would put the account back to waiting, and they'd be told twice.
        public void Execute(MediaServerInviteCheckCommand message)
        {
            _lock.Wait();

            try
            {
                _invites.CheckAsync().GetAwaiter().GetResult();
            }
            finally
            {
                _lock.Release();
            }
        }

        private void Sync(int? userId)
        {
            // Most saved members have no media server account: they never wait for the lock.
            if (userId is not { } id || !_accounts.GetForUser(id).Any())
            {
                return;
            }

            var change = Interlocked.Increment(ref _changes);
            _settling[id] = change;
            Thread.Sleep(QuietPeriod);

            // A later change to the same member syncs instead.
            if (_settling.TryRemove(new KeyValuePair<int, long>(id, change)))
            {
                SyncAsync(id).GetAwaiter().GetResult();
            }
        }

        private void SyncAll(IEnumerable<MediaServerAccount> accounts)
        {
            foreach (var userId in accounts.Select(a => a.UserId.Value).Distinct().ToList())
            {
                SyncAsync(userId).GetAwaiter().GetResult();
            }
        }

        // The shares of accounts an admin unlinked. One the server can't be reached for stays for the scheduled check.
        private void LetGoOfUnlinked()
        {
            _lock.Wait();

            try
            {
                foreach (var account in _accounts.Unlinked())
                {
                    LetGoWhenReachable(account);
                }
            }
            finally
            {
                _lock.Release();
            }
        }

        private void LetGoWhenReachable(MediaServerAccount account)
        {
            // Nothing connected for it: it stays until the server is connected again.
            if (_servers.Connected(account.Provider) is not { } server)
            {
                return;
            }

            try
            {
                LetGo(server, account);
            }
            catch (MediaServerException ex)
            {
                _logger.Warn(ex, "Could not let go of the {0} share of unlinked account {1}; trying again later", account.Provider, account.Username);
            }
        }

        private void LetGo(IMediaServer server, MediaServerAccount account)
        {
            if (account.RemoteShareId != null)
            {
                Release(server, account);
            }

            _accounts.Delete(account.Id);
        }

        private async Task SyncAccountAsync(RequestarrUser user, MediaServerAccount account)
        {
            // Nothing connected for this account (an install without Plex, or Plex turned off): nothing to share.
            if (_servers.Connected(account.Provider) is not { } server)
            {
                return;
            }

            // Removed, not only suspended: they're new if they ever come back.
            if (user.Status == UserStatus.Removed && account.Downloads != null)
            {
                account.Downloads = null;
                SaveShare(account);
            }

            var wanted = Wanted(user, server);
            var keys = wanted.Select(l => l.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();

            var isUpToDate = IsUpToDate(account, keys);

            // One nothing is shared with is still asked about: if it owns the server, that's known before it's renamed.
            if (isUpToDate && account.SharedWith != null)
            {
                return;
            }

            var wasShared = account.RemoteShareId != null;
            bool invited;

            try
            {
                if (LeftToItsOwner(server, user, account) || isUpToDate)
                {
                    return;
                }

                RememberDownloads(server, user, account, keys);
                invited = Apply(server, account, keys);
            }
            catch (AlreadySharedException ex) when (HasInviteWaiting(server, account))
            {
                WaitForInvite(user, account, ex);
                return;
            }
            catch (MediaServerException ex)
            {
                await FailedAsync(user, account, ex, isTold: !isUpToDate);
                return;
            }

            _audit.Record(Actor.System, AuditAction(invited, wasShared && account.RemoteShareId == null), "user", user.Id.ToString(), Detail(account, wanted));

            if (invited)
            {
                await ToldSharedAsync(server, user, account, wanted);
            }
        }

        // A share about to end for someone still a member (suspended, or all their access off) is one they get back as it was.
        private static void RememberDownloads(IMediaServer server, RequestarrUser user, MediaServerAccount account, List<string> keys)
        {
            if (user.Status != UserStatus.Removed && account.HasOwnShare() && Target(account, keys).Count == 0)
            {
                // Tried again after the share did end, it isn't listed: what was remembered then stays.
                account.Downloads = server.Shares().FirstOrDefault(s => s.Id == account.RemoteShareId)?.Downloads ?? account.Downloads;
            }
        }

        // Whether the account is the server's owner's, who is never invited or shared with. One that was is let be while
        // that can't be told, and an admin decides when the server names someone who may be them under a new name.
        private bool LeftToItsOwner(IMediaServer server, RequestarrUser user, MediaServerAccount account)
        {
            MediaServerShare owner;

            try
            {
                owner = server.Owner();
            }
            catch (MediaServerException) when (account.WasOwner())
            {
                return true;
            }

            if (owner == null)
            {
                return account.WasOwner();
            }

            if (owner.IsOf(account))
            {
                LeaveOwner(server, owner, user, account);
                return true;
            }

            return owner.MayBeRenamed(account)
                ? throw new MediaServerException(MediaServerText.OwnerUnclear(account.Provider, account.Username))
                : false;
        }

        // Linked to the server's owner: only the share of the account they were linked to before ends, as on any change.
        private void LeaveOwner(IMediaServer server, MediaServerShare owner, RequestarrUser user, MediaServerAccount account)
        {
            var before = account.RemoteShareId == null || owner.IsFor(account.SharedWith) ? null : account.SharedWith;

            if (account.RemoteShareId != null)
            {
                Release(server, account);
            }

            account.OwnerId = owner.IdFor(account);
            account.SharedWith = account.Username;
            account.SharedLibraries = new List<string>();
            account.ShareError = null;
            account.ShareStatus = ShareStatus.Active;
            SaveShare(account);

            if (before != null)
            {
                _audit.Record(Actor.System, UnshareAction, "user", user.Id.ToString(), $"{account.Provider} {before}");
            }
        }

        // Every library of a type the member's access allows, while they're active; none otherwise.
        private IReadOnlyList<MediaServerLibrary> Wanted(RequestarrUser user, IMediaServer server)
        {
            if (user.Status != UserStatus.Active)
            {
                return Array.Empty<MediaServerLibrary>();
            }

            var access = _access.GetForUser(user.Id);
            var allowed = ContentTypes.Offered
                .Where(type => (access.FirstOrDefault(a => a.ContentType == type)?.State ?? _backends.DefaultAccess(type)) != AccessState.Off)
                .ToList();

            return server.LibrariesFor(allowed);
        }

        private static bool IsUpToDate(MediaServerAccount account, List<string> keys)
        {
            var target = Target(account, keys);
            var shared = target.Count == 0
                ? account.RemoteShareId == null
                : account.RemoteShareId != null && account.SharedWith == account.Username;

            return shared && account.ShareError == null && (account.SharedLibraries ?? new List<string>()).SequenceEqual(target);
        }

        // What the share holds: the libraries the member's access gives, and the friend's own from before Requestarr.
        private static List<string> Target(MediaServerAccount account, IEnumerable<string> keys) =>
            keys.Union(account.KeptLibraries ?? new List<string>()).OrderBy(k => k, StringComparer.Ordinal).ToList();

        // Brings the share on the server to these libraries; true when that took a new one.
        private bool Apply(IMediaServer server, MediaServerAccount account, List<string> keys)
        {
            if (account.IsMoving() && !IsUnderItsOtherName(server, account))
            {
                return Move(server, account, keys);
            }

            var invited = BringTo(server, account, keys);
            SaveShare(account);

            return invited;
        }

        // Relinked to another account: the old account's share ends only once the new one's is made. Refused, they keep what
        // they had.
        private bool Move(IMediaServer server, MediaServerAccount account, List<string> keys)
        {
            var previous = new MediaServerAccount { Provider = account.Provider, Username = account.SharedWith, Added = account.Added };
            bool invited;

            HandShare(account, previous);

            try
            {
                invited = BringTo(server, account, keys);
            }
            catch (MediaServerException)
            {
                FollowAccess(server, previous, keys);
                HandShare(previous, account);
                throw;
            }

            // Nobody's now, as an unlinked account's: the scheduled check ends it if the server can't be reached for it.
            _accounts.Insert(previous);
            SaveShare(account);
            LetGoWhenReachable(previous);

            return invited;
        }

        // While the new account is refused, the old one's share still gains and loses what their access does.
        private void FollowAccess(IMediaServer server, MediaServerAccount previous, List<string> keys)
        {
            var target = Target(previous, keys);

            if ((previous.SharedLibraries ?? new List<string>()).SequenceEqual(target))
            {
                return;
            }

            try
            {
                server.Adopt(previous.RemoteShareId, target);
                previous.SharedLibraries = target;
            }
            catch (MediaServerException ex)
            {
                _logger.Debug(ex, "{0}'s {1} share couldn't follow their access yet; trying again later", previous.Username, previous.Provider);
            }
        }

        // The share one record knows is the other's from now on.
        private static void HandShare(MediaServerAccount from, MediaServerAccount to)
        {
            to.RemoteShareId = from.RemoteShareId;
            to.SharedWith = from.SharedWith;
            to.SharedLibraries = from.SharedLibraries;
            to.KeptLibraries = from.KeptLibraries;
            to.ShareError = from.ShareError;
            from.RemoteShareId = null;
            from.KeptLibraries = new List<string>();
        }

        private bool BringTo(IMediaServer server, MediaServerAccount account, List<string> keys)
        {
            var current = account.RemoteShareId;
            var existing = current == null && keys.Count > 0 ? TakeOver(server, account) : null;
            var adopted = existing?.Id ?? (account.KeptLibraries?.Count > 0 ? current : null);
            var shareId = adopted == null ? null : Adopt(server, adopted, existing != null, Target(account, keys), account.KeptLibraries);

            // Requestarr's own share, or a taken-over one the server no longer has: what comes next is all Requestarr's.
            if (shareId == null)
            {
                if (adopted != null)
                {
                    account.KeptLibraries = new List<string>();
                }

                shareId = server.Share(account.Username, adopted == null ? current : null, keys, account.Downloads);
            }

            // A new share is a new invite, including one sent again because the member left the old share.
            var invited = shareId != null && shareId != (current ?? existing?.Id);
            var ended = shareId == null && account.SharedWith != null;

            account.RemoteShareId = shareId;
            account.SharedWith = shareId == null ? null : account.Username;
            account.OwnerId = null;
            account.SharedLibraries = Target(account, keys);
            account.ShareError = null;
            SetStatus(account, invited, shareId == existing?.Id ? existing : null, ended);

            return invited;
        }

        // Relinked by the name or email the same account also goes by: its share, and its settings, stay as they are. A share
        // the server can't list now is no reason to end it, so this fails instead.
        private static bool IsUnderItsOtherName(IMediaServer server, MediaServerAccount account) =>
            server.EveryShare().Any(s => s.Id == account.RemoteShareId && s.IsFor(account.Username));

        private static void SetStatus(MediaServerAccount account, bool invited, MediaServerShare takenOver, bool ended)
        {
            // Back on the server, which keeps the setting from here on.
            if (account.RemoteShareId != null)
            {
                account.Downloads = null;
            }

            // The invite of a share taken over may still wait for the friend: they're in once they accept it.
            if (invited || takenOver is { Accepted: null })
            {
                account.ShareStatus = ShareStatus.Invited;
                account.SetupFrom = null;
            }
            else if (takenOver != null)
            {
                // One that waited under another name (WaitForInvite) is only recognized now that it was accepted: the invite
                // check posts its setup steps.
                account.ShareStatus = account.ShareStatus == ShareStatus.Invited && account.SetupFrom != null ? ShareStatus.Invited : ShareStatus.Active;
            }
            else if (ended)
            {
                account.ShareStatus = ShareStatus.Revoked;
            }
        }

        // An account the server is already shared with (a friend the admin shared before) keeps that share and every
        // library it holds, as its own: linking never sends an invite, and only adds what the member's access gives that
        // it lacks. The share, or null when the server has none for the account.
        private MediaServerShare TakeOver(IMediaServer server, MediaServerAccount account)
        {
            var existing = ShareOf(server, account);

            // Unlinked just before, and not let go yet: first it goes back to what it was.
            if (existing != null && _accounts.Unlinked().FirstOrDefault(a => a.RemoteShareId == existing.Id) is { } unlinked)
            {
                LetGo(server, unlinked);
                existing = ShareOf(server, account);
            }

            account.KeptLibraries = (existing?.Libraries ?? Array.Empty<string>()).ToList();

            return existing;
        }

        // Fails while the server can't list every share: one missed would be a second invite.
        private static MediaServerShare ShareOf(IMediaServer server, MediaServerAccount account) =>
            server.EveryShare().LastOrDefault(s => s.IsFor(account.Username));

        // A share just taken over that already holds every library the member gets is left exactly as the admin set it
        // (one shared with all libraries stays so, and gets libraries added to the server later); otherwise the share
        // gets its libraries. Null when the server no longer has it.
        private static string Adopt(IMediaServer server, string shareId, bool justTakenOver, List<string> target, List<string> kept) =>
            justTakenOver && target.All(kept.Contains) ? shareId : server.Adopt(shareId, target);

        // The account's share is let go, on the server unless the account owns it by now.
        private void Release(IMediaServer server, MediaServerAccount account)
        {
            if (server.Owner()?.IsFor(account.SharedWith) != true)
            {
                EndShare(server, account);
            }

            account.RemoteShareId = null;
            account.KeptLibraries = new List<string>();
        }

        // A taken-over share goes back to the friend's own libraries, one Requestarr made ends. One Requestarr never added to
        // is as the admin set it already. One another member is linked to as well stays theirs, and one a member is moving
        // away from ends with that move.
        private void EndShare(IMediaServer server, MediaServerAccount account)
        {
            var others = _accounts.Linked().Where(a => a.Id != account.Id && a.RemoteShareId == account.RemoteShareId).ToList();

            if (others.Count > 0)
            {
                if (others.Find(a => a.HasOwnShare()) is { } other)
                {
                    LeaveTo(server, other, account.KeptLibraries);
                }
            }
            else if (account.LosesLibraries())
            {
                server.Share(account.SharedWith, account.RemoteShareId, Array.Empty<string>(), null);
            }
            else if (account.ShareError != null || !account.KeptLibraries.ToHashSet().SetEquals(account.SharedLibraries ?? new List<string>()))
            {
                server.Adopt(account.RemoteShareId, account.KeptLibraries);
            }
        }

        // Two members linked to one account before Requestarr refused that: the share is the other one's alone now. Each
        // may have counted what Requestarr added for the first as the account's own, so only what both kept is.
        private void LeaveTo(IMediaServer server, MediaServerAccount other, List<string> kept)
        {
            other.KeptLibraries = (other.KeptLibraries ?? new List<string>()).Intersect(kept ?? new List<string>()).ToList();
            other.SharedLibraries = Target(other, _users.Find(other.UserId.Value) is { } user ? Wanted(user, server).Select(l => l.Key) : Array.Empty<string>());
            other.RemoteShareId = server.Share(other.Username, other.RemoteShareId, other.SharedLibraries, null);
            other.SharedWith = other.RemoteShareId == null ? null : other.Username;
            SaveShare(other);
        }

        // Whether the server lists an invite that waits for an account nobody else here is linked to. Refused a second one, this
        // account is who it's for: an accepted share would have been found by its name.
        private bool HasInviteWaiting(IMediaServer server, MediaServerAccount account)
        {
            var others = _accounts.Linked().Where(a => a.Id != account.Id).ToList();

            try
            {
                return server.EveryShare().Any(s => s.Accepted == null && !others.Any(s.IsOf));
            }
            catch (MediaServerException)
            {
                return false;
            }
        }

        // Nothing is wrong, so nobody is told: the scheduled check asks again, and their libraries are put right once they
        // accept and the server lists them by name.
        private void WaitForInvite(RequestarrUser user, MediaServerAccount account, AlreadySharedException ex)
        {
            _logger.Debug(ex, "{0}'s {1} invite still waits to be accepted; their libraries follow then", user.DisplayName, account.Provider);

            // Their own share Requestarr knew, if any, is gone: the one waiting is taken over as the admin made it. The share of
            // the account they were linked to before stays until this one's is accepted.
            if (account.HasOwnShare())
            {
                account.RemoteShareId = null;
                account.KeptLibraries = new List<string>();
            }

            account.ShareError ??= MediaServerText.InviteNotAccepted;
            account.ShareStatus = ShareStatus.Invited;
            account.SetupFrom ??= DateTime.UtcNow;
            SaveShare(account);
        }

        // Whether all there is of the account's share is an invite that waits under another name (WaitForInvite).
        private static bool IsWaiting(MediaServerAccount account) =>
            account.ShareStatus == ShareStatus.Invited && account.SetupFrom != null && !account.HasOwnShare();

        // The admins hear about the first failure in a row only, and not of one that kept nothing from the member: nothing to
        // change, or an invite that waits while the server is away for a moment. The scheduled check keeps trying.
        private async Task FailedAsync(RequestarrUser user, MediaServerAccount account, MediaServerException ex, bool isTold)
        {
            _logger.Warn(ex, "Could not update {0}'s {1} share; trying again later", user.DisplayName, account.Provider);

            if (IsWaiting(account) && !ex.IsRefusal)
            {
                account.ShareError ??= MediaServerText.InviteNotAccepted;
                SaveShare(account);
                return;
            }

            var first = account.ShareError is null or MediaServerText.InviteNotAccepted;
            account.ShareError = ex.Message;
            SaveShare(account);

            if (first && isTold)
            {
                _audit.Record(Actor.System, FailedAction, "user", user.Id.ToString(), $"{account.Provider} {account.Username}: {ex.Message}");
                await PostAsync(_guildSetup.GetConfig()?.AdminChannelId, DiscordText.MediaServerShareFailedAdminNotice(user.DisplayName, account.Provider, ex.Message));
            }
        }

        // Whether a new share needs no accepting: a server lets someone already connected to its owner in at once.
        private bool IsAccepted(IMediaServer server, MediaServerAccount account)
        {
            try
            {
                return server.Shares().Any(s => s.Id == account.RemoteShareId && s.Accepted != null);
            }
            catch (MediaServerException ex)
            {
                _logger.Debug(ex, "Could not ask {0} whether {1}'s invite waits", account.Provider, account.Username);
                return false;
            }
        }

        // The member in their channel (what to do next, if anything), the admins in their feed: nothing needs them. A share that
        // failed does, and is in the admin channel.
        private async Task ToldSharedAsync(IMediaServer server, RequestarrUser user, MediaServerAccount account, IReadOnlyList<MediaServerLibrary> libraries)
        {
            var titles = libraries.Select(l => l.Title).ToList();
            var isAccepted = IsAccepted(server, account);
            var forMember = isAccepted
                ? DiscordText.MediaServerShared(account.Provider, account.Username, titles)
                : DiscordText.MediaServerInviteSent(account.Provider, account.Username, titles);
            var forAdmins = isAccepted
                ? DiscordText.MediaServerSharedAdminNotice(user.DisplayName, account.Provider, account.Username, titles)
                : DiscordText.MediaServerInviteAdminNotice(user.DisplayName, account.Provider, account.Username, titles);

            await PostAsync(user.PrivateChannelId, forMember);
            await PostAsync(_guildSetup.GetConfig()?.AdminFeedChannelId, forAdmins, isQuiet: true);
        }

        private async Task PostAsync(string channelId, string text, bool isQuiet = false)
        {
            if (!ulong.TryParse(channelId, out var channel))
            {
                return;
            }

            try
            {
                await _gateway.SendMessageAsync(channel, new InteractionReply { Content = text, Quiet = isQuiet });
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Could not post a media server share notice in channel {0}", channel);
            }
        }

        // Only the share's fields: an admin may be relinking the account meanwhile, and its name is theirs to save.
        private void SaveShare(MediaServerAccount account) =>
            _accounts.SetFields(account, a => a.RemoteShareId, a => a.SharedWith, a => a.SharedLibraries, a => a.KeptLibraries, a => a.OwnerId, a => a.ShareError, a => a.ShareStatus, a => a.SetupFrom, a => a.Downloads);

        private static string AuditAction(bool invited, bool unshared)
        {
            if (unshared)
            {
                return UnshareAction;
            }

            return invited ? InviteAction : ShareAction;
        }

        private static string Detail(MediaServerAccount account, IReadOnlyList<MediaServerLibrary> libraries) =>
            libraries.Count == 0
                ? $"{account.Provider} {account.Username}"
                : $"{account.Provider} {account.Username}: {string.Join(", ", libraries.Select(l => l.Title))}";
    }
}
