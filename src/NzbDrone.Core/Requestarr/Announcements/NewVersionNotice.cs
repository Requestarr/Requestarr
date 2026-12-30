using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using NLog;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Configuration.Events;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;

namespace Requestarr.Core.Announcements
{
    // Once a day: is a newer version out?
    public class NewVersionCheckCommand : Command
    {
        public override bool SendUpdatesToClient => false;
    }

    // The message as posted. Text: what it says, so it's edited only when that changes.
    public record ToldVersion(ulong Channel, ulong Message, string Version, string Text);

    // Tells the admins that a newer version is out, before they upgrade. It never installs anything.
    public class NewVersionNotice : IExecute<NewVersionCheckCommand>, IHandleAsync<ApplicationStartedEvent>, IHandleAsync<DiscordReadyEvent>, IHandleAsync<ConfigSavedEvent>
    {
        // Of the bot's own in the channel, to see whether the message is still there.
        private const int MessagesLookedThrough = 100;

        private readonly INewVersionService _versions;
        private readonly IReleaseEnvironment _environment;
        private readonly IGuildSetupService _guildSetup;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IConfigService _config;
        private readonly Logger _logger;

        // One at a time: a start and the bot connecting never post it twice.
        private readonly SemaphoreSlim _telling = new(1, 1);

        private bool _wasOn;

        public NewVersionNotice(INewVersionService versions, IReleaseEnvironment environment, IGuildSetupService guildSetup, IDiscordGuildGateway gateway, IConfigService config, Logger logger)
        {
            _versions = versions;
            _environment = environment;
            _guildSetup = guildSetup;
            _gateway = gateway;
            _config = config;
            _logger = logger;
        }

        // Settable so tests can be an older or newer version.
        public Func<Version> CurrentVersion { get; set; } = () => BuildInfo.Version;

        public void Execute(NewVersionCheckCommand message) => CheckAsync().GetAwaiter().GetResult();

        public void HandleAsync(ApplicationStartedEvent message)
        {
            _wasOn = _config.TellNewVersions;
            CheckAsync().GetAwaiter().GetResult();
        }

        public void HandleAsync(DiscordReadyEvent message) => TellAsync().GetAwaiter().GetResult();

        public void HandleAsync(ConfigSavedEvent message)
        {
            if (_config.TellNewVersions == _wasOn)
            {
                return;
            }

            _wasOn = !_wasOn;
            CheckAsync().GetAwaiter().GetResult();
        }

        // Looks for newer versions, then makes the admin channel say what was found.
        public async Task CheckAsync()
        {
            await _versions.LookAsync();
            await TellAsync();
        }

        // The one message, as it should be now: posted, changed in place, or gone.
        private async Task TellAsync()
        {
            await _telling.WaitAsync();

            try
            {
                await ShowAsync(Told());
            }
            catch (Exception ex)
            {
                // The bot isn't connected yet, or Discord refused: the next look, or the bot connecting, tells it.
                _logger.Debug(ex, "Could not tell the admins about a newer version now");
            }
            finally
            {
                _telling.Release();
            }
        }

        private async Task ShowAsync(ToldVersion told)
        {
            if (!ulong.TryParse(_guildSetup.GetConfig()?.AdminChannelId, out var channel))
            {
                return;
            }

            var found = _versions.Out();

            if (found is { Any: true })
            {
                await PostOrEditAsync(told, found, channel);
            }
            else if (told != null && (found != null || Version.Parse(told.Version) <= Changelog.Release(CurrentVersion())))
            {
                await TakeAwayAsync(told);
            }
        }

        // When Discord wouldn't take it away, it stays remembered, for the next look.
        private async Task TakeAwayAsync(ToldVersion told)
        {
            if (await _gateway.DeleteMessageAsync(told.Channel, told.Message) ||
                (await _gateway.GetOwnMessagesAsync(told.Channel, MessagesLookedThrough)).All(m => m.Id != told.Message))
            {
                _config.NewVersionTold = string.Empty;
            }
        }

        private async Task PostOrEditAsync(ToldVersion told, NewVersions found, ulong channel)
        {
            var version = found.Versions[0].Version.ToString();
            var message = NewVersionText.Message(found, _environment.IconSet == ReleaseEnvironment.Beta);
            var text = $"{message.Embeds[0].Title}\n{message.Embeds[0].Description}";

            if (told != null && told.Channel == channel)
            {
                if (told.Text == text)
                {
                    return;
                }

                // One an admin deleted has been read: only a still newer version is told again.
                if (await _gateway.EditMessageAsync(channel, told.Message, message) || told.Version == version)
                {
                    Remember(told with { Version = version, Text = text });
                    return;
                }
            }

            var id = await _gateway.SendMessageAsync(channel, message);
            Remember(new ToldVersion(channel, id, version, text));
            _logger.Info("Told the admins that {0}", message.Embeds[0].Title);
        }

        private ToldVersion Told() =>
            _config.NewVersionTold.IsNotNullOrWhiteSpace() ? JsonConvert.DeserializeObject<ToldVersion>(_config.NewVersionTold) : null;

        private void Remember(ToldVersion told) => _config.NewVersionTold = JsonConvert.SerializeObject(told);
    }
}
