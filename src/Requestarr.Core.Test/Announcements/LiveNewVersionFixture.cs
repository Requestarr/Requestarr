using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Configuration;
using Requestarr.Core.Announcements;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Test.Framework;
using Requestarr.Test.Common.Categories;
using ChannelPermissions = Requestarr.Core.Discord.Gateway.ChannelPermissions;

namespace Requestarr.Core.Test.Announcements
{
    // Live: what GitHub really has for beta servers, read as one that runs the first build; then the message about a made-up
    // newer version (docker/new-version.md) in a hidden channel of the bot's own on the dev server, read back from
    // Discord when it's posted, looked at again, when a still newer version is out, and once the server is updated. The
    // channel is removed afterwards, pass or fail, and the running dev stack isn't touched. Nothing is published anywhere.
    //   set -a; . docker/secrets.env; set +a
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveNewVersionFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LiveNewVersionFixture : DbTest
    {
        private const string StillNewer = "## 1.2.0001\n\n### For admins\n- **Before you upgrade:** back up your data.\n- **New compose file:** it has a new setting.\n\n";

        private DiscordSocketClient _client;
        private ulong _channel;
        private string _published;
        private NewVersionService _versions;
        private NewVersionNotice _notice;

        [Test]
        public async Task admins_are_told_of_a_newer_version_in_the_test_server()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.Token))
            {
                Assert.Ignore("DEV_DISCORD_BOT_TOKEN not set");
            }

            await GitHubAsync();

            try
            {
                await ConnectAsync();
                await ToldAsync();
            }
            finally
            {
                if (_channel != 0)
                {
                    await Mocker.Resolve<IDiscordGuildGateway>().DeleteChannelAsync(_channel);
                }

                if (_client != null)
                {
                    await _client.StopAsync();
                    await _client.DisposeAsync();
                }

                Log("[cleanup] its channel is gone");
            }
        }

        private async Task GitHubAsync()
        {
            Mocker.SetConstant<IConfigRepository>(Mocker.Resolve<ConfigRepository>());
            UseRealHttp();
            Mocker.GetMock<IReleaseEnvironment>().Setup(e => e.IconSet).Returns(ReleaseEnvironment.Beta);
            var published = await Mocker.Resolve<ReleaseFeed>().ReadAsync();
            var versions = published.Changes.For(null).Versions(new HashSet<string>());

            Log($"[github] the newest beta that has been out for a day: {BuildInfo.Display(versions[0].Version)}, published {published.Published:u}; {versions.Count} versions in its changelog");
            versions[0].Version.Should().BeGreaterThan(new Version(0, 7, 4));
            published.Published.Should().BeBefore(DateTime.UtcNow - ReleaseFeed.OutFor);
        }

        private async Task ConnectAsync()
        {
            var ready = new TaskCompletionSource();
            _client = new DiscordSocketClient(new DiscordSocketConfig { GatewayIntents = GatewayIntents.Guilds });
            _client.Ready += () =>
            {
                ready.TrySetResult();
                return Task.CompletedTask;
            };
            await _client.LoginAsync(TokenType.Bot, LiveDev.Token);
            await _client.StartAsync();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(60));

            var settings = new DiscordSettingsStore();
            settings.Set(LiveDev.Settings());
            Mocker.SetConstant<IDiscordSettingsStore>(settings);
            var host = new Mock<IDiscordClientHost>();
            host.SetupGet(h => h.Client).Returns(_client);
            host.SetupGet(h => h.State).Returns(DiscordBotState.Connected);
            var gateway = new DiscordNetGateway(host.Object, settings);
            Mocker.SetConstant<IDiscordGuildGateway>(gateway);
            const ChannelPermissions use = ChannelPermissions.ViewChannel | ChannelPermissions.SendMessages | ChannelPermissions.ReadMessageHistory | ChannelPermissions.EmbedLinks;
            _channel = await gateway.CreateTextChannelAsync("new-version-check", null, null, new[]
            {
                new PermissionOverwrite(LiveDev.GuildId, OverwriteTarget.Role, ChannelPermissions.None, ChannelPermissions.ViewChannel),
                new PermissionOverwrite(_client.CurrentUser.Id, OverwriteTarget.Member, use, ChannelPermissions.None)
            });

            Mocker.GetMock<IGuildSetupService>().Setup(g => g.GetConfig()).Returns(new DiscordGuildConfig { AdminChannelId = _channel.ToString() });
            Mocker.GetMock<IReleaseEnvironment>().Setup(e => e.IconSet).Returns(ReleaseEnvironment.Production);
            Mocker.GetMock<IReleaseFeed>().Setup(f => f.ReadAsync()).ReturnsAsync(() => new PublishedChangelog(DateTime.UtcNow, ChangelogSource.FromMarkdown(_published)));
            Mocker.SetConstant<IConfigService>(Mocker.Resolve<ConfigService>());
            Mocker.SetConstant<IMediaServerConnections>(new FakeMediaServers());
            _versions = Mocker.Resolve<NewVersionService>();
            Mocker.SetConstant<INewVersionService>(_versions);
            _notice = Mocker.Resolve<NewVersionNotice>();
            Run(new Version(0, 7, 72));
        }

        private void Run(Version version)
        {
            _versions.CurrentVersion = () => version;
            _notice.CurrentVersion = () => version;
        }

        private async Task ToldAsync()
        {
            _published = File.ReadAllText(RepoFiles.Path("docker", "new-version.md"));
            await _notice.CheckAsync();
            await _notice.CheckAsync();
            var told = await OnlyAsync("[told]");
            told.Embeds.Single().Title.Should().Be("Requestarr 1.1 is out");
            told.Embeds.Single().Description.Should().Be("Watch history, and 6 more changes.\n**Before you upgrade:** Update Radarr to version 6 first.");
            told.Flags.Should().HaveFlag(MessageFlags.SuppressNotification, "it's posted silently");
            told.EditedTimestamp.Should().BeNull("a second look changes nothing");
            var buttons = told.Components.OfType<ActionRowComponent>().SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
            buttons.Select(b => b.Label).Should().Equal("Read changes", "How to update");
            buttons[1].Url.Should().Be("https://github.com/Requestarr/Requestarr/blob/main/docs/setup-guide.md#34-updating");

            _published = _published.Replace("## 1.1.0001", StillNewer + "## 1.1.0001");
            await _notice.CheckAsync();
            var newer = await OnlyAsync("[still newer]");
            newer.Id.Should().Be(told.Id, "the same message, changed");
            newer.Embeds.Single().Title.Should().Be("Requestarr 1.2 is out");
            newer.Embeds.Single().Description.Should().Contain("- **1.1.0001:** Update Radarr to version 6 first.\n- **1.2.0001:** Back up your data.").And.Contain("/v1.2.0001/");

            Run(new Version(1, 2, 1));
            await _notice.CheckAsync();
            var left = await MessagesAsync();
            Log($"[updated] messages left once the server runs 1.2: {left.Length}");
            left.Should().BeEmpty();
        }

        private async Task<IMessage> OnlyAsync(string step)
        {
            var message = (await MessagesAsync()).Should().ContainSingle().Subject;
            Log($"{step} {message.Embeds.Single().Title}\n{message.Embeds.Single().Description}");

            return message;
        }

        private async Task<IMessage[]> MessagesAsync() =>
            (await ((IMessageChannel)await _client.Rest.GetChannelAsync(_channel)).GetMessagesAsync(20).FlattenAsync()).ToArray();

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
