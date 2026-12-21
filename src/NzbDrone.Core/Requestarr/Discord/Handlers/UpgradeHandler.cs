using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Library;
using Requestarr.Core.Upgrades;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Handlers
{
    // /upgrade {type} {title}: a member asks for a better copy of a title anywhere in the library (UpgradeService).
    // Type offers only the kinds the member can use; title is autocompleted from that kind's connections. Approve and
    // Deny on an ask's card in the admin channel are admin only, as a music quality switch's are.
    public class UpgradeHandler : IInteractionHandler
    {
        public const string TypeOption = "type";
        public const string TitleOption = "title";

        private readonly ICallerResolver _callers;
        private readonly IUpgradeService _upgrades;
        private readonly ILibraryPicker _picker;
        private readonly IBackendService _backends;
        private readonly IUserManagementService _users;

        public UpgradeHandler(ICallerResolver callers, IUpgradeService upgrades, ILibraryPicker picker, IBackendService backends, IUserManagementService users)
        {
            _callers = callers;
            _upgrades = upgrades;
            _picker = picker;
            _backends = backends;
            _users = users;
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.SlashCommand, UpgradeRoutes.Command),
            (InteractionKind.Autocomplete, UpgradeRoutes.Command),
            (InteractionKind.Button, UpgradeRoutes.Approve),
            (InteractionKind.Button, UpgradeRoutes.Deny)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var caller = _callers.Resolve(interaction);

            switch (interaction.Kind)
            {
                case InteractionKind.Autocomplete:
                    await responder.SuggestAsync(caller.UserDenial == null ? await ChoicesAsync(interaction, caller.User) : Array.Empty<InteractionChoice>());
                    return;
                case InteractionKind.Button:
                    await DecideAsync(interaction, responder, caller);
                    return;
                default:
                    await UpgradeAsync(interaction, responder, caller);
                    return;
            }
        }

        private async Task<IReadOnlyList<InteractionChoice>> ChoicesAsync(DiscordInteraction interaction, RequestarrUser user)
        {
            var typed = interaction.GetOption<string>(interaction.FocusedOption);

            if (interaction.FocusedOption == TypeOption)
            {
                return _picker.TypeChoices(user, typed);
            }

            return RequestHandler.ParseRequestType(interaction.GetOption<string>(TypeOption)) is { } type && _picker.CanUse(user, type)
                ? await _picker.TitleChoicesAsync(type, typed, false)
                : Array.Empty<InteractionChoice>();
        }

        private async Task UpgradeAsync(DiscordInteraction interaction, IInteractionResponder responder, CallerContext caller)
        {
            if (caller.UserDenial is { } denial)
            {
                await responder.Ephemeral(denial);
                return;
            }

            if (RequestHandler.ParseRequestType(interaction.GetOption<string>(TypeOption)) is not { } type || !ContentTypes.IsOffered(type))
            {
                await responder.Ephemeral(UpgradeText.TitleNotFound);
                return;
            }

            if (!_picker.CanUse(caller.User, type))
            {
                await responder.Ephemeral(DiscordText.AccessOff(type));
                return;
            }

            // A title from the type's own connections only: a value typed by hand can't reach another kind's.
            if (LibraryPicker.KeyOf(interaction.GetOption<string>(TitleOption)) is not { } key ||
                _backends.Find(key.BackendId)?.Implementation != BackendImplementations.ForContentType(type))
            {
                await responder.Ephemeral(UpgradeText.TitleNotFound);
                return;
            }

            // The app is asked a few things in turn, longer than Discord waits for an answer.
            await responder.DeferAsync();
            var result = await _upgrades.UpgradeAsync(caller.User, HandlerSupport.ActorFor(interaction, caller), key.BackendId, key.ItemId);
            await responder.EditAsync(new InteractionReply { Content = result.Message });
        }

        private async Task DecideAsync(DiscordInteraction interaction, IInteractionResponder responder, CallerContext caller)
        {
            if (caller.AdminButtonDenial != null)
            {
                await responder.Ephemeral(caller.AdminButtonDenial);
                return;
            }

            if (interaction.CustomIdArgs.Count == 0 || !int.TryParse(interaction.CustomIdArgs[0], out var id))
            {
                await responder.Ephemeral(UpgradeText.AskNotFound);
                return;
            }

            var admin = _users.EnsureAdminUser(interaction.UserId, interaction.Username, interaction.DisplayName);
            var actor = HandlerSupport.ActorFor(interaction, caller) with { UserId = admin.Id };
            var adminName = interaction.DisplayName ?? interaction.Username;

            await responder.DeferAsync(ephemeral: true);
            var result = interaction.Route == UpgradeRoutes.Approve
                ? await _upgrades.ApproveAsync(id, actor, adminName)
                : await _upgrades.DenyAsync(id, actor, adminName);

            await responder.FollowupAsync(new InteractionReply { Content = DiscordLimits.Truncate(result.Message, DiscordLimits.MessageLength), Ephemeral = true });
        }
    }
}
