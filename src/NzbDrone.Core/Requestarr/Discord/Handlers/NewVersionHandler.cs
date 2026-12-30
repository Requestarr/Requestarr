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

        public NewVersionHandler(ICallerResolver callers, INewVersionService versions)
        {
            _callers = callers;
            _versions = versions;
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

            var versions = _versions.Out()?.Versions;
            var news = versions?.Where(v => v.HasNews).ToList();

            if (news is not { Count: > 0 })
            {
                await responder.Ephemeral(versions == null ? NewVersionText.NotReadNow : NewVersionText.NoneLeft);
                return;
            }

            var cards = VersionCards.Full(news);
            await responder.RespondAsync(cards[0]);

            foreach (var more in cards.Skip(1))
            {
                await responder.FollowupAsync(more);
            }
        }
    }
}
