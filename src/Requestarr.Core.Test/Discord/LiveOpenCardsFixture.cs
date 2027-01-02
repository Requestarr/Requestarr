using System;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.Rest;
using Discord.WebSocket;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Handlers;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Discord.Waiting;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.Subtitles;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Upgrades;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.Discord
{
    // Live: the test member's own channel on the dev server, posted and edited by the dev bot, with the library standing in
    // for a real one. With a search open, a request of theirs becomes available: nothing is posted below it until they
    // finish, or five minutes after their last press (the clock is moved, not waited for). Two updates about one request are
    // one message, one that waits through a restart is posted once, and with nothing open it's posted at once. Every card's
    // edge is read back from Discord. Removes the member's channel. Never runs in CI (ManualTest).
    //   set -a; . docker/secrets.env; set +a; export QA_CHECKS_LANE=lane1-
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveOpenCardsFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LiveOpenCardsFixture : OpenCardScenario
    {
        private const int MessagesRead = 100;
        private const int FirstMovie = 700001;
        private const int MovieCount = 6;

        private DiscordSocketClient _client;
        private DiscordNetGateway _gateway;
        private RestGuildUser _member;
        private ulong _channel;
        private LiveLeftovers _leftovers;
        private int _nextMovie;

        protected override IDirectMessages DirectMessages => _gateway;

        protected override DiscordSettings ServerSettings()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.Token))
            {
                Assert.Ignore("DEV_DISCORD_BOT_TOKEN not set");
            }

            return LiveDev.Settings();
        }

        // A second connection of the dev bot, with no handlers of its own.
        protected override IDiscordGuildGateway ConnectServer(IDiscordSettingsStore settings)
        {
            var ready = new TaskCompletionSource();
            _client = new DiscordSocketClient(new DiscordSocketConfig { GatewayIntents = DiscordClientHost.Intents });
            _client.Ready += () =>
            {
                ready.TrySetResult();
                return Task.CompletedTask;
            };
            _client.LoginAsync(TokenType.Bot, LiveDev.Token).GetAwaiter().GetResult();
            _client.StartAsync().GetAwaiter().GetResult();
            ready.Task.WaitAsync(LiveDev.ReadyTimeout).GetAwaiter().GetResult();

            var host = new Mock<IDiscordClientHost>();
            host.SetupGet(h => h.Client).Returns(_client);
            host.SetupGet(h => h.State).Returns(DiscordBotState.Connected);

            return _gateway = new DiscordNetGateway(host.Object, settings, new CurrentHeldUpdates(() => HeldUpdates));
        }

        [SetUp]
        public async Task TheMemberAndTheirMovies()
        {
            Harness.Guild = null;
            _member = LiveTestMembers.Pick(await (await _client.Rest.GetGuildAsync(LiveDev.GuildId)).GetUsersAsync().FlattenAsync())[0];
            await LiveLeftovers.RemoveMemberChannelAsync(_gateway, _member.Username);
            await AdminAsync(FakeInteraction.Button($"{AdminRoutes.Add}:{_member.Id}"));
            await AdminAsync(FakeInteraction.SelectMenu($"{AdminRoutes.Access}:{_member.Id}:movie", "approval"));
            _channel = ulong.Parse(Users.FindByDiscordId(_member.Id).PrivateChannelId);
            _leftovers = new LiveLeftovers(_gateway);
            await _leftovers.NoteAsync(AdminChannel, FeedChannel, ulong.Parse(Config.AdminFeedChannelId));
            _nextMovie = FirstMovie;
            Radarr.Catalog.AddRange(Enumerable.Range(FirstMovie, MovieCount).Select(id => new MediaLookupResult { TmdbId = id, Title = $"Example Movie {id - FirstMovie + 1}", Year = 2020 }));
            Log($"[setup] {_member.Username} added");
        }

        [TearDown]
        public async Task CleanUp()
        {
            if (_client == null)
            {
                return;
            }

            if (_leftovers != null)
            {
                var (removed, left) = await _leftovers.RemoveAsync();
                Log($"[cleanup] posts removed: {removed}; left: {left}");
                await LiveLeftovers.RemoveMemberChannelAsync(_gateway, _member.Username);
            }

            await _client.StopAsync();
            await _client.DisposeAsync();
        }

        [Test]
        public async Task updates_wait_while_a_search_or_card_is_open_and_open_ones_stand_out()
        {
            await FinishedAsync();
            await LeftAloneAsync();
            await TwoUpdatesAsync();
            await RestartedAsync();
            await NothingOpenAsync();
            await CommandCardsAsync();
            await RemoveCardAsync();
        }

        private async Task FinishedAsync()
        {
            var request = await SentAsync();
            var search = await SearchAsync();
            (await EdgeAsync("search", "an open search", search)).Should().Be(OpenCardLook.Color);

            await Arrived(request);
            (await BelowAsync(search)).Should().BeEmpty("nothing is posted below an open search");

            var results = Pick(Dune);
            var details = await PressAsync(results.OnMessage(search));
            (await EdgeAsync("search", "the title's details card", details)).Should().Be(OpenCardLook.Color);
            await PressAsync(FakeInteraction.Button($"{RequestRoutes.Results}:movie:dune").OnMessage(details));
            (await EdgeAsync("search", "back to the results", details)).Should().Be(OpenCardLook.Color);
            details = await PressAsync(results.OnMessage(details));
            (await BelowAsync(details)).Should().BeEmpty("the card is open too");
            Log("[search] a request became available meanwhile: nothing posted below it");

            await PressAsync(FakeInteraction.Button($"{RequestRoutes.Make}:movie:{Dune}").OnMessage(details));
            (await EdgeAsync("finished", "the card once requested", details)).Should().NotBe(OpenCardLook.Color).And.NotBe(OpenCardLook.LeftColor);
            await PostedOnceAsync("finished", details, request);
        }

        private async Task LeftAloneAsync()
        {
            var request = await SentAsync();
            var search = await SearchAsync();
            await Arrived(request);

            await LeftFor(TimeSpan.FromMinutes(4));
            (await BelowAsync(search)).Should().BeEmpty();
            (await EdgeAsync("left", "4 minutes after the last press", search)).Should().Be(OpenCardLook.Color);

            await LeftFor(TimeSpan.FromMinutes(1));
            (await EdgeAsync("left", "5 minutes after the last press", search)).Should().Be(OpenCardLook.LeftColor);
            await PostedOnceAsync("left", search, request);

            var details = await PressAsync(Pick(DuneTwo).OnMessage(search));
            (await EdgeAsync("left", "a title that can be requested, picked from the gray search", details)).Should().Be(OpenCardLook.Color);
            await LeftFor(OpenCards.OpenFor);
        }

        private async Task TwoUpdatesAsync()
        {
            var request = await AskedForAsync();
            var search = await SearchAsync();
            await AdminAsync(FakeInteraction.Button($"{RequestRoutes.Approve}:{request.Id}"));
            await Arrived(Reload(request.Id));
            (await BelowAsync(search)).Should().BeEmpty();

            await LeftFor(OpenCards.OpenFor);
            await PostedOnceAsync("two updates", search, request);
        }

        private async Task RestartedAsync()
        {
            var request = await SentAsync();
            var search = await SearchAsync();
            await Arrived(request);

            Restart();
            await OpenCards.CheckAsync();
            (await BelowAsync(search)).Should().BeEmpty("the search is still open");

            await LeftFor(OpenCards.OpenFor);
            await OpenCards.CheckAsync();
            await PostedOnceAsync("restart", search, request);
        }

        private async Task NothingOpenAsync()
        {
            var request = await SentAsync();
            var last = (await _gateway.GetOwnMessagesAsync(_channel, MessagesRead)).Max(m => m.Id);

            await Arrived(request);

            await PostedOnceAsync("nothing open", last, request);
        }

        private async Task CommandCardsAsync()
        {
            var title = $"{Instance("Radarr").Id}:{DuneInTheLibrary()}";

            foreach (var command in new[] { ReplaceRoutes.Command, UpgradeRoutes.Command, RepairRoutes.Command, SubtitleRoutes.Command })
            {
                var card = await PressAsync(FakeInteraction.SlashCommand(command).WithOption("title", title));
                (await EdgeAsync(command, "open", card)).Should().Be(OpenCardLook.Color);
                OpenCards.MustWait(_channel).Should().BeTrue();

                await LeftFor(OpenCards.OpenFor);
                (await EdgeAsync(command, "left for 5 minutes", card)).Should().Be(OpenCardLook.LeftColor);
                OpenCards.MustWait(_channel).Should().BeFalse();

                var shown = (await _gateway.GetOwnMessagesAsync(_channel, MessagesRead)).Single(m => m.Id == card);
                await PressAsync(FakeInteraction.Button(shown.CustomIds.Single(id => id.EndsWith("cancel"))).OnMessage(card));
                (await _gateway.GetOwnMessagesAsync(_channel, MessagesRead)).Should().NotContain(m => m.Id == card);
                Log($"[{command}] cancelled from the gray card: gone");
            }
        }

        private async Task RemoveCardAsync()
        {
            var request = await SentAsync();
            await Arrived(request);

            var card = await PressAsync(FakeInteraction.Button($"{RemovalRoutes.User}:{request.Id}").OnMessage(ulong.Parse(Reload(request.Id).MessageId)));
            (await EdgeAsync("remove", "open", card)).Should().Be(OpenCardLook.Color);
            await LeftFor(OpenCards.OpenFor);
            (await EdgeAsync("remove", "left for 5 minutes", card)).Should().Be(OpenCardLook.LeftColor);
        }

        private Task<ulong> SearchAsync() => PressAsync(FakeInteraction.SlashCommand("request").WithOption("type", "movie").WithOption("query", "dune"));

        private static FakeInteraction Pick(int tmdbId) => FakeInteraction.SelectMenu($"{RequestRoutes.Pick}:movie:dune", tmdbId.ToString());

        // A request of theirs waiting for an admin.
        private async Task<Request> AskedForAsync()
        {
            var movie = _nextMovie++;
            var card = await PressAsync(FakeInteraction.SlashCommand("request").WithOption("type", "movie").WithOption("query", $"tmdb:{movie}"));
            await PressAsync(FakeInteraction.Button($"{RequestRoutes.Make}:movie:{movie}").OnMessage(card));

            return RequestStore.All().Single(r => r.TmdbId == movie);
        }

        private async Task<Request> SentAsync()
        {
            var request = await AskedForAsync();
            await AdminAsync(FakeInteraction.Button($"{RequestRoutes.Approve}:{request.Id}"));

            return Reload(request.Id);
        }

        // What the member types or presses; the message it's answered in.
        private async Task<ulong> PressAsync(FakeInteraction interaction)
        {
            var built = interaction.By(_member.Id, _member.Username).InGuild(LiveDev.GuildId).InChannel(_channel).Build();
            var isOnCards = built.MessageId is { } message && (await ReadAsync(message)).Flags?.HasFlag(MessageFlags.ComponentsV2) == true;
            var responder = new LiveResponder(_gateway, _channel, built.MessageId);
            (await Harness.Dispatcher.DispatchAsync(built with { IsOnCards = isOnCards }, responder)).Should().Be(DispatchOutcome.Handled);

            return (await responder.MessageIdAsync()).Value;
        }

        private Task<InteractionRun> AdminAsync(FakeInteraction interaction) =>
            Harness.SendAsync(interaction.By(_gateway.OwnerId, "owner").InGuild(LiveDev.GuildId).InChannel(AdminChannel));

        private async Task<IMessage> ReadAsync(ulong message) => await ((IMessageChannel)await _client.Rest.GetChannelAsync(_channel)).GetMessageAsync(message);

        private async Task<string[]> BelowAsync(ulong message) =>
            (await _gateway.GetOwnMessagesAsync(_channel, MessagesRead)).Where(m => m.Id > message).OrderBy(m => m.Id).Select(m => m.Content).ToArray();

        // The color of a box's or an embed's edge, as Discord has it.
        private async Task<uint?> EdgeAsync(string part, string what, ulong message)
        {
            var read = await ReadAsync(message);
            var edge = read.Components.OfType<ContainerComponent>().Select(c => (uint?)c.AccentColor).Concat(read.Embeds.Select(e => e.Color?.RawValue)).Single();
            Log($"[{part}] {what}, read back: edge #{edge:X6}");

            return edge;
        }

        private async Task PostedOnceAsync(string part, ulong after, Request request)
        {
            var below = (await _gateway.GetOwnMessagesAsync(_channel, MessagesRead)).Where(m => m.Id > after).ToList();
            var posted = below.Should().ContainSingle().Subject;
            var read = await ReadAsync(posted.Id);
            Log($"[{part}] posted below, read back: \"{read.Content.Replace("\n", " | ")}\"; pings the member {read.MentionedUserIds.Contains(_member.Id)}");
            read.Content.Should().Contain("Available").And.Contain($"#{request.Id}");
            read.MentionedUserIds.Should().Contain(_member.Id);
        }

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
