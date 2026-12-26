using System.Collections.Generic;
using System.Threading.Tasks;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Requests;

namespace Requestarr.Core.Discord.Handlers
{
    // Follow on a feed card, for members. The answer is only for whoever pressed.
    public class FeedHandler : IInteractionHandler
    {
        private readonly ICallerResolver _callers;
        private readonly IRequestService _requests;

        public FeedHandler(ICallerResolver callers, IRequestService requests)
        {
            _callers = callers;
            _requests = requests;
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[] { (InteractionKind.Button, RequestRoutes.FeedFollow) };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var caller = _callers.Resolve(interaction);

            if (caller.MemberDenial is { } denial)
            {
                await responder.Ephemeral(denial);
                return;
            }

            await responder.Ephemeral(interaction.CustomIdArgs.Count == 1 && int.TryParse(interaction.CustomIdArgs[0], out var id)
                ? _requests.FollowFromFeed(id, caller.User, HandlerSupport.ActorFor(interaction, caller))
                : DiscordText.RequestNotFound);
        }
    }
}
