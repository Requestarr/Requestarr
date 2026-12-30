using NzbDrone.Core.HealthCheck;
using NzbDrone.Core.Localization;
using Requestarr.Core.Discord.Gateway;

namespace Requestarr.Core.Discord
{
    [CheckOn(typeof(DiscordStatusChangedEvent))]
    public class DiscordHealthCheck : HealthCheckBase
    {
        private readonly IDiscordClientHost _host;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IGuildSetupService _guildSetup;

        public DiscordHealthCheck(IDiscordClientHost host, IDiscordGuildGateway gateway, IGuildSetupService guildSetup, ILocalizationService localizationService)
            : base(localizationService)
        {
            _host = host;
            _gateway = gateway;
            _guildSetup = guildSetup;
        }

        public override HealthCheck Check()
        {
            return _host.State switch
            {
                DiscordBotState.Connected when _gateway.IsConnected && !_gateway.CanPinMessages => Problem(HealthCheckResult.Warning, HealthCheckReason.DiscordMissingPermission, DiscordText.MissingPinMessages, HealthCheck.Troubleshooting),
                DiscordBotState.Connected when _guildSetup.IsUpdatesChannelRefused => Problem(HealthCheckResult.Warning, HealthCheckReason.DiscordMissingPermission, DiscordText.NoUpdatesChannel, HealthCheck.Troubleshooting),
                DiscordBotState.Connected => new HealthCheck(GetType()),
                DiscordBotState.NotConfigured => Problem(HealthCheckResult.Warning, HealthCheckReason.DiscordNotConfigured, "The Discord bot isn't set up yet. Add its token under Settings, Connections, Discord bot.", "#51-connect-the-bot"),
                DiscordBotState.Connecting => Problem(HealthCheckResult.Warning, HealthCheckReason.DiscordDisconnected, "The Discord bot is connecting.", "#51-connect-the-bot"),
                _ => Problem(HealthCheckResult.Error, HealthCheckReason.DiscordDisconnected, $"The Discord bot is not connected{(_host.LastError != null ? ": " + _host.LastError : string.Empty)}", "#51-connect-the-bot")
            };
        }

        private HealthCheck Problem(HealthCheckResult result, HealthCheckReason reason, string message, string wikiFragment)
        {
            return new HealthCheck(GetType(), result, reason, message, wikiFragment);
        }
    }
}
