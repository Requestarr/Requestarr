using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Library;
using Requestarr.Core.Upgrades;

namespace Requestarr.Core.Discord.Handlers
{
    // /upgrade {title}: a member asks for a better copy of a title anywhere in the library (UpgradeService). Title is
    // autocompleted from every kind the member can use; the rest happens on a card only they see (UpgradeCards): pick
    // the resolution and quality, then Upgrade. Approve and Deny on an ask's card in the admin channel are admin only,
    // as a music quality switch's are.
    public class UpgradeHandler : IInteractionHandler
    {
        public const string TitleOption = "title";

        private readonly ICallerResolver _callers;
        private readonly IUpgradeService _upgrades;
        private readonly ILibraryPicker _picker;
        private readonly Users.IUserManagementService _users;

        public UpgradeHandler(ICallerResolver callers, IUpgradeService upgrades, ILibraryPicker picker, Users.IUserManagementService users)
        {
            _callers = callers;
            _upgrades = upgrades;
            _picker = picker;
            _users = users;
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.SlashCommand, UpgradeRoutes.Command),
            (InteractionKind.Autocomplete, UpgradeRoutes.Command),
            (InteractionKind.Button, UpgradeRoutes.Approve),
            (InteractionKind.Button, UpgradeRoutes.Deny),
            (InteractionKind.SelectMenu, UpgradeRoutes.Tier),
            (InteractionKind.SelectMenu, UpgradeRoutes.Quality),
            (InteractionKind.Button, UpgradeRoutes.Go),
            (InteractionKind.Button, UpgradeRoutes.Cancel)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var caller = _callers.Resolve(interaction);

            if (interaction.Route is UpgradeRoutes.Approve or UpgradeRoutes.Deny)
            {
                await DecideAsync(interaction, responder, caller);
                return;
            }

            if (interaction.Kind == InteractionKind.Autocomplete)
            {
                await responder.SuggestAsync(caller.UserDenial is { } denied
                    ? HandlerSupport.Denied(denied)
                    : await _picker.TitleChoicesAsync(caller.User, caller.IsAdmin, interaction.GetOption<string>(TitleOption), withFiles: false));
                return;
            }

            if (caller.UserDenial is { } denial)
            {
                await responder.Ephemeral(denial);
                return;
            }

            switch (interaction.Route)
            {
                case UpgradeRoutes.Cancel:
                    await responder.DeferAsync();
                    await responder.DeleteOriginalAsync();
                    return;
                case UpgradeRoutes.Go:
                    await UpgradeAsync(interaction, responder, caller);
                    return;
                case UpgradeRoutes.Command:
                    await OpenAsync(interaction, responder, caller);
                    return;
                default:
                    await PickAsync(interaction, responder, caller);
                    return;
            }
        }

        private async Task OpenAsync(DiscordInteraction interaction, IInteractionResponder responder, CallerContext caller)
        {
            if (_picker.TitleOf(interaction.GetOption<string>(TitleOption)) is not { } key)
            {
                await responder.Ephemeral(UpgradeText.TitleNotFound);
                return;
            }

            if (!_picker.CanUse(caller.User, caller.IsAdmin, key.Type))
            {
                await responder.Ephemeral(DiscordText.AccessOff(key.Type));
                return;
            }

            // The app is asked for the title and its profiles, longer than Discord waits for an answer.
            await responder.DeferAsync(ephemeral: true);
            await responder.EditAsync(await CardAsync(key, null, null));
        }

        // A resolution or quality picked on the card: the card again, with the pick.
        private async Task PickAsync(DiscordInteraction interaction, IInteractionResponder responder, CallerContext caller)
        {
            var args = interaction.CustomIdArgs;

            if (CardKey(args, caller) is not { } key)
            {
                await responder.Ephemeral(UpgradeText.ChoiceGone);
                return;
            }

            // A resolution starts its qualities over at the best; a quality keeps the resolution it was picked under.
            var value = interaction.Values.Count > 0 ? interaction.Values[0] : null;
            var resolutionPicked = interaction.Route == UpgradeRoutes.Tier;
            var tierText = resolutionPicked ? value : args.ElementAtOrDefault(2);
            int? tier = int.TryParse(tierText, out var parsed) ? parsed : null;
            var pick = resolutionPicked ? null : value;

            await responder.DeferAsync();
            await responder.EditAsync(await CardAsync(key, tier, pick));
        }

        // The card with the picks so far, or why there's nothing to offer.
        private async Task<InteractionReply> CardAsync(LibraryKey key, int? tier, string pick)
        {
            var view = await _upgrades.ViewAsync(key.BackendId, key.ItemId);

            return view.Message != null
                ? new InteractionReply { Content = view.Message, Ephemeral = true }
                : UpgradeCards.Card(view, key.Type == Users.ContentType.Music, tier, pick);
        }

        private async Task UpgradeAsync(DiscordInteraction interaction, IInteractionResponder responder, CallerContext caller)
        {
            var args = interaction.CustomIdArgs;

            if (CardKey(args, caller) is not { } key)
            {
                await responder.Ephemeral(UpgradeText.ChoiceGone);
                return;
            }

            if (!int.TryParse(args.ElementAtOrDefault(2), out var profileId))
            {
                await responder.Ephemeral(UpgradeText.PickFirst);
                return;
            }

            // The card loses its buttons at once, so a second press can't ask twice; then it becomes the answer.
            await responder.UpdateMessageAsync(new InteractionReply { Content = UpgradeText.Working, Ephemeral = true });
            var result = await _upgrades.UpgradeAsync(caller.User, HandlerSupport.ActorFor(interaction, caller), key.BackendId, key.ItemId, profileId);
            await responder.EditAsync(new InteractionReply { Content = result.Message, Ephemeral = true });
        }

        // The title a card is for, from its custom ID's "{connection}:{title}", while the caller can still use its kind.
        private LibraryKey CardKey(IReadOnlyList<string> args, CallerContext caller) =>
            args.Count >= 2 && _picker.TitleOf($"{args[0]}:{args[1]}") is { } key && _picker.CanUse(caller.User, caller.IsAdmin, key.Type) ? key : null;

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
