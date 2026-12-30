using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Handlers
{
    // Buttons on the pinned user panel (own channel only). The admin panel's buttons are handled by
    // AdminConsoleHandler (and HelpHandler for Help).
    public class PanelHandler : IInteractionHandler
    {
        private readonly ICallerResolver _callers;
        private readonly IRequestService _requests;
        private readonly IUserManagementService _users;
        private readonly IMediaServerConnections _mediaServers;

        public PanelHandler(ICallerResolver callers, IRequestService requests, IUserManagementService users, IMediaServerConnections mediaServers)
        {
            _mediaServers = mediaServers;
            _callers = callers;
            _requests = requests;
            _users = users;
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.Button, PanelRoutes.MyRequests),
            (InteractionKind.Button, PanelRoutes.MyLimits),
            (InteractionKind.Button, PanelRoutes.LinkAccount),
            (InteractionKind.ModalSubmit, PanelRoutes.LinkAccountForm)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var caller = _callers.Resolve(interaction);

            if (caller.UserDenial != null)
            {
                await responder.Ephemeral(caller.UserDenial);
                return;
            }

            switch (interaction.Route)
            {
                case PanelRoutes.MyRequests:
                {
                    var list = _requests.List(caller.User, false, null, null);
                    await responder.Ephemeral(list.Any()
                        ? string.Join("\n", list.Take(RequestHandler.MaxListLines).Select(r => DiscordText.RequestLine(r, _requests.OwnerName(r), false)))
                        : DiscordText.NoRequests);
                    break;
                }

                case PanelRoutes.MyLimits:
                    await responder.Ephemeral(_requests.QuotaSummary(caller.User));
                    break;

                default:
                    await LinkAsync(caller.User, interaction, responder);
                    break;
            }
        }

        // The button is on the panel only while a media server is connected; an older panel's says so.
        private async Task LinkAsync(RequestarrUser user, DiscordInteraction interaction, IInteractionResponder responder)
        {
            if (_mediaServers.ToLinkOn() is not { } server)
            {
                await responder.Ephemeral(DiscordText.NoMediaServer);
                return;
            }

            if (interaction.Route == PanelRoutes.LinkAccount)
            {
                await responder.ShowModalAsync(RequestCards.LinkAccount(server));
                return;
            }

            interaction.Fields.TryGetValue(PanelRoutes.UsernameField, out var username);
            await responder.DeferAsync(ephemeral: true);
            var result = await _users.RequestMediaServerAccessAsync(user, interaction.UserId, server, username);
            await responder.Ephemeral(result.Message);
        }
    }
}
