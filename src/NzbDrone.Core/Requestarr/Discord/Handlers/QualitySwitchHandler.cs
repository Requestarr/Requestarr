using System.Collections.Generic;
using System.Threading.Tasks;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Music;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Handlers
{
    // Admins deciding a member's ask to lower an artist's quality: Approve and Deny on its card in the admin channel.
    // Admin only, as LanguageSwitchHandler's buttons are; the card shows the decision and the outcome comes privately.
    public class QualitySwitchHandler : IInteractionHandler
    {
        private readonly ICallerResolver _callers;
        private readonly IQualitySwitchService _switches;
        private readonly IUserManagementService _users;

        public QualitySwitchHandler(ICallerResolver callers, IQualitySwitchService switches, IUserManagementService users)
        {
            _callers = callers;
            _switches = switches;
            _users = users;
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.Button, MusicRoutes.ApproveQuality),
            (InteractionKind.Button, MusicRoutes.DenyQuality)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var caller = _callers.Resolve(interaction);

            if (caller.AdminButtonDenial != null)
            {
                await responder.Ephemeral(caller.AdminButtonDenial);
                return;
            }

            if (interaction.CustomIdArgs.Count == 0 || !int.TryParse(interaction.CustomIdArgs[0], out var id))
            {
                await responder.Ephemeral(MusicText.QualityAskNotFound);
                return;
            }

            var admin = _users.EnsureAdminUser(interaction.UserId, interaction.Username, interaction.DisplayName);
            var actor = HandlerSupport.ActorFor(interaction, caller) with { UserId = admin.Id };
            var adminName = interaction.DisplayName ?? interaction.Username;

            await responder.DeferAsync(ephemeral: true);
            var result = interaction.Route == MusicRoutes.ApproveQuality
                ? await _switches.ApproveAsync(id, actor, adminName)
                : await _switches.DenyAsync(id, actor, adminName);

            await responder.FollowupAsync(new InteractionReply { Content = DiscordLimits.Truncate(result.Message, DiscordLimits.MessageLength), Ephemeral = true });
        }
    }
}
