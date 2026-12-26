using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Requestarr.Core.Anime;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Handlers
{
    // Admins deciding a member's ask to switch an anime show's language (Approve and Deny on its card in the admin
    // channel), and switching a request's show themselves (on its card). Admin only, in the admin channel, as
    // ApprovalHandler's buttons are.
    public class LanguageSwitchHandler : IInteractionHandler
    {
        private readonly ICallerResolver _callers;
        private readonly ILanguageSwitchService _switches;
        private readonly IRequestService _requests;
        private readonly IUserManagementService _users;
        private readonly Admin.IAdminCards _adminCards;

        public LanguageSwitchHandler(ICallerResolver callers, ILanguageSwitchService switches, IRequestService requests, IUserManagementService users, Admin.IAdminCards adminCards)
        {
            _callers = callers;
            _switches = switches;
            _requests = requests;
            _users = users;
            _adminCards = adminCards;
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.Button, RequestRoutes.ApproveLanguage),
            (InteractionKind.Button, RequestRoutes.DenyLanguage),
            (InteractionKind.Button, RequestRoutes.SwitchLanguage)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var caller = _callers.Resolve(interaction);

            if (caller.AdminDenial != null)
            {
                await responder.Ephemeral(caller.AdminDenial);
                return;
            }

            var args = interaction.CustomIdArgs;

            if (args.Count == 0 || !int.TryParse(args[0], out var id))
            {
                await responder.Ephemeral(DiscordText.RequestNotFound);
                return;
            }

            var admin = _users.EnsureAdminUser(interaction.UserId, interaction.Username, interaction.DisplayName);
            var actor = HandlerSupport.ActorFor(interaction, caller) with { UserId = admin.Id };
            var adminName = interaction.DisplayName ?? interaction.Username;

            switch (interaction.Route)
            {
                case RequestRoutes.ApproveLanguage:
                    await Privately(responder, () => _switches.ApproveAsync(id, actor, adminName));
                    break;

                case RequestRoutes.DenyLanguage:
                    await Privately(responder, () => _switches.DenyAsync(id, actor, adminName));
                    break;

                case RequestRoutes.SwitchLanguage when args.Count > 1 && AnimeDefaults.ParseKey(args[1]) is { } language:
                    await SwitchOnCard(responder, id, () => _switches.SwitchAsync(id, language, actor, adminName));
                    break;

                default:
                    await responder.Ephemeral(DiscordText.RequestNotFound);
                    break;
            }
        }

        // The ask's card shows the decision once it's made (the service edits it); the admin gets the outcome privately.
        private static async Task Privately(IInteractionResponder responder, Func<Task<ServiceResult>> action)
        {
            await responder.DeferAsync(ephemeral: true);
            await Tell(responder, await action());
        }

        // As ApprovalHandler's buttons: the card changes in place, and the outcome comes privately.
        private async Task SwitchOnCard(IInteractionResponder responder, int requestId, Func<Task<ServiceResult>> action)
        {
            await responder.DeferAsync();
            var result = await action();

            if (_requests.Find(requestId) is { } now)
            {
                await responder.EditAsync(_adminCards.CardFor(now));
            }

            await Tell(responder, result);
        }

        private static Task Tell(IInteractionResponder responder, ServiceResult result) =>
            responder.FollowupAsync(new InteractionReply { Content = DiscordLimits.Truncate(result.Message, DiscordLimits.MessageLength), Ephemeral = true });
    }
}
