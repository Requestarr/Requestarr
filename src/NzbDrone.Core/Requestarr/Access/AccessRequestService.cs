using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Users;

namespace Requestarr.Core.Access
{
    // Custom IDs of the welcome channel's button and the private form it opens. {types}: "movie,tv"; {ask}: the waiting
    // request the form changes, or empty for a new one. The empty part in between was a media server until December 2026.
    public static class WelcomeRoutes
    {
        public const string Request = "welcome-request";       // the Request access button
        public const string Types = "welcome-types";           // welcome-types:{ask}: the form's menu of content types
        public const string Send = "welcome-send";             // welcome-send:{types}::{ask}
        public const string Note = "welcome-next";             // welcome-next:{types}::{ask} -> the note form
        public const string Form = "welcome-form";             // welcome-form:{types}::{ask}, the note form sent
        public const string Change = "welcome-change";         // welcome-change:{ask}: Change what I asked for
        public const string NoteField = "note";

        // On welcome messages and forms from before December 2026, when a media server was asked for here.
        public const string EarlierMedia = "welcome-media";
        public const string EarlierMediaForm = "welcome-media-form";
    }

    // Custom IDs on the admin side: the access request card (admin channel and /admin requests) and Unblock.
    public static class AccessRoutes
    {
        public const string Approve = "areq-approve";      // areq-approve:{id}: choose the access levels
        public const string Level = "areq-level";          // areq-level:{id}:{levels}:{type}, value the level
        public const string Confirm = "areq-ok";           // areq-ok:{id}:{levels}
        public const string Deny = "areq-deny";            // areq-deny:{id} -> reason form
        public const string DenyForm = "areq-deny-form";   // areq-deny-form:{id}
        public const string Unblock = "adm-unblock";       // adm-unblock:{d}
        public const string ReasonField = "reason";
    }

    // What a press in the welcome channel leads to: the form, or a private answer and nothing else.
    public record WelcomeAnswer(bool OpenForm, string Message)
    {
        // Their request while it waits, which the answer offers to change.
        public AccessRequest Waiting { get; init; }

        public static WelcomeAnswer Form() => new(true, null);

        public static WelcomeAnswer Say(string message) => new(false, message);
    }

    public interface IAccessRequestService
    {
        // Content types someone can ask for: those with an instance that has connected at least once.
        IReadOnlyList<ContentType> OfferedTypes();

        // A click on Request access. Clicks that can't do anything count towards the spam guard.
        Task<WelcomeAnswer> ClickAsync(ulong discordUserId);

        // An admin's request is approved straight away: their channel, the types they picked on auto-approve, the rest off.
        Task<WelcomeAnswer> SubmitAsync(ulong discordUserId, string username, string displayName, IReadOnlyList<ContentType> types, string note, bool isAdmin = false);

        // Their own waiting request, with other picks or another note (null: the note stays). The same request and the
        // same card for the admins, who aren't told again. One answered meanwhile isn't changed: they're told the answer.
        Task<WelcomeAnswer> ChangeAsync(int requestId, ulong discordUserId, IReadOnlyList<ContentType> types, string note);

        // Where their own request stands.
        WelcomeAnswer Answer(int requestId, ulong discordUserId);

        Task<ServiceResult> ApproveAsync(int requestId, IDictionary<ContentType, AccessState> levels, Actor admin, string adminName);
        Task<ServiceResult> DenyAsync(int requestId, string reason, Actor admin, string adminName);

        AccessRequest Find(int requestId);
        AccessRequest PendingFor(ulong discordUserId);
        InteractionReply AdminCard(AccessRequest request);

        bool IsBlocked(ulong discordUserId);
        Task<ServiceResult> UnblockAsync(ulong discordUserId, Actor actor);

        // A member's roles changed (or the bot started): someone whose blocked role was removed by hand is unblocked.
        Task MemberRolesChangedAsync(ulong discordUserId, IReadOnlyList<ulong> roleIds);
        Task ReconcileBlocksAsync();
    }

    public class AccessRequestService : IAccessRequestService
    {
        private readonly IAccessRequestRepository _requests;
        private readonly IWelcomeGuardRepository _guards;
        private readonly IAccessSettings _settings;
        private readonly IUserManagementService _users;
        private readonly IMediaServerAccountRepository _accounts;
        private readonly IBackendService _backends;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IGuildSetupService _guildSetup;
        private readonly IAuditService _audit;
        private readonly IEventAggregator _events;
        private readonly Logger _logger;

        // One person's clicks are counted one at a time, so quick clicks can't block them twice.
        private readonly ConcurrentDictionary<ulong, SemaphoreSlim> _clickLocks = new();

        // One person's request is sent, changed and decided one step at a time: pressing Send twice asks once, and a
        // change never lands on an answered request. Apart from the clicks, which are answered at once while an approval
        // is still making their channel.
        private readonly ConcurrentDictionary<ulong, SemaphoreSlim> _requestLocks = new();

        // When each waiting request was last changed. Kept in memory: a restart only lets someone change it sooner.
        private readonly ConcurrentDictionary<int, List<DateTime>> _changes = new();

        public AccessRequestService(IAccessRequestRepository requests,
                                    IWelcomeGuardRepository guards,
                                    IAccessSettings settings,
                                    IUserManagementService users,
                                    IMediaServerAccountRepository accounts,
                                    IBackendService backends,
                                    IDiscordGuildGateway gateway,
                                    IGuildSetupService guildSetup,
                                    IAuditService audit,
                                    IEventAggregator events,
                                    Logger logger)
        {
            _requests = requests;
            _guards = guards;
            _settings = settings;
            _users = users;
            _accounts = accounts;
            _backends = backends;
            _gateway = gateway;
            _guildSetup = guildSetup;
            _audit = audit;
            _events = events;
            _logger = logger;
        }

        // How often a waiting request can be changed: each change edits the admins' card.
        public const int MostChanges = 5;
        public static readonly TimeSpan ChangesWithin = TimeSpan.FromMinutes(10);

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        public IReadOnlyList<ContentType> OfferedTypes() => ContentTypes.Requestable.Where(_backends.EverConnected).ToList();

        public AccessRequest Find(int requestId) => _requests.Find(requestId);

        public AccessRequest PendingFor(ulong discordUserId) => _requests.ForMember(discordUserId.ToString()).LastOrDefault(r => r.Status == AccessRequestState.Pending);

        public bool IsBlocked(ulong discordUserId) => _guards.Find(discordUserId.ToString())?.Blocked != null;

        public Task<WelcomeAnswer> ClickAsync(ulong discordUserId) => OneAtATime(_clickLocks, discordUserId, () => CountClickAsync(discordUserId));

        private async Task<WelcomeAnswer> CountClickAsync(ulong discordUserId)
        {
            var now = Clock();
            var guard = _guards.Find(discordUserId.ToString());

            if (guard?.Blocked != null)
            {
                return WelcomeAnswer.Say(DiscordText.WelcomeBlocked);
            }

            // A spam cooldown: every click is answered with the time left and does nothing else.
            if (SpamRules.CooldownLeft(guard, now) is { } left)
            {
                return await CountAsync(discordUserId, guard, now, WelcomeAnswer.Say(DiscordText.WelcomeSlowDown(left)), isWaiting: true);
            }

            var status = Status(discordUserId, now);

            return status == null ? WelcomeAnswer.Form() : await CountAsync(discordUserId, guard, now, status, isWaiting: false);
        }

        public Task<WelcomeAnswer> SubmitAsync(ulong discordUserId, string username, string displayName, IReadOnlyList<ContentType> types, string note, bool isAdmin = false) =>
            OneAtATime(_requestLocks, discordUserId, async () =>
            {
                // Checked again: the form may have stayed open while something changed.
                if (IsBlocked(discordUserId))
                {
                    return WelcomeAnswer.Say(DiscordText.WelcomeBlocked);
                }

                if (Status(discordUserId, Clock()) is { } status)
                {
                    return status;
                }

                var request = _requests.Insert(new AccessRequest
                {
                    DiscordUserId = discordUserId.ToString(),
                    Username = username,
                    DisplayName = displayName ?? username,
                    ContentTypes = Offered(types),
                    Note = Trimmed(note),
                    Status = AccessRequestState.Pending,
                    Requested = Clock()
                });

                if (isAdmin)
                {
                    return WelcomeAnswer.Say(await ApproveAdminAsync(request));
                }

                await PostCardAsync(request);

                _audit.Record(Actor.Discord(discordUserId, username, null), "access.request", "access-request", request.Id.ToString(), string.Join(", ", request.ContentTypes));
                _events.PublishEvent(new AdminQueueChangedEvent());

                return Sent(request);
            });

        public Task<WelcomeAnswer> ChangeAsync(int requestId, ulong discordUserId, IReadOnlyList<ContentType> types, string note) =>
            OneAtATime(_requestLocks, discordUserId, async () =>
            {
                if (Answer(requestId, discordUserId) is { Waiting: null } answer)
                {
                    return answer;
                }

                var request = _requests.Find(requestId);
                var picked = Offered(types);
                var newNote = note == null ? request.Note : Trimmed(note);

                if (picked.SequenceEqual(request.ContentTypes) && newNote == request.Note)
                {
                    return Sent(request);
                }

                if (CountChange(requestId) is { } wait)
                {
                    return WelcomeAnswer.Say(DiscordText.AccessRequestNotChanged(wait)) with { Waiting = request };
                }

                request.ContentTypes = picked;
                request.Note = newNote;
                _requests.SetFields(request, r => r.ContentTypes, r => r.Note);
                await EditCardAsync(request, AdminCard(request));

                _audit.Record(Actor.Discord(discordUserId, request.Username, null), "access.change", "access-request", request.Id.ToString(), string.Join(", ", request.ContentTypes));
                _events.PublishEvent(new AdminQueueChangedEvent());

                return Sent(request);
            });

        public WelcomeAnswer Answer(int requestId, ulong discordUserId)
        {
            if (IsBlocked(discordUserId))
            {
                return WelcomeAnswer.Say(DiscordText.WelcomeBlocked);
            }

            var request = _requests.Find(requestId);

            if (request == null || request.DiscordUserId != discordUserId.ToString())
            {
                return WelcomeAnswer.Say(DiscordText.WelcomeFormChanged);
            }

            // In already: let in by this request, or added by an admin while it waited.
            if (MemberAnswer(discordUserId) is { } member)
            {
                return member;
            }

            if (request.Status == AccessRequestState.Pending)
            {
                return Sent(request);
            }

            if (request.Status == AccessRequestState.Denied)
            {
                var askAgain = AskAgainFrom(request);

                return WelcomeAnswer.Say(DiscordText.AccessRequestDeniedMember(request.Reason, askAgain > Clock() ? askAgain : null));
            }

            // Approved, and removed since: they ask again.
            return WelcomeAnswer.Say(DiscordText.WelcomeFormChanged);
        }

        private static WelcomeAnswer Sent(AccessRequest request) => WelcomeAnswer.Say(DiscordText.WelcomeSent(request.ContentTypes)) with { Waiting = request };

        private List<ContentType> Offered(IReadOnlyList<ContentType> types) => OfferedTypes().Where(t => types.Contains(t)).OrderBy(t => t).ToList();

        private static string Trimmed(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        // Counts a change, or says how long to wait when there were too many already.
        private TimeSpan? CountChange(int requestId)
        {
            var now = Clock();
            var changes = _changes.GetOrAdd(requestId, _ => new List<DateTime>());
            changes.RemoveAll(c => c <= now - ChangesWithin);

            if (changes.Count >= MostChanges)
            {
                return changes[0] + ChangesWithin - now;
            }

            changes.Add(now);
            return null;
        }

        // An admin's own request: their channel, the types they picked on auto-approve, the rest off.
        private async Task<string> ApproveAdminAsync(AccessRequest request)
        {
            var discordId = ulong.Parse(request.DiscordUserId);
            var levels = ContentTypes.Offered.ToDictionary(t => t, t => request.ContentTypes.Contains(t) ? AccessState.AutoApprove : AccessState.Off);
            var admin = _users.EnsureAdminUser(discordId, request.Username, request.DisplayName);
            var result = await DecideApprovedAsync(request.Id, levels, Actor.Discord(discordId, request.Username, admin.Id), DiscordText.AutomaticForAdmins, tellMember: false);

            return result.Success ? DiscordText.AdminChannelReady(_users.FindByDiscordId(discordId)?.PrivateChannelId) : result.Message;
        }

        private static async Task<T> OneAtATime<T>(ConcurrentDictionary<ulong, SemaphoreSlim> locks, ulong discordUserId, Func<Task<T>> work)
        {
            var gate = locks.GetOrAdd(discordUserId, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync();

            try
            {
                return await work();
            }
            finally
            {
                gate.Release();
            }
        }

        // Whoever asked, for the lock on their request: 0 for one that doesn't exist, which is then refused.
        private ulong Asker(int requestId) => ulong.TryParse(_requests.Find(requestId)?.DiscordUserId, out var id) ? id : 0;

        public Task<ServiceResult> ApproveAsync(int requestId, IDictionary<ContentType, AccessState> levels, Actor admin, string adminName) =>
            OneAtATime(_requestLocks, Asker(requestId), () => DecideApprovedAsync(requestId, levels, admin, adminName, tellMember: true));

        private async Task<ServiceResult> DecideApprovedAsync(int requestId, IDictionary<ContentType, AccessState> levels, Actor admin, string adminName, bool tellMember)
        {
            var request = _requests.Find(requestId);

            if (request == null)
            {
                return ServiceResult.Fail(DiscordText.AccessRequestNotFound);
            }

            if (request.Status != AccessRequestState.Pending)
            {
                return ServiceResult.Fail(DiscordText.AccessRequestAlreadyDecided);
            }

            var discordId = ulong.Parse(request.DiscordUserId);
            var existing = _users.FindByDiscordId(discordId);
            var alreadyIn = existing != null && existing.Status != UserStatus.Removed && existing.PrivateChannelId != null;

            if (!alreadyIn)
            {
                // Exactly what adding from the admin panel does: role, private channel, the chosen access.
                var added = await _users.AddAsync(discordId, levels, admin);

                if (!added.Success)
                {
                    return added;
                }
            }

            request.Status = AccessRequestState.Approved;
            request.Decided = Clock();
            request.DecidedByUserId = admin.UserId;
            request.DecidedByName = adminName;
            _requests.Update(request);

            var user = _users.FindByDiscordId(discordId);

            if (request.MediaProvider is { } provider && user != null && !_accounts.GetForUser(user.Id).Any(a => a.Provider == provider))
            {
                await _users.RequestMediaServerAccessAsync(user, discordId, provider, request.MediaUsername);
            }

            var outcome = DiscordText.AccessRequestApprovedCard(adminName, user?.PrivateChannelId);
            await CloseCardAsync(request, outcome);
            if (tellMember)
            {
                await TellAsync(discordId, DiscordText.AccessRequestApprovedMember(user?.PrivateChannelId));
            }

            _audit.Record(admin, "access.approve", "access-request", request.Id.ToString(), alreadyIn ? "already a member" : string.Join(", ", levels.Select(l => $"{l.Key}={l.Value}")));
            _events.PublishEvent(new AdminQueueChangedEvent());

            return ServiceResult.Ok(outcome);
        }

        public Task<ServiceResult> DenyAsync(int requestId, string reason, Actor admin, string adminName) =>
            OneAtATime(_requestLocks, Asker(requestId), () => DecideDeniedAsync(requestId, reason, admin, adminName));

        private async Task<ServiceResult> DecideDeniedAsync(int requestId, string reason, Actor admin, string adminName)
        {
            var request = _requests.Find(requestId);

            if (request == null)
            {
                return ServiceResult.Fail(DiscordText.AccessRequestNotFound);
            }

            if (request.Status != AccessRequestState.Pending)
            {
                return ServiceResult.Fail(DiscordText.AccessRequestAlreadyDecided);
            }

            request.Status = AccessRequestState.Denied;
            request.Decided = Clock();
            request.DecidedByUserId = admin.UserId;
            request.DecidedByName = adminName;
            request.Reason = Trimmed(reason);
            _requests.Update(request);

            var outcome = DiscordText.AccessRequestDeniedCard(request, adminName);
            await CloseCardAsync(request, outcome);
            await TellAsync(ulong.Parse(request.DiscordUserId), DiscordText.AccessRequestDeniedMember(request.Reason, AskAgainFrom(request)));

            _audit.Record(admin, "access.deny", "access-request", request.Id.ToString(), request.Reason);
            _events.PublishEvent(new AdminQueueChangedEvent());

            return ServiceResult.Ok(outcome);
        }

        public InteractionReply AdminCard(AccessRequest request) => new()
        {
            Content = DiscordText.AccessRequestAdminCard(request),
            Buttons = new List<InteractionButton>
            {
                new() { CustomId = $"{AccessRoutes.Approve}:{request.Id}", Label = DiscordText.ApproveAccessLabel, Style = ButtonStyle.Success },
                new() { CustomId = $"{AccessRoutes.Deny}:{request.Id}", Label = DiscordText.DenyLabel, Style = ButtonStyle.Danger }
            }
        };

        public async Task<ServiceResult> UnblockAsync(ulong discordUserId, Actor actor)
        {
            var guard = _guards.Find(discordUserId.ToString());

            if (guard?.Blocked == null)
            {
                return ServiceResult.Fail(DiscordText.NotBlocked);
            }

            Clear(guard);
            await CloseNoticeAsync(guard, DiscordText.Unblocked(discordUserId));

            if (_guildSetup.BlockedRoleId is { } role)
            {
                try
                {
                    await _gateway.RemoveRoleFromMemberAsync(discordUserId, role);
                }
                catch (Exception ex)
                {
                    _logger.Warn(ex, "Could not take the blocked role from {0}", discordUserId);
                }
            }

            _audit.Record(actor, "access.unblock", "member", discordUserId.ToString());

            return ServiceResult.Ok(DiscordText.Unblocked(discordUserId));
        }

        public async Task MemberRolesChangedAsync(ulong discordUserId, IReadOnlyList<ulong> roleIds)
        {
            var guard = _guards.Find(discordUserId.ToString());

            if (guard?.Blocked != null && _guildSetup.BlockedRoleId is { } role && !roleIds.Contains(role))
            {
                Clear(guard);
                await CloseNoticeAsync(guard, DiscordText.UnblockedByHand(discordUserId));
                _audit.Record(Actor.System, "access.unblock", "member", discordUserId.ToString(), "the blocked role was removed in Discord");
                _logger.Info("Member {0} is unblocked: their blocked role was removed in Discord", discordUserId);
            }
        }

        public async Task ReconcileBlocksAsync()
        {
            foreach (var guard in _guards.AllBlocked())
            {
                if (ulong.TryParse(guard.DiscordUserId, out var id) && await _gateway.GetMemberAsync(id) is { } member)
                {
                    await MemberRolesChangedAsync(id, member.RoleIds);
                }
            }
        }

        // Why this click can't open the form, or null when it can.
        private WelcomeAnswer Status(ulong discordUserId, DateTime now)
        {
            if (MemberAnswer(discordUserId) is { } member)
            {
                return member;
            }

            if (PendingFor(discordUserId) is { } pending)
            {
                return Sent(pending);
            }

            var last = _requests.ForMember(discordUserId.ToString()).LastOrDefault();

            if (last?.Status == AccessRequestState.Denied && AskAgainFrom(last) is { } from && from > now)
            {
                return WelcomeAnswer.Say(DiscordText.WelcomeDeniedWait(last.Reason, from));
            }

            return null;
        }

        // What someone who's in already is told, or null for anyone else.
        private WelcomeAnswer MemberAnswer(ulong discordUserId)
        {
            var user = _users.FindByDiscordId(discordUserId);

            if (user?.PrivateChannelId == null || user.Status == UserStatus.Removed)
            {
                return null;
            }

            return WelcomeAnswer.Say(user.Status == UserStatus.Suspended ? DiscordText.WelcomeSuspended : DiscordText.WelcomeAlreadyIn(user.PrivateChannelId));
        }

        private DateTime? AskAgainFrom(AccessRequest denied) =>
            _settings.DenialCooldownDays > 0 && denied.Decided.HasValue ? denied.Decided.Value.AddDays(_settings.DenialCooldownDays) : null;

        // A click that couldn't do anything: one row per person, rewritten, never a message to the admin, except the
        // one notice when it blocks them. A click that starts a cooldown is told how long to wait too, or only that when
        // they were already waiting.
        private async Task<WelcomeAnswer> CountAsync(ulong discordUserId, WelcomeGuard guard, DateTime now, WelcomeAnswer answer, bool isWaiting)
        {
            guard ??= new WelcomeGuard { DiscordUserId = discordUserId.ToString() };
            var outcome = SpamRules.Count(guard, now, _settings);
            _guards.Upsert(guard);

            switch (outcome)
            {
                case GuardOutcome.Blocked:
                    await BlockAsync(discordUserId, guard);
                    return WelcomeAnswer.Say(DiscordText.WelcomeBlockedNow);

                case GuardOutcome.ShortCooldown:
                case GuardOutcome.LongCooldown:
                    _logger.Info("Request access: member {0} is waiting {1} after repeated clicks", discordUserId, guard.CooldownUntil - now);
                    var wait = DiscordText.WelcomeSlowDown(guard.CooldownUntil.Value - now);
                    return isWaiting ? WelcomeAnswer.Say(wait) : answer with { Message = answer.Message + "\n" + wait };

                default:
                    return answer;
            }
        }

        private async Task BlockAsync(ulong discordUserId, WelcomeGuard guard)
        {
            _logger.Info("Member {0} is blocked from asking for access after repeated clicks", discordUserId);
            _audit.Record(Actor.System, "access.block", "member", discordUserId.ToString(), "repeated clicks on Request access");

            try
            {
                if (_guildSetup.BlockedRoleId is { } role)
                {
                    await _gateway.AddRoleToMemberAsync(discordUserId, role);
                }

                if (ulong.TryParse(_guildSetup.GetConfig()?.AdminChannelId, out var adminChannel))
                {
                    // One notice per person: an earlier block's notice makes way for this one.
                    if (ulong.TryParse(guard.NoticeMessageId, out var earlier))
                    {
                        await _gateway.DeleteMessageAsync(adminChannel, earlier);
                    }

                    var member = await _gateway.GetMemberAsync(discordUserId);
                    var notice = await _gateway.SendMessageAsync(adminChannel, new InteractionReply
                    {
                        Content = DiscordText.BlockedAdminNotice(discordUserId, member?.DisplayName),
                        Buttons = new List<InteractionButton> { new() { CustomId = $"{AccessRoutes.Unblock}:{discordUserId}", Label = DiscordText.UnblockLabel, Style = ButtonStyle.Secondary } }
                    });

                    guard.NoticeMessageId = notice.ToString();
                    _guards.SetFields(guard, g => g.NoticeMessageId);
                }
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Could not finish blocking {0} in Discord", discordUserId);
            }
        }

        // The block notice says it's lifted and loses its button.
        private async Task CloseNoticeAsync(WelcomeGuard guard, string outcome)
        {
            if (ulong.TryParse(_guildSetup.GetConfig()?.AdminChannelId, out var adminChannel) && ulong.TryParse(guard.NoticeMessageId, out var notice))
            {
                try
                {
                    await _gateway.EditMessageAsync(adminChannel, notice, new InteractionReply { Content = outcome });
                }
                catch (Exception ex)
                {
                    _logger.Debug(ex, "Could not update the block notice for {0}", guard.DiscordUserId);
                }
            }
        }

        private void Clear(WelcomeGuard guard)
        {
            guard.Blocked = null;
            guard.CooldownUntil = null;
            guard.LongCooldownStarted = null;
            guard.ClicksSinceLong = 0;
            guard.RecentClicks = null;
            _guards.Update(guard);
        }

        private async Task PostCardAsync(AccessRequest request)
        {
            if (!ulong.TryParse(_guildSetup.GetConfig()?.AdminChannelId, out var adminChannel))
            {
                return;
            }

            try
            {
                request.CardMessageId = (await _gateway.SendMessageAsync(adminChannel, AdminCard(request))).ToString();
                _requests.SetFields(request, r => r.CardMessageId);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Could not post the access request card for {0}", request.DisplayName);
            }
        }

        // The card in the admin channel shows the outcome and loses its buttons.
        private Task CloseCardAsync(AccessRequest request, string outcome) =>
            EditCardAsync(request, new InteractionReply { Content = DiscordText.AccessRequestAdminCard(request) + "\n" + outcome });

        private async Task EditCardAsync(AccessRequest request, InteractionReply shows)
        {
            if (!ulong.TryParse(_guildSetup.GetConfig()?.AdminChannelId, out var adminChannel) || !ulong.TryParse(request.CardMessageId, out var card))
            {
                return;
            }

            try
            {
                await _gateway.EditMessageAsync(adminChannel, card, shows);
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Could not update the access request card {0}", request.Id);
            }
        }

        // The outcome reaches the person privately. If their settings refuse messages from the server, they see it
        // the next time they press the button.
        private async Task TellAsync(ulong discordUserId, string message)
        {
            try
            {
                if (!await _gateway.SendDirectMessageAsync(discordUserId, new InteractionReply { Content = message }))
                {
                    _logger.Info("Member {0} doesn't accept private messages; they'll see the outcome when they press Request access", discordUserId);
                }
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Could not send member {0} the outcome of their access request", discordUserId);
            }
        }
    }
}
