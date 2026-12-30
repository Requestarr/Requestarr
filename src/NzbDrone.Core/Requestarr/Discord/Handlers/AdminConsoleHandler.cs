using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Handlers
{
    // Custom IDs of the admin console. {d} is the member's Discord ID; every click is checked again
    // on the server (admin, admin channel, the member's current state).
    public static class AdminRoutes
    {
        public const string Pick = "adm-pick";              // admin panel: Discord's member picker
        public const string Member = "adm-member";          // picker / users list: open a member card
        public const string Add = "adm-add";                // adm-add:{d}
        public const string Access = "adm-access";          // adm-access:{d}:{type}, value level (one menu per type)
        public const string More = "adm-more";              // adm-more:{d}: limit:{type}, requests
        public const string Limit = "adm-limit";            // adm-limit:{d}, value type -> form
        public const string LimitForm = "adm-limit-form";   // adm-limit-form:{d}:{type}
        public const string Plex = "adm-plex";              // adm-plex:{d}: their account on the media server
        public const string PlexPick = "adm-plex-pick";     // adm-plex-pick:{d}, value an account, invite or a page
        public const string PlexForm = "adm-plex-form";     // adm-plex-form:{d}: invite someone new
        public const string PlexUnlink = "adm-plex-unlink"; // asks first
        public const string PlexUnlinkConfirm = "adm-plex-unlink-ok";
        public const string Link = "adm-link";              // adm-link:{d}:{accessRequestId}:{a|d}
        public const string Suspend = "adm-suspend";
        public const string Unsuspend = "adm-unsuspend";
        public const string Remove = "adm-remove";          // asks first
        public const string RemoveConfirm = "adm-remove-ok";
        public const string Refresh = "adm-refresh";
        public const string Requests = "adm-requests";      // adm-requests:{d}
        public const string Request = "adm-request";        // menu: open a request card
        public const string LimitField = "limit";
        public const string DaysField = "days";
        public const string PlexField = "username";
    }

    // /admin user {member} and everything around it: member cards, the member picker, the users list,
    // and request cards opened from a member's requests. (/admin requests: AdminRequestsHandler.)
    public class AdminConsoleHandler : IInteractionHandler
    {
        private readonly ICallerResolver _callers;
        private readonly IUserManagementService _users;
        private readonly IRequestService _requests;
        private readonly Admin.IAdminCards _adminCards;
        private readonly IRequestarrUserRepository _userStore;
        private readonly IUserIdentityRepository _identities;
        private readonly IUserMediaAccessRepository _access;
        private readonly IMediaServerLinks _links;
        private readonly IMediaServerAccessRequestRepository _accessRequests;
        private readonly IBackendService _backends;
        private readonly IDiscordGuildGateway _gateway;
        private readonly Access.IWelcomeGuardRepository _guards;

        public AdminConsoleHandler(ICallerResolver callers,
                                   IUserManagementService users,
                                   IRequestService requests,
                                   Admin.IAdminCards adminCards,
                                   IRequestarrUserRepository userStore,
                                   IUserIdentityRepository identities,
                                   IUserMediaAccessRepository access,
                                   IMediaServerLinks links,
                                   IMediaServerAccessRequestRepository accessRequests,
                                   IBackendService backends,
                                   IDiscordGuildGateway gateway,
                                   Access.IWelcomeGuardRepository guards)
        {
            _guards = guards;
            _callers = callers;
            _users = users;
            _requests = requests;
            _adminCards = adminCards;
            _userStore = userStore;
            _identities = identities;
            _access = access;
            _links = links;
            _accessRequests = accessRequests;
            _backends = backends;
            _gateway = gateway;
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.SlashCommand, "admin user"),
            (InteractionKind.Button, PanelRoutes.AdminUsers),
            (InteractionKind.Button, AdminRoutes.Pick),
            (InteractionKind.SelectMenu, AdminRoutes.Member),
            (InteractionKind.Button, AdminRoutes.Add),
            (InteractionKind.SelectMenu, AdminRoutes.Access),
            (InteractionKind.SelectMenu, AdminRoutes.More),
            (InteractionKind.SelectMenu, AdminRoutes.Limit),
            (InteractionKind.ModalSubmit, AdminRoutes.LimitForm),
            (InteractionKind.Button, AdminRoutes.Plex),
            (InteractionKind.SelectMenu, AdminRoutes.PlexPick),
            (InteractionKind.ModalSubmit, AdminRoutes.PlexForm),
            (InteractionKind.Button, AdminRoutes.PlexUnlink),
            (InteractionKind.Button, AdminRoutes.PlexUnlinkConfirm),
            (InteractionKind.Button, AdminRoutes.Link),
            (InteractionKind.Button, AdminRoutes.Suspend),
            (InteractionKind.Button, AdminRoutes.Unsuspend),
            (InteractionKind.Button, AdminRoutes.Remove),
            (InteractionKind.Button, AdminRoutes.RemoveConfirm),
            (InteractionKind.Button, AdminRoutes.Refresh),
            (InteractionKind.Button, AdminRoutes.Requests),
            (InteractionKind.SelectMenu, AdminRoutes.Request)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var caller = _callers.Resolve(interaction);

            if (caller.AdminDenial != null)
            {
                await responder.Ephemeral(caller.AdminDenial);
                return;
            }

            var actor = HandlerSupport.ActorFor(interaction, caller);
            ulong.TryParse(First(interaction.CustomIdArgs), out var member);

            await (interaction.Route switch
            {
                "admin user" => OpenCardAsync(responder, interaction.GetSnowflake("member")),
                PanelRoutes.AdminUsers => responder.RespondAsync(UsersView()),
                AdminRoutes.Pick => responder.RespondAsync(MemberPicker()),
                AdminRoutes.Member => OpenCardAsync(responder, ParseMember(First(interaction.Values))),
                AdminRoutes.Request => OpenRequestAsync(interaction, responder),
                AdminRoutes.Requests => ShowRequestsAsync(responder, member),

                // Everything below acts on the member named in the custom ID.
                _ when member == 0 => responder.Ephemeral(DiscordText.MemberNotFound),
                AdminRoutes.Refresh => responder.UpdateMessageAsync(await MemberCard(member)),
                AdminRoutes.Remove => responder.UpdateMessageAsync(await MemberCard(member, confirmRemove: true)),
                AdminRoutes.Limit => ShowLimitFormAsync(responder, member, HandlerSupport.ParseType(First(interaction.Values))),
                AdminRoutes.Plex => ShowAccountsAsync(responder, member, 0),
                AdminRoutes.PlexPick => PickAccountAsync(interaction, responder, member, actor),
                AdminRoutes.PlexUnlink => AskUnlinkAsync(responder, member),
                AdminRoutes.Access => ChangeAccessAsync(interaction, responder, member, actor),
                AdminRoutes.More => HandleMoreAsync(interaction, responder, member),
                AdminRoutes.LimitForm => SaveLimitAsync(interaction, responder, member, actor),
                AdminRoutes.Add or AdminRoutes.Suspend or AdminRoutes.Unsuspend or AdminRoutes.RemoveConfirm or AdminRoutes.Link or AdminRoutes.PlexForm or AdminRoutes.PlexUnlinkConfirm => ChangeMemberAsync(interaction, responder, member, actor),
                _ => Task.CompletedTask
            });
        }

        private async Task OpenCardAsync(IInteractionResponder responder, ulong? member)
        {
            if (member == null)
            {
                await responder.Ephemeral(DiscordText.MemberNotFound);
                return;
            }

            await responder.RespondAsync(Ephemeral(await MemberCard(member.Value)));
        }

        private async Task OpenRequestAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var request = int.TryParse(First(interaction.Values), out var id) ? _requests.Find(id) : null;

            if (request == null)
            {
                await responder.Ephemeral(DiscordText.RequestNotFound);
                return;
            }

            await responder.RespondAsync(Ephemeral(_adminCards.CardFor(request)));
        }

        private async Task ShowRequestsAsync(IInteractionResponder responder, ulong member)
        {
            var user = _users.FindByDiscordId(member);
            var list = user == null ? new List<Request>() : _requests.List(user, false, null, null);
            await responder.RespondAsync(RequestList(DiscordText.MemberRequestsHeader(user?.DisplayName ?? member.ToString(), list.Count), list));
        }

        private static async Task ShowLimitFormAsync(IInteractionResponder responder, ulong member, ContentType? type)
        {
            if (type == null)
            {
                await responder.Ephemeral(DiscordText.TypeNotOffered);
                return;
            }

            await responder.ShowModalAsync(LimitForm(member, type.Value));
        }

        // A type's access menu: the card changes in place and nothing else is posted, unless
        // something needs saying (an error, or a type users can't see yet).
        private async Task ChangeAccessAsync(DiscordInteraction interaction, IInteractionResponder responder, ulong member, Actor actor)
        {
            var result = SetAccess(interaction, member, actor);
            await responder.UpdateMessageAsync(await MemberCard(member));

            if (!result.Success)
            {
                await responder.FollowupAsync(Private(result));
            }
            else if (AccessChoice(interaction) is { Type: { } type, Level: not AccessState.Off } && !_backends.EverConnected(type))
            {
                await responder.FollowupAsync(Private(ServiceResult.Ok(DiscordText.NotConnectedYet(_users.FindByDiscordId(member)?.DisplayName ?? member.ToString(), type))));
            }
        }

        private async Task HandleMoreAsync(DiscordInteraction interaction, IInteractionResponder responder, ulong member)
        {
            var parts = First(interaction.Values)?.Split(':') ?? Array.Empty<string>();

            switch (parts.ElementAtOrDefault(0))
            {
                case "limit" when HandlerSupport.ParseType(parts.ElementAtOrDefault(1)) is { } limitType:
                    await responder.ShowModalAsync(LimitForm(member, limitType));
                    return;

                default:
                    await ShowRequestsAsync(responder, member);
                    return;
            }
        }

        // Their account on the media server and the ones it can be, read from the server: acknowledge first.
        private async Task ShowAccountsAsync(IInteractionResponder responder, ulong member, int page)
        {
            await responder.DeferAsync();
            await responder.EditAsync(_users.FindByDiscordId(member) is { } user
                ? MediaAccountCards.Picker(member, user.DisplayName, _links.ChoicesFor(user.Id), page)
                : await MemberCard(member));
        }

        // The menu of accounts: another page, the form to invite someone, the one they have already, or a new one.
        private async Task PickAccountAsync(DiscordInteraction interaction, IInteractionResponder responder, ulong member, Actor actor)
        {
            var picked = First(interaction.Values);

            if (PagedOptions.PageOf(picked) is { } page)
            {
                await ShowAccountsAsync(responder, member, page);
            }
            else if (picked == MediaAccountCards.Invite)
            {
                await responder.ShowModalAsync(MediaAccountCards.InviteForm(member));
            }
            else if (picked == MediaAccountCards.Current)
            {
                await responder.UpdateMessageAsync(await MemberCard(member));
            }
            else
            {
                await ChangeMemberAsync(interaction, responder, member, actor);
            }
        }

        // What unlinking does is read from the server: acknowledge first.
        private async Task AskUnlinkAsync(IInteractionResponder responder, ulong member)
        {
            await responder.DeferAsync();

            // Unlinked meanwhile, from the web app or another copy of the card: the card as it is now.
            var link = _users.FindByDiscordId(member) is { } user ? _links.Of(user.Id) : null;

            await responder.EditAsync(link == null
                ? await MemberCard(member)
                : MediaAccountCards.ConfirmUnlink(member, _links.ServerFor(link.MemberId), link));
        }

        // The card changes in place, the outcome comes privately.
        private async Task SaveLimitAsync(DiscordInteraction interaction, IInteractionResponder responder, ulong member, Actor actor)
        {
            var result = SetLimit(interaction, member, actor);

            await responder.UpdateMessageAsync(await MemberCard(member));
            await responder.FollowupAsync(Private(result));
        }

        // Changes that call Discord several times, or the media server: acknowledge first.
        private async Task ChangeMemberAsync(DiscordInteraction interaction, IInteractionResponder responder, ulong member, Actor actor)
        {
            await responder.DeferAsync();
            var result = interaction.Route switch
            {
                AdminRoutes.Add => await _users.AddAsync(member, new Dictionary<ContentType, AccessState>(), actor),
                AdminRoutes.Suspend => await _users.SuspendAsync(member, actor),
                AdminRoutes.Unsuspend => await _users.UnsuspendAsync(member, actor),
                AdminRoutes.RemoveConfirm => await _users.RemoveAsync(member, actor),
                AdminRoutes.PlexForm => WithMember(member, id => _links.Link(id, interaction.Fields.GetValueOrDefault(AdminRoutes.PlexField), actor)),
                AdminRoutes.PlexPick => WithMember(member, id => LinkPicked(id, First(interaction.Values), actor)),
                AdminRoutes.PlexUnlinkConfirm => WithMember(member, id => _links.Unlink(id, actor)),
                _ => await DecideLink(interaction, actor)
            };

            await responder.EditAsync(await MemberCard(member));
            await responder.FollowupAsync(Private(result));
        }

        private ServiceResult SetAccess(DiscordInteraction interaction, ulong member, Actor actor)
        {
            var (type, level) = AccessChoice(interaction);

            return type == null || level == null ? ServiceResult.Fail(DiscordText.TypeNotOffered) : _users.SetAccess(member, type.Value, level.Value, actor);
        }

        private ServiceResult SetLimit(DiscordInteraction interaction, ulong member, Actor actor)
        {
            var type = HandlerSupport.ParseType(interaction.CustomIdArgs.ElementAtOrDefault(1));
            interaction.Fields.TryGetValue(AdminRoutes.LimitField, out var limitText);
            interaction.Fields.TryGetValue(AdminRoutes.DaysField, out var daysText);

            // The service checks the range, for the portal too.
            if (type == null || !int.TryParse(limitText?.Trim(), out var limit) || !TryReadDays(daysText, out var days))
            {
                return ServiceResult.Fail(DiscordText.InvalidLimit);
            }

            return _users.SetQuota(member, type.Value, limit, days, actor);
        }

        // An empty days box means the default week.
        private static bool TryReadDays(string text, out int days)
        {
            days = 7;

            return string.IsNullOrWhiteSpace(text) || int.TryParse(text.Trim(), out days);
        }

        private ServiceResult WithMember(ulong member, Func<int, ServiceResult> act) =>
            _users.FindByDiscordId(member) is { } user ? act(user.Id) : ServiceResult.Fail(DiscordText.NotARequestarrUser);

        // Picked by its share on the server, read again: someone else may have been linked to it since the menu was
        // shown.
        private ServiceResult LinkPicked(int memberId, string shareId, Actor actor)
        {
            var choices = _links.ChoicesFor(memberId);

            return choices.Accounts.FirstOrDefault(a => a.Id == shareId) is { } account
                ? _links.Link(memberId, account.Account, actor)
                : ServiceResult.Fail(choices.Error ?? DiscordText.AccountGone);
        }

        // One menu per type ("adm-access:{d}:{type}", value the level), or the older single menu
        // ("adm-access:{d}", value "type:level").
        private static (ContentType? Type, AccessState? Level) AccessChoice(DiscordInteraction interaction)
        {
            var value = First(interaction.Values) ?? string.Empty;
            var typeArg = interaction.CustomIdArgs.ElementAtOrDefault(1);

            if (typeArg != null)
            {
                return (HandlerSupport.ParseType(typeArg), HandlerSupport.ParseLevel(value));
            }

            var parts = value.Split(':');
            return (HandlerSupport.ParseType(parts.ElementAtOrDefault(0)), HandlerSupport.ParseLevel(parts.ElementAtOrDefault(1)));
        }

        private static InteractionReply MemberPicker() => new()
        {
            Content = DiscordText.PickMemberPrompt,
            Ephemeral = true,
            SelectMenu = new InteractionSelectMenu { Kind = SelectMenuKind.User, CustomId = AdminRoutes.Member, Placeholder = DiscordText.PickMemberPlaceholder }
        };

        private static InteractionModal LimitForm(ulong member, ContentType type) => new()
        {
            CustomId = $"{AdminRoutes.LimitForm}:{member}:{Key(type)}",
            Title = $"{DiscordText.LimitTitle}: {DiscordText.Label(type)}",
            Fields = new List<InteractionTextField>
            {
                new(AdminRoutes.LimitField, DiscordText.LimitField, Required: true, MaxLength: 4, Paragraph: false),
                new(AdminRoutes.DaysField, DiscordText.DaysField, Required: false, MaxLength: 3, Paragraph: false)
            }
        };

        private async Task<ServiceResult> DecideLink(DiscordInteraction interaction, Actor actor)
        {
            var args = interaction.CustomIdArgs;

            if (!int.TryParse(args.ElementAtOrDefault(1), out var requestId))
            {
                return ServiceResult.Fail(DiscordText.AccessRequestNotFound);
            }

            return await _users.DecideAccessRequestAsync(requestId, args.ElementAtOrDefault(2) == "a", actor, interaction.DisplayName ?? interaction.Username);
        }

        // Everything that applies to the member right now, and nothing else.
        public async Task<InteractionReply> MemberCard(ulong member, bool confirmRemove = false)
        {
            var user = _users.FindByDiscordId(member);
            var blocked = _guards.Find(member.ToString())?.Blocked;

            if (user == null || user.Status == UserStatus.Removed || user.PrivateChannelId == null)
            {
                return await NotAddedCard(member, user, blocked);
            }

            var lines = new List<string> { _users.Info(member).Message };

            if (blocked.HasValue)
            {
                lines.Add(DiscordText.BlockedLine(blocked.Value));
            }

            var access = _access.GetForUser(user.Id);

            var pending = _accessRequests.GetPendingForUser(user.Id);

            foreach (var link in pending)
            {
                lines.Add(DiscordText.PendingLink(link.Provider, link.Username, link.OwnsServer));
            }

            if (confirmRemove)
            {
                lines.Add(DiscordText.ConfirmRemove(user.DisplayName));

                return new InteractionReply
                {
                    Content = DiscordLimits.Truncate(string.Join("\n", lines), DiscordLimits.MessageLength),
                    Buttons = new List<InteractionButton>
                    {
                        new() { CustomId = $"{AdminRoutes.RemoveConfirm}:{member}", Label = DiscordText.ConfirmRemoveLabel, Style = ButtonStyle.Danger },
                        new() { CustomId = $"{AdminRoutes.Refresh}:{member}", Label = DiscordText.KeepLabel, Style = ButtonStyle.Secondary }
                    }
                };
            }

            var menus = CardMenus(member, access);

            return new InteractionReply
            {
                Content = DiscordLimits.Truncate(string.Join("\n", lines), DiscordLimits.MessageLength),
                SelectMenu = menus[0],
                MoreMenus = menus.Skip(1).ToList(),
                Buttons = CardButtons(member, user, blocked, pending)
            };
        }

        // Someone who was never added, was removed, or has no channel: the card offers to add them.
        private async Task<InteractionReply> NotAddedCard(ulong member, RequestarrUser user, DateTime? blocked)
        {
            var guildMember = await _gateway.GetMemberAsync(member);
            var name = user?.DisplayName ?? guildMember?.DisplayName ?? guildMember?.Username ?? member.ToString();
            var intro = user?.Status == UserStatus.Removed ? _users.Info(member).Message + "\n" : string.Empty;
            var blockedLine = blocked.HasValue ? DiscordText.BlockedLine(blocked.Value) + "\n" : string.Empty;
            var buttons = new List<InteractionButton> { new() { CustomId = $"{AdminRoutes.Add}:{member}", Label = DiscordText.AddMemberLabel, Style = ButtonStyle.Success } };

            // An admin who never needed a channel of their own can still have an account.
            if (user != null && MediaServerLinks.CanBeLinked(user))
            {
                buttons.AddRange(MediaAccountButtons(member, user));
            }

            if (blocked.HasValue)
            {
                buttons.Add(UnblockButton(member));
            }

            return new InteractionReply { Content = blockedLine + intro + DiscordText.MemberNotAdded(name, member), Buttons = buttons };
        }

        // Discord allows five rows: one access menu per type (3), a "More…" menu (limits, their requests), and one row
        // of buttons. Which Sonarr or Radarr takes a request follows what is asked for, never the member.
        private List<InteractionSelectMenu> CardMenus(ulong member, List<UserMediaAccess> access)
        {
            var menus = ContentTypes.Offered.Select(type =>
            {
                var current = access.FirstOrDefault(a => a.ContentType == type)?.State ?? _backends.DefaultAccess(type);

                return new InteractionSelectMenu
                {
                    CustomId = $"{AdminRoutes.Access}:{member}:{Key(type)}",
                    Placeholder = DiscordText.AccessSelectPlaceholder(type),
                    Options = AccessStates.Shown
                        .Select(state => new InteractionSelectOption($"{DiscordText.Label(type)}: {DiscordText.LevelLabel(state)}", LevelKey(state), null, state == current)).ToList()
                };
            }).ToList();

            var more = ContentTypes.Offered.Select(type => new InteractionSelectOption(DiscordText.LimitOption(type, access.FirstOrDefault(a => a.ContentType == type)), $"limit:{Key(type)}")).ToList();
            more.Add(new InteractionSelectOption(DiscordText.TheirRequestsLabel, "requests"));
            menus.Add(new InteractionSelectMenu { CustomId = $"{AdminRoutes.More}:{member}", Placeholder = DiscordText.MorePlaceholder, Options = more });

            return menus;
        }

        private List<InteractionButton> CardButtons(ulong member, RequestarrUser user, DateTime? blocked, List<MediaServerAccessRequest> pending)
        {
            var buttons = MediaAccountButtons(member, user).ToList();
            buttons.Add(user.Status == UserStatus.Suspended
                ? new InteractionButton { CustomId = $"{AdminRoutes.Unsuspend}:{member}", Label = DiscordText.UnsuspendLabel, Style = ButtonStyle.Success }
                : new InteractionButton { CustomId = $"{AdminRoutes.Suspend}:{member}", Label = DiscordText.SuspendLabel, Style = ButtonStyle.Secondary });
            buttons.Add(new InteractionButton { CustomId = $"{AdminRoutes.Remove}:{member}", Label = DiscordText.RemoveLabel, Style = ButtonStyle.Danger });

            if (blocked.HasValue)
            {
                buttons.Add(UnblockButton(member));
            }

            foreach (var link in pending.Take(1))
            {
                buttons.Add(new InteractionButton { CustomId = $"{AdminRoutes.Link}:{member}:{link.Id}:a", Label = DiscordText.ApproveLinkLabel(link.Provider.ToString()), Style = ButtonStyle.Success });
                buttons.Add(new InteractionButton { CustomId = $"{AdminRoutes.Link}:{member}:{link.Id}:d", Label = DiscordText.DenyLinkLabel(link.Provider.ToString()), Style = ButtonStyle.Danger });
            }

            return buttons;
        }

        // None with no media server connected: there's nothing to link them on.
        private IEnumerable<InteractionButton> MediaAccountButtons(ulong member, RequestarrUser user)
        {
            if (_links.ServerFor(user.Id) is { } server)
            {
                yield return new InteractionButton { CustomId = $"{AdminRoutes.Plex}:{member}", Label = DiscordText.MediaAccountLabel(server, _links.IsLinked(user.Id)), Style = ButtonStyle.Secondary };
            }
        }

        private static InteractionButton UnblockButton(ulong member) =>
            new() { CustomId = $"{Access.AccessRoutes.Unblock}:{member}", Label = DiscordText.UnblockLabel, Style = ButtonStyle.Secondary };

        // A list of requests with a menu that opens their cards.
        private InteractionReply RequestList(string header, IReadOnlyList<Request> requests)
        {
            var lines = new List<string> { header };
            lines.AddRange(requests.Take(RequestHandler.MaxListLines).Select(r => DiscordText.RequestLine(r, _requests.OwnerName(r), true)));

            var reply = new InteractionReply
            {
                Content = DiscordLimits.Truncate(string.Join("\n", lines), DiscordLimits.MessageLength),
                Ephemeral = true,
                SelectMenu = requests.Any()
                    ? new InteractionSelectMenu
                    {
                        CustomId = AdminRoutes.Request,
                        Placeholder = DiscordText.PickRequestPlaceholder,
                        Options = requests.Take(DiscordLimits.ChoicesPerMenu).Select(r => new InteractionSelectOption(DiscordText.RequestChoice(r, _requests.OwnerName(r)), r.Id.ToString())).ToList()
                    }
                    : null
            };

            return reply;
        }

        private InteractionReply UsersView()
        {
            var users = _userStore.All().Where(u => u.Status != UserStatus.Removed && u.PrivateChannelId != null).OrderBy(u => u.DisplayName).ToList();
            var lines = new List<string> { DiscordText.UsersHeader(users.Count) };
            lines.AddRange(users.Select(u => DiscordText.UserLine(u, _access.GetForUser(u.Id))));
            var ids = users.Select(u => (User: u, Discord: _identities.GetForUser(u.Id).FirstOrDefault(i => i.Provider == UserIdentity.DiscordProvider)?.ExternalId)).Where(x => x.Discord != null).ToList();

            return new InteractionReply
            {
                Content = users.Any() ? DiscordLimits.Truncate(string.Join("\n", lines), DiscordLimits.MessageLength) : DiscordText.NoUsers,
                Ephemeral = true,
                SelectMenu = ids.Any()
                    ? new InteractionSelectMenu
                    {
                        CustomId = AdminRoutes.Member,
                        Placeholder = DiscordText.PickMemberPlaceholder,
                        Options = ids.Take(DiscordLimits.ChoicesPerMenu).Select(x => new InteractionSelectOption(x.User.DisplayName, x.Discord, DiscordText.Label(x.User.Status))).ToList()
                    }
                    : null,
                Buttons = new List<InteractionButton> { new() { CustomId = AdminRoutes.Pick, Label = DiscordText.PanelMembers, Style = ButtonStyle.Secondary } }
            };
        }

        private static InteractionReply Ephemeral(InteractionReply card) => new()
        {
            Content = card.Content,
            Embeds = card.Embeds,
            Buttons = card.Buttons,
            SelectMenu = card.SelectMenu,
            MoreMenus = card.MoreMenus,
            Ephemeral = true
        };

        private static string First(IReadOnlyList<string> values) => values.Count > 0 ? values[0] : null;

        private static ulong? ParseMember(string value) => ulong.TryParse(value, out var id) ? id : null;

        private static InteractionReply Private(ServiceResult result) =>
            new() { Content = DiscordLimits.Truncate(result.Message, DiscordLimits.MessageLength), Ephemeral = true };

        private static string Key(ContentType type) => type switch
        {
            ContentType.Tv => "tv",
            ContentType.Music => "music",
            _ => "movie"
        };

        private static string LevelKey(AccessState state) => state switch
        {
            AccessState.Off => "off",
            AccessState.AutoApprove => "auto",
            _ => "approval"
        };
    }
}
