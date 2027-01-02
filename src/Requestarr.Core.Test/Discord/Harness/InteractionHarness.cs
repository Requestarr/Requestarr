using System.Collections.Generic;
using System.Threading.Tasks;
using NLog;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Discord.Waiting;

namespace Requestarr.Core.Test.Discord.Harness
{
    public record InteractionRun(DispatchOutcome Outcome, RecordingResponder Responder)
    {
        public InteractionReply LastReply => Responder.LastReply;
    }

    // Feeds simulated slash commands and component clicks through the real dispatcher into
    // the handlers under test, and records the replies. Later phases pass real handlers built
    // with Mocker (service layer mocked or backed by the test database).
    public class InteractionHarness
    {
        private readonly InteractionDispatcher _dispatcher;

        // When set, request messages live in this fake server (see RecordingResponder).
        public FakeDiscordGuild Guild { get; set; }

        public InteractionHarness(params IInteractionHandler[] handlers)
            : this((IEnumerable<IInteractionHandler>)handlers)
        {
        }

        // OpenCards: set to keep track of what members have open, as in the real bot.
        public InteractionHarness(IEnumerable<IInteractionHandler> handlers, IOpenCards openCards = null)
        {
            _dispatcher = new InteractionDispatcher(handlers, LogManager.GetLogger(nameof(InteractionHarness)), openCards);
        }

        public InteractionDispatcher Dispatcher => _dispatcher;

        public async Task<InteractionRun> SendAsync(DiscordInteraction interaction)
        {
            var responder = Guild == null ? new RecordingResponder() : new RecordingResponder(Guild, interaction.ChannelId, interaction.MessageId, interaction.Kind == InteractionKind.SlashCommand);
            var outcome = await _dispatcher.DispatchAsync(interaction with { IsOnCards = Guild?.IsOnCards(interaction.ChannelId, interaction.MessageId) == true }, responder);

            return new InteractionRun(outcome, responder);
        }

        public Task<InteractionRun> SendAsync(FakeInteraction interaction) => SendAsync(interaction.Build());

        // An admin command from before the /admin commands, done the way it is done now.
        public Task<InteractionRun> SendAsync(OldAdminCommand command) => command.RunAsync();
    }
}
