using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Announcements;
using Requestarr.Core.Discord.Interactions;

namespace Requestarr.Core.Discord.Handlers
{
    // Read changes on the message that a newer version is out: every version this server hasn't got, only to whoever pressed it.
    public class NewVersionHandler : IInteractionHandler
    {
        private readonly ICallerResolver _callers;
        private readonly INewVersionService _versions;
        private readonly IReleaseEnvironment _environment;

        public NewVersionHandler(ICallerResolver callers, INewVersionService versions, IReleaseEnvironment environment)
        {
            _callers = callers;
            _versions = versions;
            _environment = environment;
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.Button, NewVersionText.ReadChangesRoute)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            if (!_callers.Resolve(interaction).RightServer)
            {
                await responder.Ephemeral(DiscordText.WrongServer);
                return;
            }

            var found = _versions.Out();

            if (found is not { Any: true })
            {
                await responder.Ephemeral(found == null ? NewVersionText.NotReadNow : NewVersionText.NoneLeft);
                return;
            }

            var cards = VersionCards.Full(found.Versions, _environment.IconSet == ReleaseEnvironment.Production);
            await responder.RespondAsync(cards[0]);

            foreach (var more in cards.Skip(1))
            {
                await responder.FollowupAsync(more);
            }
        }
    }
}
