using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;

namespace Requestarr.Core.Users
{
    public record ServiceResult(bool Success, string Message)
    {
        public static ServiceResult Ok(string message) => new(true, message);

        public static ServiceResult Fail(string message) => new(false, message);
    }

    public interface IUserManagementService
    {
        Task<ServiceResult> AddAsync(ulong discordUserId, IDictionary<ContentType, AccessState> access, Actor actor);

        // The same, choosing whether their imported requests are posted in their new channel (otherwise as the server's setting
        // says).
        Task<ServiceResult> AddAsync(ulong discordUserId, IDictionary<ContentType, AccessState> access, Imports.OnboardHistory history, Actor actor);
        Task<ServiceResult> RemoveAsync(ulong discordUserId, Actor actor);
        Task<ServiceResult> SuspendAsync(ulong discordUserId, Actor actor, string reason = null);
        Task<ServiceResult> UnsuspendAsync(ulong discordUserId, Actor actor);
        ServiceResult SetAccess(ulong discordUserId, ContentType type, AccessState state, Actor actor);
        RequestarrUser EnsureAdminUser(ulong discordUserId, string username, string displayName);

        // A record without a role or channel, so something someone asks for has an owner before they're added.
        RequestarrUser EnsureRecord(ulong discordUserId, string username, string displayName);

        // Someone an import names. InServer: whether they're in the Discord server now, or null when unknown. Source:
        // where their history came from.
        RequestarrUser EnsureImported(ulong discordUserId, string name, bool? inServer, string source);
        ServiceResult SetQuota(ulong discordUserId, ContentType type, int limit, int days, Actor actor);
        ServiceResult Info(ulong discordUserId);
        Task HandleMemberLeftAsync(ulong discordUserId);

        // Names the member on their own channel: read and post, or read only when locked. False when there's no channel
        // (or no Discord account) to name them on.
        Task<bool> SetChannelAccessAsync(RequestarrUser user, bool locked);
        ServiceResult LinkMediaServer(ulong discordUserId, MediaServerProvider provider, string username, Actor actor);
        Task<ServiceResult> RequestMediaServerAccessAsync(RequestarrUser user, ulong discordUserId, MediaServerProvider provider, string username);
        Task<ServiceResult> DecideAccessRequestAsync(int requestId, bool approve, Actor admin, string adminName);
        RequestarrUser FindByDiscordId(ulong discordUserId);
    }

    // All user rules live here so Discord, the web portal, and the API behave the same.
    public class UserManagementService : IUserManagementService
    {
        public const string ImportedAction = "user.imported";

        private readonly IRequestarrUserRepository _users;
        private readonly IUserIdentityRepository _identities;
        private readonly IUserMediaAccessRepository _access;
        private readonly IMediaServerAccountRepository _accounts;
        private readonly IMediaServerAccessRequestRepository _accessRequests;
        private readonly IMediaServerDirectory _directory;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IGuildSetupService _guildSetup;
        private readonly IBackendService _backends;
        private readonly IAuditService _audit;
        private readonly IPanelService _panels;
        private readonly IMemberWelcome _welcome;
        private readonly IEventAggregator _events;
        private readonly Logger _logger;

        public UserManagementService(IRequestarrUserRepository users,
                                     IUserIdentityRepository identities,
                                     IUserMediaAccessRepository access,
                                     IMediaServerAccountRepository accounts,
                                     IMediaServerAccessRequestRepository accessRequests,
                                     IMediaServerDirectory directory,
                                     IDiscordGuildGateway gateway,
                                     IGuildSetupService guildSetup,
                                     IBackendService backends,
                                     IAuditService audit,
                                     IPanelService panels,
                                     IMemberWelcome welcome,
                                     IEventAggregator events,
                                     Logger logger)
        {
            _users = users;
            _identities = identities;
            _access = access;
            _accounts = accounts;
            _accessRequests = accessRequests;
            _directory = directory;
            _gateway = gateway;
            _guildSetup = guildSetup;
            _backends = backends;
            _audit = audit;
            _panels = panels;
            _welcome = welcome;
            _events = events;
            _logger = logger;
        }

        public RequestarrUser FindByDiscordId(ulong discordUserId)
        {
            var identity = _identities.Find(UserIdentity.DiscordProvider, discordUserId.ToString());

            return identity == null ? null : _users.Find(identity.UserId);
        }

        public Task<ServiceResult> AddAsync(ulong discordUserId, IDictionary<ContentType, AccessState> access, Actor actor) =>
            AddAsync(discordUserId, access, Imports.OnboardHistory.AsSet, actor);

        public async Task<ServiceResult> AddAsync(ulong discordUserId, IDictionary<ContentType, AccessState> access, Imports.OnboardHistory history, Actor actor)
        {
            var member = await _gateway.GetMemberAsync(discordUserId);

            if (member == null)
            {
                return ServiceResult.Fail(DiscordText.MemberNotFound);
            }

            if (member.IsBot)
            {
                return ServiceResult.Fail(DiscordText.CannotAddBot);
            }

            var identity = _identities.Find(UserIdentity.DiscordProvider, discordUserId.ToString());
            var user = identity == null ? null : _users.Find(identity.UserId);

            // An admin's own record (created when they request from the admin channel) has no channel yet.
            if (user != null && user.Status != UserStatus.Removed && user.PrivateChannelId != null)
            {
                return ServiceResult.Fail(DiscordText.AlreadyUser(member.DisplayName, user.Status));
            }

            // Someone coming back to the channel they had needs no new one.
            if (!await HasChannelAsync(user) && await _guildSetup.MembersThatFitAsync() <= 0)
            {
                return ServiceResult.Fail(DiscordText.ChannelLimit);
            }

            if (await GiveChannelAsync(discordUserId, member, user) is not { } channelId)
            {
                return ServiceResult.Fail(DiscordText.AddFailed);
            }

            var now = DateTime.UtcNow;
            user ??= new RequestarrUser { Added = now };
            user.DisplayName = member.DisplayName;
            user.Status = UserStatus.Active;
            user.StatusChanged = now;
            user.PrivateChannelId = channelId.ToString();
            _users.Upsert(user);

            identity ??= new UserIdentity { Provider = UserIdentity.DiscordProvider, ExternalId = discordUserId.ToString(), Linked = now };
            identity.UserId = user.Id;
            identity.Username = member.Username;
            identity.DisplayName = member.DisplayName;
            identity.AvatarUrl = member.AvatarUrl;
            _identities.Upsert(identity);

            var rows = SaveAccess(user.Id, access);

            // The welcome first, so a new channel opens with it (and tells them), then the panel below it.
            await _welcome.EnsureAsync(user.Id, ping: true);
            await _panels.RefreshUserPanelAsync(user);

            var accessSummary = string.Join(", ", rows.Where(r => ContentTypes.IsOffered(r.ContentType)).Select(r => $"{r.ContentType}={r.State}"));
            _audit.Record(actor, "user.add", "user", user.Id.ToString(), $"discord {discordUserId}, channel {channelId}, access {accessSummary}");
            _events.PublishEvent(new Imports.MemberOnboardedEvent(user.Id, history));

            return ServiceResult.Ok(await WithRoomLeftAsync(DiscordText.UserAdded(member.DisplayName, channelId, rows)));
        }

        // Near Discord's channel limit, the answer shows the server's channels in use.
        private async Task<string> WithRoomLeftAsync(string message)
        {
            var used = DiscordText.ChannelsUsedWhenFew(await _guildSetup.MembersThatFitAsync(), await _gateway.GetChannelCountAsync());
            return used == null ? message : $"{message}\n{used}";
        }

        // The member's private channel in Discord, open to them by name (no role of their own), or null when a step failed
        // (a channel this created is then deleted). Someone who was here before gets their one channel back (kept, with
        // its messages, when they were removed), found by ID or else by name, so nothing is ever duplicated (a restart
        // with a new database, a reset).
        private async Task<ulong?> GiveChannelAsync(ulong discordUserId, GuildMember member, RequestarrUser user)
        {
            ulong? channelId = null;
            var createdChannel = false;

            try
            {
                await SetMembership(member.Id, true);

                var name = ChannelLayout.UserChannelName(member.Username);
                var overwrites = ChannelLayout.UserChannel(_gateway.GuildId, _gateway.BotUserId, _guildSetup.AdminRoleId, member.Id, locked: false);
                channelId = ulong.TryParse(user?.PrivateChannelId, out var storedChannel) && await _gateway.ChannelExistsAsync(storedChannel) ? storedChannel
                    : await _gateway.FindTextChannelAsync(name) ?? await _gateway.FindTextChannelAsync(ChannelLayout.ArchivedName(name));

                if (channelId == null)
                {
                    channelId = await _gateway.CreateTextChannelAsync(name, await _guildSetup.GetCategoryWithRoomAsync(), ChannelLayout.UserChannelTopic(member.DisplayName), overwrites);
                    createdChannel = true;
                }
                else
                {
                    await ReopenChannelAsync(channelId.Value, name, overwrites);
                }

                return channelId.Value;
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Adding Discord member {0} failed, rolling back", discordUserId);
                await RollBack(createdChannel ? channelId : null);

                return null;
            }
        }

        public async Task<ServiceResult> RemoveAsync(ulong discordUserId, Actor actor)
        {
            var (user, error) = Lookup(discordUserId, anyRecord: true);

            if (user == null)
            {
                return ServiceResult.Fail(error);
            }

            if (user.PrivateChannelId != null && ulong.TryParse(user.PrivateChannelId, out var channelId) && await _gateway.ChannelExistsAsync(channelId))
            {
                await _gateway.SetChannelOverwritesAsync(channelId, ChannelLayout.AdminOnly(_gateway.GuildId, _gateway.BotUserId, _guildSetup.AdminRoleId));
                await _gateway.RenameChannelAsync(channelId, ChannelLayout.ArchivedName(ChannelLayout.UserChannelName(Identity(user)?.Username ?? user.DisplayName)));
            }

            // A role of their own from before members were named on their channel, if moving them off it hasn't yet.
            var hadRole = ulong.TryParse(user.DiscordRoleId, out var roleId);

            if (hadRole)
            {
                await _gateway.DeleteRoleAsync(roleId);
            }

            await SetMembership(discordUserId, false);

            user.Status = UserStatus.Removed;
            user.StatusChanged = DateTime.UtcNow;
            user.DiscordRoleId = null;
            _users.Update(user);

            _audit.Record(actor, "user.remove", "user", user.Id.ToString(), $"channel {user.PrivateChannelId} archived{(hadRole ? $", role {roleId} deleted" : string.Empty)}");

            return ServiceResult.Ok(DiscordText.UserRemovedDone(user.DisplayName));
        }

        public async Task<ServiceResult> SuspendAsync(ulong discordUserId, Actor actor, string reason = null)
        {
            var (user, error) = Lookup(discordUserId);

            if (user == null)
            {
                return ServiceResult.Fail(error);
            }

            if (user.Status == UserStatus.Suspended)
            {
                return ServiceResult.Fail(DiscordText.AlreadySuspended(user.DisplayName));
            }

            await SetChannelLock(user, locked: true, reason == null ? DiscordText.ChannelLockedNotice : DiscordText.MemberLeftNotice);
            await SetMembership(discordUserId, false);

            user.Status = UserStatus.Suspended;
            user.StatusChanged = DateTime.UtcNow;
            _users.Update(user);

            _audit.Record(actor, reason == null ? "user.suspend" : "user.departed", "user", user.Id.ToString(), reason);

            return ServiceResult.Ok(DiscordText.UserSuspendedDone(user.DisplayName));
        }

        public async Task<ServiceResult> UnsuspendAsync(ulong discordUserId, Actor actor)
        {
            var (user, error) = Lookup(discordUserId);

            if (user == null)
            {
                return ServiceResult.Fail(error);
            }

            if (user.Status != UserStatus.Suspended)
            {
                return ServiceResult.Fail(DiscordText.NotSuspended(user.DisplayName));
            }

            var member = await _gateway.GetMemberAsync(discordUserId);

            if (member == null)
            {
                return ServiceResult.Fail(DiscordText.NotInServer);
            }

            await SetChannelLock(user, locked: false, DiscordText.ChannelRestoredNotice);
            await SetMembership(discordUserId, true);

            user.Status = UserStatus.Active;
            user.StatusChanged = DateTime.UtcNow;
            _users.Update(user);

            _audit.Record(actor, "user.unsuspend", "user", user.Id.ToString());

            // Their old requests can be brought over again.
            await _welcome.EnsureAsync(user.Id);

            return ServiceResult.Ok(DiscordText.UserUnsuspendedDone(user.DisplayName));
        }

        public ServiceResult SetAccess(ulong discordUserId, ContentType type, AccessState state, Actor actor)
        {
            if (!ContentTypes.IsOffered(type))
            {
                return ServiceResult.Fail(DiscordText.TypeNotOffered);
            }

            var (user, error) = Lookup(discordUserId);

            if (user == null)
            {
                return ServiceResult.Fail(error);
            }

            var row = GetOrCreateAccess(user.Id, type);
            var previous = row.State;
            row.State = state;
            _access.Upsert(row);

            _audit.Record(actor, "user.access", "user", user.Id.ToString(), $"{type}: {previous} -> {state}");
            _panels.RefreshUserPanelAsync(user).GetAwaiter().GetResult();

            return ServiceResult.Ok(DiscordText.AccessChanged(user.DisplayName, type, state));
        }

        // Admins may request from the admin channel without having been added; they get a
        // Requestarr user record (no role, no channel) so requests have an owner.
        public RequestarrUser EnsureAdminUser(ulong discordUserId, string username, string displayName)
        {
            return FindByDiscordId(discordUserId) ?? CreateRecord(discordUserId, username, displayName, "user.admin-record");
        }

        public RequestarrUser EnsureRecord(ulong discordUserId, string username, string displayName)
        {
            return FindByDiscordId(discordUserId) ?? CreateRecord(discordUserId, username, displayName, "user.record");
        }

        // Members and earlier records as they are. Anyone else is recorded once as Imported (ImportedElsewhere when they
        // aren't known to be in the server): no role, channel or access. A later import refreshes an imported record's
        // name and whether they're in the server; onboarding them makes them a member with their history.
        public RequestarrUser EnsureImported(ulong discordUserId, string name, bool? inServer, string source)
        {
            var user = FindByDiscordId(discordUserId);

            if (user == null)
            {
                user = CreateRecord(discordUserId, name, name, ImportedAction, inServer == true ? UserStatus.Imported : UserStatus.ImportedElsewhere);
                user.ImportedFrom = source;
                _users.SetFields(user, u => u.ImportedFrom);

                return user;
            }

            if (!user.IsImported)
            {
                return user;
            }

            var status = ImportedStatus(user.Status, inServer);
            var changed = user.Status != status || (inServer == true && user.DisplayName != name) || (user.ImportedFrom == null && source != null);

            if (!changed)
            {
                return user;
            }

            if (user.Status != status)
            {
                user.Status = status;
                user.StatusChanged = DateTime.UtcNow;
            }

            // Only a name read from this server replaces the one on record.
            if (inServer == true)
            {
                user.DisplayName = name;
            }

            user.ImportedFrom ??= source;
            _users.Update(user);

            return user;
        }

        // Left only means seen in this server before: someone never seen here stays "not in this server".
        private static UserStatus ImportedStatus(UserStatus current, bool? inServer) => inServer switch
        {
            true => UserStatus.Imported,
            false when current is UserStatus.Imported or UserStatus.ImportedLeft => UserStatus.ImportedLeft,
            false => UserStatus.ImportedElsewhere,
            _ => current
        };

        private RequestarrUser CreateRecord(ulong discordUserId, string username, string displayName, string auditAction, UserStatus status = UserStatus.Active)
        {
            var now = DateTime.UtcNow;
            var user = _users.Insert(new RequestarrUser { DisplayName = displayName ?? username, Status = status, Added = now, StatusChanged = now });
            _identities.Insert(new UserIdentity { UserId = user.Id, Provider = UserIdentity.DiscordProvider, ExternalId = discordUserId.ToString(), Username = username, DisplayName = displayName, Linked = now });
            _audit.Record(Actor.Discord(discordUserId, username, user.Id), auditAction, "user", user.Id.ToString());

            return user;
        }

        // A limit of 0 means none; the member card's form and the portal both ask for at most these.
        public const int MaxQuotaLimit = 1000;
        public const int MaxQuotaDays = 365;

        public ServiceResult SetQuota(ulong discordUserId, ContentType type, int limit, int days, Actor actor)
        {
            if (!ContentTypes.IsOffered(type))
            {
                return ServiceResult.Fail(DiscordText.TypeNotOffered);
            }

            var (user, error) = Lookup(discordUserId);

            if (user == null)
            {
                return ServiceResult.Fail(error);
            }

            if (limit is < 0 or > MaxQuotaLimit || days is < 1 or > MaxQuotaDays)
            {
                return ServiceResult.Fail(DiscordText.InvalidLimit);
            }

            var row = GetOrCreateAccess(user.Id, type);

            // No limit, and none before: nothing to change or record.
            if (limit == 0 && row.QuotaLimit == null)
            {
                return ServiceResult.Ok(DiscordText.QuotaChanged(user.DisplayName, type, null, days));
            }

            row.QuotaLimit = limit > 0 ? limit : null;
            row.QuotaWindow = limit > 0 ? TimeSpan.FromDays(days) : null;
            _access.Upsert(row);

            _audit.Record(actor, "user.quota", "user", user.Id.ToString(), limit > 0 ? $"{type}: {limit} per {days} days" : $"{type}: no quota");

            return ServiceResult.Ok(DiscordText.QuotaChanged(user.DisplayName, type, row.QuotaLimit, days));
        }

        public ServiceResult Info(ulong discordUserId)
        {
            var identity = _identities.Find(UserIdentity.DiscordProvider, discordUserId.ToString());
            var user = identity == null ? null : _users.Find(identity.UserId);

            if (user == null)
            {
                return ServiceResult.Fail(DiscordText.NotARequestarrUser);
            }

            return ServiceResult.Ok(DiscordText.UserInfo(user, identity, _access.GetForUser(user.Id), _accounts.GetForUser(user.Id)));
        }

        public async Task HandleMemberLeftAsync(ulong discordUserId)
        {
            var user = FindByDiscordId(discordUserId);

            // Someone known only from an import has nothing to suspend: their record just says they've gone.
            if (user?.Status == UserStatus.Imported)
            {
                user.Status = UserStatus.ImportedLeft;
                user.StatusChanged = DateTime.UtcNow;
                _users.Update(user);
                return;
            }

            if (user == null || user.Status != UserStatus.Active)
            {
                return;
            }

            _logger.Info("Requestarr user {0} left the Discord server; suspending", user.DisplayName);
            await SuspendAsync(discordUserId, Actor.System, "member left the server");

            // An account event: the admins hear about it in the admin channel (never the feed).
            if (ulong.TryParse(_guildSetup.GetConfig()?.AdminChannelId, out var adminChannel))
            {
                try
                {
                    await _gateway.SendMessageAsync(adminChannel, new InteractionReply { Content = DiscordText.MemberLeftAdminNotice(user.DisplayName) });
                }
                catch (Exception ex)
                {
                    _logger.Warn(ex, "Could not tell the admins that {0} left", user.DisplayName);
                }
            }
        }

        public ServiceResult LinkMediaServer(ulong discordUserId, MediaServerProvider provider, string username, Actor actor)
        {
            if (!ValidUsername(username))
            {
                return ServiceResult.Fail(DiscordText.InvalidUsername);
            }

            var (user, error) = Lookup(discordUserId);

            if (user == null)
            {
                return ServiceResult.Fail(error);
            }

            var before = _accounts.Find(user.Id, provider)?.Username;
            var account = username.Trim();

            if (LinkedToAnother(user, provider, account) is { } taken)
            {
                return ServiceResult.Fail(taken);
            }

            Link(user, provider, account);

            if (before == null || before == account)
            {
                _audit.Record(actor, "mediaserver.link", "user", user.Id.ToString(), $"{provider} {account}");
            }
            else
            {
                _audit.Record(actor, MediaServerLinks.RelinkAction, "user", user.Id.ToString(), $"{provider} {account}, was {before}");
            }

            _panels.RefreshUserPanelAsync(user).GetAwaiter().GetResult();
            _events.PublishEvent(new MediaServerLinkedEvent(user.Id));

            return ServiceResult.Ok(DiscordText.MediaServerLinked(user.DisplayName, account));
        }

        public async Task<ServiceResult> RequestMediaServerAccessAsync(RequestarrUser user, ulong discordUserId, MediaServerProvider provider, string username)
        {
            if (!ValidUsername(username))
            {
                return ServiceResult.Fail(DiscordText.InvalidUsername);
            }

            if (_accessRequests.GetPendingForUser(user.Id).Any(r => r.Provider == provider))
            {
                return ServiceResult.Fail(DiscordText.AccessRequestAlreadyPending);
            }

            var account = username.Trim();
            var request = _accessRequests.Insert(new MediaServerAccessRequest
            {
                UserId = user.Id,
                Provider = provider,
                Username = account,
                OwnsServer = _directory.OwnerOf(provider)?.IsFor(account) == true,
                Status = AccessRequestStatus.Pending,
                Requested = DateTime.UtcNow
            });

            var adminChannel = ulong.Parse(_guildSetup.GetConfig().AdminChannelId);
            await _gateway.SendMessageAsync(adminChannel, AccessRequestCard(request, user, discordUserId));
            await _panels.RefreshAdminPanelAsync();

            _audit.Record(new Actor($"discord:{discordUserId}", user.Id), "mediaserver.request", "mediaserver-request", request.Id.ToString(), $"{provider} {request.Username}");

            return ServiceResult.Ok(DiscordText.AccessRequestSent(provider));
        }

        public async Task<ServiceResult> DecideAccessRequestAsync(int requestId, bool approve, Actor admin, string adminName)
        {
            var request = _accessRequests.Find(requestId);

            if (request == null)
            {
                return ServiceResult.Fail(DiscordText.AccessRequestNotFound);
            }

            if (request.Status != AccessRequestStatus.Pending)
            {
                return ServiceResult.Fail(DiscordText.AccessRequestAlreadyDecided);
            }

            var user = _users.Get(request.UserId);

            // It keeps waiting: the admin can unlink the other member, then approve it.
            if (approve && LinkedToAnother(user, request.Provider, request.Username) is { } taken)
            {
                return ServiceResult.Fail(taken);
            }

            request.Status = approve ? AccessRequestStatus.Approved : AccessRequestStatus.Denied;
            request.Decided = DateTime.UtcNow;
            request.DecidedByUserId = admin.UserId;
            _accessRequests.Update(request);
            await _panels.RefreshAdminPanelAsync();

            if (approve)
            {
                Link(user, request.Provider, request.Username);
                await _panels.RefreshUserPanelAsync(user);
            }

            if (user.Status == UserStatus.Active && ulong.TryParse(user.PrivateChannelId, out var channelId))
            {
                await _gateway.SendMessageAsync(channelId, new InteractionReply
                {
                    Content = approve ? DiscordText.AccessRequestApprovedUser(request.Provider, request.Username) : DiscordText.AccessRequestDeniedUser(request.Provider)
                });
            }

            _audit.Record(admin, approve ? "mediaserver.approve" : "mediaserver.deny", "mediaserver-request", request.Id.ToString(), $"{request.Provider} {request.Username}");

            // The share follows the link, after the member has heard it was approved.
            if (approve)
            {
                _events.PublishEvent(new MediaServerLinkedEvent(user.Id));
            }

            return ServiceResult.Ok(approve
                ? DiscordText.AccessRequestApproved(user.DisplayName, request.Provider, request.Username, adminName, request.OwnsServer)
                : DiscordText.AccessRequestDenied(user.DisplayName, request.Provider, request.Username, adminName, request.OwnsServer));
        }

        public static InteractionReply AccessRequestCard(MediaServerAccessRequest request, RequestarrUser user, ulong discordUserId)
        {
            return new InteractionReply
            {
                Content = DiscordText.AccessRequestCard(user.DisplayName, discordUserId, request.Provider, request.Username, request.OwnsServer),
                Buttons = new List<InteractionButton>
                {
                    new() { CustomId = $"{MediaServerRoutes.Approve}:{request.Id}", Label = DiscordText.ApproveLabel, Style = ButtonStyle.Success },
                    new() { CustomId = $"{MediaServerRoutes.Deny}:{request.Id}", Label = DiscordText.DenyLabel, Style = ButtonStyle.Danger }
                }
            };
        }

        // Why the account can't be this member's: it's another's already. Null when it can.
        private string LinkedToAnother(RequestarrUser user, MediaServerProvider provider, string username) =>
            _directory.LinkedToAnother(user.Id, provider, username) is { } other
                ? DiscordText.AccountLinkedToAnother(other.Username, _users.Find(other.UserId.Value)?.DisplayName)
                : null;

        private void Link(RequestarrUser user, MediaServerProvider provider, string username)
        {
            var account = _accounts.Find(user.Id, provider);

            if (account == null)
            {
                _accounts.Insert(new MediaServerAccount { UserId = user.Id, Provider = provider, Username = username, Added = DateTime.UtcNow });
                return;
            }

            // Only the name: a share already made stays on the account (sharing moves it if this is another account),
            // and sharing may be saving it right now.
            account.Username = username;
            _accounts.SetFields(account, a => a.Username);
        }

        private (RequestarrUser User, string Error) Lookup(ulong discordUserId, bool anyRecord = false)
        {
            var user = FindByDiscordId(discordUserId);

            if (user == null)
            {
                return (null, DiscordText.NotARequestarrUser);
            }

            if (user.Status == UserStatus.Removed)
            {
                return (null, DiscordText.UserRemoved);
            }

            // Someone known only from an import has no role or channel to suspend, and no access to change, yet.
            if (user.IsImported && !anyRecord)
            {
                return (null, DiscordText.NotOnboarded);
            }

            return (user, null);
        }

        // The shared members role: it shows the announcements channel. Someone who left the server has no
        // roles to take, so failures are only logged.
        private async Task SetMembership(ulong discordUserId, bool member)
        {
            if (_guildSetup.MembersRoleId is not { } role)
            {
                return;
            }

            try
            {
                if (member)
                {
                    await _gateway.AddRoleToMemberAsync(discordUserId, role);
                }
                else
                {
                    await _gateway.RemoveRoleFromMemberAsync(discordUserId, role);
                }
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Could not {0} the members role for {1}", member ? "give" : "take", discordUserId);
            }
        }

        private UserIdentity Identity(RequestarrUser user)
        {
            return _identities.GetForUser(user.Id).FirstOrDefault(i => i.Provider == UserIdentity.DiscordProvider);
        }

        private async Task SetChannelLock(RequestarrUser user, bool locked, string notice)
        {
            if (await SetChannelAccessAsync(user, locked))
            {
                await _gateway.SendMessageAsync(ulong.Parse(user.PrivateChannelId), new InteractionReply { Content = notice });
            }
        }

        public async Task<bool> SetChannelAccessAsync(RequestarrUser user, bool locked)
        {
            if (!ulong.TryParse(user.PrivateChannelId, out var channelId) || !ulong.TryParse(Identity(user)?.ExternalId, out var memberId) ||
                !await _gateway.ChannelExistsAsync(channelId))
            {
                return false;
            }

            try
            {
                await _gateway.SetChannelOverwritesAsync(channelId, ChannelLayout.UserChannel(_gateway.GuildId, _gateway.BotUserId, _guildSetup.AdminRoleId, memberId, locked));
            }
            catch (Exception ex) when (locked)
            {
                // Discord may refuse to name someone who has left the server. Locked, the channel is then the admins' alone
                // until they're back and unsuspended, which names them again.
                _logger.Warn(ex, "Discord refused to name member {0} on their channel; it's the admins' alone until they're back", user.Id);
                await _gateway.SetChannelOverwritesAsync(channelId, ChannelLayout.AdminOnly(_gateway.GuildId, _gateway.BotUserId, _guildSetup.AdminRoleId));
            }

            return true;
        }

        private async Task<bool> HasChannelAsync(RequestarrUser user) =>
            ulong.TryParse(user?.PrivateChannelId, out var channelId) && await _gateway.ChannelExistsAsync(channelId);

        private List<UserMediaAccess> SaveAccess(int userId, IDictionary<ContentType, AccessState> requested)
        {
            var existing = _access.GetForUser(userId);
            var rows = new List<UserMediaAccess>();

            foreach (var type in ContentTypes.All)
            {
                var row = existing.FirstOrDefault(a => a.ContentType == type) ?? new UserMediaAccess { UserId = userId, ContentType = type };

                row.State = ContentTypes.IsOffered(type) && requested != null && requested.TryGetValue(type, out var state)
                    ? state
                    : _backends.DefaultAccess(type);

                _access.Upsert(row);
                rows.Add(row);
            }

            return rows;
        }

        private UserMediaAccess GetOrCreateAccess(int userId, ContentType type)
        {
            return _access.GetForUser(userId).FirstOrDefault(a => a.ContentType == type) ??
                   new UserMediaAccess { UserId = userId, ContentType = type, State = _backends.DefaultAccess(type) };
        }

        // A member's existing channel, back in use: its live name, in a Requestarr Users group, open to them again.
        private async Task ReopenChannelAsync(ulong channelId, string name, IReadOnlyList<PermissionOverwrite> overwrites)
        {
            if (await _gateway.FindTextChannelAsync(name) != channelId)
            {
                await _gateway.RenameChannelAsync(channelId, name);
            }

            var groups = _guildSetup.GetConfig()?.RequestCategoryIds ?? new List<string>();

            if (!groups.Contains((await _gateway.GetChannelCategoryAsync(channelId))?.ToString()))
            {
                await _gateway.MoveChannelAsync(channelId, await _guildSetup.GetCategoryWithRoomAsync());
            }

            await _gateway.SetChannelOverwritesAsync(channelId, overwrites);
            _logger.Info("Reopened the existing channel {0} as #{1}", channelId, name);
        }

        private async Task RollBack(ulong? channelId)
        {
            try
            {
                if (channelId.HasValue)
                {
                    await _gateway.DeleteChannelAsync(channelId.Value);
                }
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Rollback after failed user add was incomplete");
            }
        }

        private static bool ValidUsername(string username) => username.IsNotNullOrWhiteSpace() && username.Trim().Length <= 100;
    }

    public static class MediaServerRoutes
    {
        public const string Approve = "msreq-approve";
        public const string Deny = "msreq-deny";
    }
}
