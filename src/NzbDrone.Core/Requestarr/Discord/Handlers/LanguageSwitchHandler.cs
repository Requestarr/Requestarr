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
    // channel), and switching a request's show themselves (its card in the admin feed, or from /admin request). Admin
    // only, in the admin channel or the feed, as ApprovalHandler's buttons are.
    public class LanguageSwitchHandler : IInteractionHandler
    {
        private readonly ICallerResolver _callers;
        private readonly ILanguageSwitchService _switches;
        private readonly IRequestService _requests;
        private readonly IUserManagementService _users;
        private readonly IRequestFeed _feed;

        public LanguageSwitchHandler(ICallerResolver callers, ILanguageSwitchService switches, IRequestService requests, IUserManagementService users, IRequestFeed feed)
        {
            _callers = callers;
            _switches = switches;
            _requests = requests;
            _users = users;
            _feed = feed;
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

            if (caller.AdminButtonDenial != null)
            {
                await responder.Ephemeral(caller.AdminButtonDenial);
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
                    await SwitchOnCard(responder, caller.InFeedChannel, id, () => _switches.SwitchAsync(id, language, actor, adminName));
                    break;

                default:
                    await responder.Ephemeral(DiscordText.RequestNotFound);
                    break;
            }
        }

        // The ask's card shows the decision once it's made (the service edits it); the admin gets the outcome privately.
        private static async Task<ServiceResult> Privately(IInteractionResponder responder, Func<Task<ServiceResult>> action)
        {
            await responder.DeferAsync(ephemeral: true);
            var result = await action();
            await Tell(responder, result);

            return result;
        }

        // As ApprovalHandler's buttons: on the feed, a switch reposts the card at the bottom (the service does that) and a
        // late click reposts it as it stands; on a request card from /admin request, the card changes in place. The
        // outcome comes privately.
        private async Task SwitchOnCard(IInteractionResponder responder, bool inFeed, int requestId, Func<Task<ServiceResult>> action)
        {
            if (inFeed)
            {
                if (!(await Privately(responder, action)).Success && _requests.Find(requestId) is { } stale)
                {
                    await _feed.PostAsync(stale);
                }

                return;
            }

            await responder.DeferAsync();
            var result = await action();

            if (_requests.Find(requestId) is { } now)
            {
                await responder.EditAsync(_feed.CardFor(now));
            }

            await Tell(responder, result);
        }

        private static Task Tell(IInteractionResponder responder, ServiceResult result) =>
            responder.FollowupAsync(new InteractionReply { Content = DiscordLimits.Truncate(result.Message, DiscordLimits.MessageLength), Ephemeral = true });
    }
}
