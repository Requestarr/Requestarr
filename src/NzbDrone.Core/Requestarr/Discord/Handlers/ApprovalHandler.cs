using System.Collections.Generic;
using System.Threading.Tasks;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Handlers
{
    // The buttons on approval cards and request cards (/admin request, and a request in trouble), and the deny / cancel
    // forms they open. Admin only, in the admin channel.
    public class ApprovalHandler : IInteractionHandler
    {
        private readonly ICallerResolver _callers;
        private readonly IRequestService _requests;
        private readonly IUserManagementService _users;
        private readonly Admin.IAdminCards _adminCards;

        public ApprovalHandler(ICallerResolver callers, IRequestService requests, IUserManagementService users, Admin.IAdminCards adminCards)
        {
            _callers = callers;
            _requests = requests;
            _users = users;
            _adminCards = adminCards;
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.Button, RequestRoutes.Available),
            (InteractionKind.Button, RequestRoutes.Approve),
            (InteractionKind.Button, RequestRoutes.Deny),
            (InteractionKind.Button, RequestRoutes.AdminCancel),
            (InteractionKind.ModalSubmit, RequestRoutes.DenyReason),
            (InteractionKind.ModalSubmit, RequestRoutes.CancelReason)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var caller = _callers.Resolve(interaction);

            if (caller.AdminDenial != null)
            {
                await responder.Ephemeral(caller.AdminDenial);
                return;
            }

            if (!TryId(interaction, out var requestId))
            {
                await responder.Ephemeral(DiscordText.RequestNotFound);
                return;
            }

            var current = _requests.Find(requestId);
            var isApproval = current != null && interaction.MessageId?.ToString() == current.AdminMessageId;

            var admin = _users.EnsureAdminUser(interaction.UserId, interaction.Username, interaction.DisplayName);
            var actor = HandlerSupport.ActorFor(interaction, caller) with { UserId = admin.Id };
            var adminName = interaction.DisplayName ?? interaction.Username;

            var id = requestId;

            switch (interaction.Route)
            {
                case RequestRoutes.Available:
                    await Done(responder, isApproval, id, () => _requests.MarkAvailableAsync(id, actor, adminName));
                    break;

                case RequestRoutes.Approve:
                    await Done(responder, isApproval, id, () => _requests.ApproveAsync(id, actor, adminName));
                    break;

                // Deny and Cancel ask for a reason first (optional for Cancel), unless it's too late.
                case RequestRoutes.Deny when current?.Status != RequestStatus.Pending:
                    await Done(responder, isApproval, id, () => Task.FromResult(current == null ? Users.ServiceResult.Fail(DiscordText.RequestNotFound) : Users.ServiceResult.Fail(DiscordText.NotPending(id, current.Status))));
                    break;

                case RequestRoutes.Deny:
                    await responder.ShowModalAsync(RequestCards.DenyReason(id));
                    break;

                case RequestRoutes.AdminCancel when current == null || !RequestService.AdminCanCancel(current):
                    await Done(responder, isApproval, id, () => _requests.AdminCancelAsync(id, null, actor, adminName));
                    break;

                case RequestRoutes.AdminCancel:
                    await responder.ShowModalAsync(RequestCards.CancelReason(id));
                    break;

                case RequestRoutes.CancelReason:
                {
                    interaction.Fields.TryGetValue(RequestRoutes.ReasonField, out var reason);
                    await Done(responder, isApproval, id, () => _requests.AdminCancelAsync(id, reason, actor, adminName));
                    break;
                }

                case RequestRoutes.DenyReason:
                {
                    interaction.Fields.TryGetValue(RequestRoutes.ReasonField, out var reason);
                    await Done(responder, isApproval, id, () => _requests.DenyAsync(id, reason, actor, adminName));
                    break;
                }
            }
        }

        // Approval card: it shows the request's real state (no buttons once decided) and a late click
        // gets a private note. Request card: it changes in place to the request's card as it now stands,
        // and the outcome comes privately.
        private async Task Done(IInteractionResponder responder, bool isApproval, int id, System.Func<Task<Users.ServiceResult>> action)
        {
            if (isApproval)
            {
                await RefreshCard(responder, id, await action());
                return;
            }

            await responder.DeferAsync();
            var outcome = await action();

            if (_requests.Find(id) is { } now)
            {
                await responder.EditAsync(_adminCards.CardFor(now));
            }

            await responder.FollowupAsync(new InteractionReply { Content = DiscordLimits.Truncate(outcome.Message, DiscordLimits.MessageLength), Ephemeral = true });
        }

        // The card shows the request's real state, without buttons once decided; a late click
        // also gets a private note saying why nothing happened.
        private async Task RefreshCard(IInteractionResponder responder, int id, Users.ServiceResult result)
        {
            var request = _requests.Find(id);

            if (request == null)
            {
                await responder.Ephemeral(result.Message);
                return;
            }

            var decidedBy = _requests.DecidedBy(request);
            await responder.UpdateMessageAsync(new InteractionReply { Content = DiscordText.DecidedCard(request, _requests.OwnerName(request), decidedBy), KeepEmbeds = true });

            if (!result.Success)
            {
                await responder.Ephemeral(result.Message);
            }
        }

        private static bool TryId(DiscordInteraction interaction, out int id)
        {
            id = 0;
            return interaction.CustomIdArgs.Count == 1 && int.TryParse(interaction.CustomIdArgs[0], out id);
        }
    }
}
