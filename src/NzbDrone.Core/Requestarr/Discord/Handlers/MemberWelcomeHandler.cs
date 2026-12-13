using System.Collections.Generic;
using System.Threading.Tasks;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Imports;

namespace Requestarr.Core.Discord.Handlers
{
    // Bring over my old requests, on a member's welcome: their imported requests posted in their channel as cards, the
    // way /history does, then the welcome loses the note and the button. Only that member, or an admin, can press it.
    public class MemberWelcomeHandler : IInteractionHandler
    {
        private readonly ICallerResolver _callers;
        private readonly IHistoryPosting _history;
        private readonly IMemberWelcome _welcome;

        public MemberWelcomeHandler(ICallerResolver callers, IHistoryPosting history, IMemberWelcome welcome)
        {
            _callers = callers;
            _history = history;
            _welcome = welcome;
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.Button, MemberWelcomeRoutes.BringOver)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var caller = _callers.Resolve(interaction);

            if (interaction.CustomIdArgs.Count != 1 || !int.TryParse(interaction.CustomIdArgs[0], out var userId) || !(caller.IsAdmin || caller.User?.Id == userId))
            {
                await responder.Ephemeral(DiscordText.NotYourOldRequests);
                return;
            }

            await responder.DeferAsync(ephemeral: true);
            var result = _history.PostMember(userId, HandlerSupport.ActorFor(interaction, caller));
            await _welcome.EnsureAsync(userId);
            await responder.Ephemeral(result.Message);
        }
    }
}
