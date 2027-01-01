using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Events;
using NzbDrone.Core.ThingiProvider.Events;
using Requestarr.Core.Announcements;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Handlers;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Imports;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;
using ChannelPermissions = Requestarr.Core.Discord.Gateway.ChannelPermissions;
using UserStatus = Requestarr.Core.Users.UserStatus;

namespace Requestarr.Core.Test.Welcome
{
    // Live: the test member's welcome in a channel of their own on the dev server (hidden, the bot's only), read back from
    // Discord after each change: onboarded with no media server, their access cut to movies, a Plex server connected and
    // their account linked, the server removed, three made-up old requests brought over with the button (pressed as
    // them, through the test harness: a user account is never automated), two starts, a start after someone unpinned it, and one
    // after someone deleted it. Each time: one welcome, the first message, edited in place and pinned with no notice of the
    // pin left, with the approved lines and the commands as mentions people can click, and the panel last. Nobody else
    // is onboarded or messaged; the channel is removed afterwards, pass or fail, and the running dev stack isn't touched.
    //   set -a; . docker/secrets.env; set +a
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveMemberWelcomeFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LiveMemberWelcomeFixture : DbTest
    {
        private const int OldRequests = 3;
        private static readonly TimeSpan Pace = TimeSpan.FromMilliseconds(500);

        private readonly FakeMediaServers _servers = new();
        private DiscordSocketClient _client;
        private IDiscordGuildGateway _gateway;
        private HistoryPosting _posting;
        private MemberWelcome _welcome;
        private InteractionDispatcher _dispatcher;
        private ulong _channel;
        private RequestarrUser _member;
        private ulong _discordId;
        private ulong _welcomeId;

        [Test]
        public async Task the_welcome_is_one_message_that_keeps_itself_current()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.Token))
            {
                Assert.Ignore("DEV_DISCORD_BOT_TOKEN not set");
            }

            try
            {
                await ConnectAsync();
                UseServices();
                await OnboardAsync();
                await AccessAsync();
                await PlexAsync();
                await OldRequestsAsync();
                await StartsAsync();
                await PinnedAgainAsync();
            }
            finally
            {
                if (_channel != 0)
                {
                    await _gateway.DeleteChannelAsync(_channel);
                }

                if (_client != null)
                {
                    await _client.StopAsync();
                    await _client.DisposeAsync();
                }

                CommandMentions.Learn(Array.Empty<(string, ulong)>());
                Log("[cleanup] its channel and every post in it are gone");
            }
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
            Mocker.SetConstant(host.Object);
            _gateway = new DiscordNetGateway(host.Object, settings);
            const ChannelPermissions use = ChannelPermissions.ViewChannel | ChannelPermissions.SendMessages | ChannelPermissions.ReadMessageHistory | ChannelPermissions.EmbedLinks;
            _channel = await _gateway.CreateTextChannelAsync("welcome-check-member", null, null, new[]
            {
                new PermissionOverwrite(LiveDev.GuildId, OverwriteTarget.Role, ChannelPermissions.None, ChannelPermissions.ViewChannel),
                new PermissionOverwrite(_client.CurrentUser.Id, OverwriteTarget.Member, use, ChannelPermissions.None)
            });

            // The dev bot's own commands, as Requestarr reads them on start: the welcome mentions them.
            var commands = await _client.GetGuild(LiveDev.GuildId).GetApplicationCommandsAsync();
            CommandMentions.Learn(commands.Select(c => (c.Name, c.Id)));
        }

        private void UseServices()
        {
            Mocker.SetConstant(_gateway);
            Mocker.SetConstant<IRequestRepository>(Mocker.Resolve<RequestRepository>());
            Mocker.SetConstant<IRequestarrUserRepository>(Mocker.Resolve<RequestarrUserRepository>());
            Mocker.SetConstant<IUserIdentityRepository>(Mocker.Resolve<UserIdentityRepository>());
            Mocker.SetConstant<IUserMediaAccessRepository>(Mocker.Resolve<UserMediaAccessRepository>());
            Mocker.SetConstant<IMediaServerAccountRepository>(Mocker.Resolve<MediaServerAccountRepository>());
            Mocker.SetConstant<IMediaServerConnections>(_servers);
            Mocker.SetConstant<IDiscordGuildConfigRepository>(Mocker.Resolve<DiscordGuildConfigRepository>());
            var config = Mocker.Resolve<IDiscordGuildConfigRepository>().Insert(new DiscordGuildConfig { GuildId = LiveDev.GuildId.ToString(), MemberFeedChannelId = _channel.ToString() });
            Mocker.GetMock<IGuildSetupService>().Setup(g => g.GetConfig()).Returns(config);
            Mocker.SetConstant<IAuditRepository>(Mocker.Resolve<AuditRepository>());
            Mocker.SetConstant<IAuditService>(Mocker.Resolve<AuditService>());
            Mocker.SetConstant<IHistoryPostRepository>(Mocker.Resolve<HistoryPostRepository>());

            // Every type's app has connected (the check is about Discord, not the apps).
            Mocker.GetMock<IBackendService>().Setup(b => b.EverConnected(It.IsAny<ContentType>())).Returns(true);
            Mocker.GetMock<IBackendService>().Setup(b => b.DefaultAccess(It.IsAny<ContentType>())).Returns(AccessState.NeedsApproval);

            _posting = Mocker.Resolve<HistoryPosting>();
            _posting.Wait = _ => Task.Delay(Pace);
            Mocker.SetConstant<IHistoryPosting>(_posting);
            Mocker.SetConstant<IPanelService>(Mocker.Resolve<PanelService>());
            _welcome = Mocker.Resolve<MemberWelcome>();
            Mocker.SetConstant<IMemberWelcome>(_welcome);
            Mocker.SetConstant<ICallerResolver>(Mocker.Resolve<CallerResolver>());
            _dispatcher = new InteractionDispatcher(new IInteractionHandler[] { Mocker.Resolve<MemberWelcomeHandler>() }, NLog.LogManager.GetLogger("LiveDiscord"));
        }

        // The test member onboarded in the check's channel with every type and no media server: the welcome comes first,
        // mentions them, and lists each command they can use as a mention.
        private async Task OnboardAsync()
        {
            var members = await (await _client.Rest.GetGuildAsync(LiveDev.GuildId)).GetUsersAsync().FlattenAsync();
            var target = LiveTestMembers.Pick(members)[0];
            _discordId = target.Id;
            _member = Mocker.Resolve<IRequestarrUserRepository>().Insert(new RequestarrUser { DisplayName = target.Username, Status = UserStatus.Active, PrivateChannelId = _channel.ToString(), Added = DateTime.UtcNow });
            Mocker.Resolve<IUserIdentityRepository>().Insert(new UserIdentity { UserId = _member.Id, Provider = UserIdentity.DiscordProvider, ExternalId = target.Id.ToString(), Username = target.Username, Linked = DateTime.UtcNow });
            Mocker.Resolve<IUserMediaAccessRepository>().InsertMany(ContentTypes.Requestable.Select(t => new UserMediaAccess { UserId = _member.Id, ContentType = t, State = AccessState.NeedsApproval }).ToList());

            await _welcome.EnsureAsync(_member.Id, ping: true);
            await Mocker.Resolve<IPanelService>().RefreshUserPanelAsync(_member);

            var posts = await OwnAsync();
            var welcome = posts[0];
            _welcomeId = welcome.Id;
            Log($"[new] the channel's posts: {posts.Count}; the first, the welcome:\n{welcome.Content}");
            welcome.Id.ToString().Should().Be(Member().WelcomeMessageId);
            welcome.Content.Should().StartWith($"Welcome, <@{_discordId}>! This is your private request channel. Only you and the admins can see it.\n\n**Make your first request**\n1. Type </request:{CommandId("request")}> and pick movie, TV or music.\n2. Type a title or an artist's name, send it, and pick it from the results.\n3. Press **Request**, or pick the seasons or albums you want. You're told here when it's ready.")
                .And.NotContain("</history:", "it posts requests from the old bot, and they have none")
                .And.Contain($"</replace:{CommandId("replace")}>\n  Bad picture, bad sound or the wrong version.")
                .And.Contain($"</upgrade:{CommandId("upgrade")}>\n  Get a better-quality copy.")
                .And.Contain($"**Need help?**\nType </help:{CommandId("help")}>. It lists every command")
                .And.EndWith($"**See what's being added**\nOpen <#{_channel}>, and press **Follow** on a title to hear about it.");
            welcome.MentionedUserIds.Should().Contain(_discordId, "it greets the member by name");
            welcome.Components.Should().BeEmpty("no old requests, no button");
            (await PinnedAsync()).Should().Equal(_welcomeId);
            CheckPosts(posts);
        }

        // Music and TV turned off: /request asks only for a movie, and /replace and /upgrade stay for it; the same message, edited.
        private async Task AccessAsync()
        {
            var access = Mocker.Resolve<IUserMediaAccessRepository>();

            foreach (var row in access.GetForUser(_member.Id).Where(a => a.ContentType != ContentType.Movie))
            {
                row.State = AccessState.Off;
                access.Update(row);
                _welcome.HandleAsync(new ModelEvent<UserMediaAccess>(row, ModelAction.Updated));
            }

            var welcome = await WelcomeAsync("[access] movies only");
            welcome.Content.Should().Contain("> and pick movie.\n").And.Contain("3. Press **Request**. You're told here").And.Contain($"</replace:{CommandId("replace")}>");
        }

        // A Plex server connected: the Plex part and the panel's Link Plex button. Linked: both go. Removed: still none.
        private async Task PlexAsync()
        {
            const string plexPart = "**No Plex access yet?**\nPress **Link Plex** below and enter your Plex username or email. An admin will approve it.";

            _servers.Servers.Add(MediaServerProvider.Plex);
            _welcome.HandleAsync(new ProviderAddedEvent<IMediaServer>(null));
            (await WelcomeAsync("[plex] a Plex server connected")).Content.Should().EndWith(plexPart);
            (await OwnAsync())[^1].Components.OfType<ActionRowComponent>().SelectMany(r => r.Components).OfType<ButtonComponent>().Select(b => b.Label).Should().Contain(DiscordText.PanelLink("Plex"));

            Mocker.Resolve<IMediaServerAccountRepository>().Insert(new MediaServerAccount { UserId = _member.Id, Provider = MediaServerProvider.Plex, Username = "welcome-check", Added = DateTime.UtcNow });
            _welcome.HandleAsync(new MediaServerLinkedEvent(_member.Id));
            (await WelcomeAsync("[plex] their account linked")).Content.Should().NotContain("Plex access");

            Mocker.Resolve<IMediaServerAccountRepository>().Delete(Mocker.Resolve<IMediaServerAccountRepository>().GetForUser(_member.Id).Single());
            _servers.Servers.Clear();
            _welcome.HandleAsync(new ProviderDeletedEvent<IMediaServer>(1));
            (await WelcomeAsync("[no server] no media server connected")).Content.Should().NotContain("Plex");
        }

        // Three made-up old requests: the note and the button with their count. Pressed as the member: one card each in
        // their channel, oldest first, once; the note and the button go. Again later: neither, and nothing posted twice.
        private async Task OldRequestsAsync()
        {
            var requests = Mocker.Resolve<IRequestRepository>();
            var titles = new[] { "Welcome check: oldest", "Welcome check: middle", "Welcome check: newest" };

            for (var i = 0; i < OldRequests; i++)
            {
                requests.Insert(new Request { OwnerUserId = _member.Id, Title = titles[i], ContentType = ContentType.Movie, Status = RequestStatus.Available, Imported = true, Requested = DateTime.UtcNow.AddDays(i - 30) });
            }

            await _welcome.EnsureAsync(_member.Id);
            var welcome = await WelcomeAsync("[old] three old requests");
            welcome.Content.Should().EndWith("New bot, same requests. This server switched to a new request bot. Your 3 requests from the old one are saved, and you can see them here as cards if you want them." +
                                               $"\n- </history:{CommandId("history")}>\n  Post what you asked for with the old request bot.");
            var button = welcome.Components.OfType<ActionRowComponent>().SelectMany(r => r.Components).OfType<ButtonComponent>().Should().ContainSingle().Subject;
            button.Label.Should().Be("Bring over my old requests (3)");

            var said = await PressAsync(button.CustomId);
            Log($"[old] pressed as the member: \"{said}\"");
            await PostedAllAsync();
            var posts = await OwnAsync();
            var cards = posts.Where(p => p.Embeds.Any()).ToList();
            Log($"[old] cards posted: {string.Join(" | ", cards.Select(c => c.Embeds.First().Title))}");
            cards.Select(c => c.Embeds.First().Title).Should().HaveCount(OldRequests).And.SatisfyRespectively(
                t => t.Should().Contain(titles[0]), t => t.Should().Contain(titles[1]), t => t.Should().Contain(titles[2]));

            welcome = await WelcomeAsync("[old] after the button");
            welcome.Content.Should().NotContain("New bot");
            welcome.Components.Should().BeEmpty();

            await PressAsync(button.CustomId);
            await _welcome.EnsureAsync(_member.Id);
            await PostedAllAsync();
            (await OwnAsync()).Count(p => p.Embeds.Any()).Should().Be(OldRequests, "[already] cards already in their channel are never posted again");
            (await WelcomeAsync("[already] their cards are all in their channel")).Components.Should().BeEmpty();
        }

        // Two starts: the same welcome, edited at most; never a second one.
        private async Task StartsAsync()
        {
            _welcome.HandleAsync(new DiscordReadyEvent());
            _welcome.HandleAsync(new DiscordReadyEvent());

            var welcomes = (await OwnAsync()).Where(p => p.Content.StartsWith("Welcome, ")).ToList();
            Log($"[start] welcomes after two starts: {welcomes.Count}");
            welcomes.Should().ContainSingle().Which.Id.Should().Be(_welcomeId);
        }

        // Unpinned or deleted by someone: the next start, which remembers nothing of the last, pins the one that's there, not
        // edited, or posts and pins a new one.
        private async Task PinnedAgainAsync()
        {
            var edited = (await OwnAsync())[0].EditedTimestamp;
            await _gateway.UnpinMessageAsync(_channel, _welcomeId);
            (await PinnedAsync()).Should().BeEmpty();
            Mocker.NewWelcome().HandleAsync(new DiscordReadyEvent());
            (await WelcomeAsync("[unpinned] and started again")).EditedTimestamp.Should().Be(edited, "it's pinned in place, not edited");

            await _gateway.DeleteMessageAsync(_channel, _welcomeId);
            Mocker.NewWelcome().HandleAsync(new DiscordReadyEvent());
            await Mocker.Resolve<IPanelService>().KeepLastAsync(_channel);
            var posts = await OwnAsync();
            Log($"[deleted] and started again: pinned {string.Join(", ", await PinnedAsync())}; the welcome now: {Member().WelcomeMessageId}");
            (await PinnedAsync()).Should().Equal(ulong.Parse(Member().WelcomeMessageId)).And.NotContain(_welcomeId);
            CheckPosts(posts);
        }

        private async Task<IReadOnlyList<ulong>> PinnedAsync() =>
            (await ((IMessageChannel)await _client.Rest.GetChannelAsync(_channel)).GetPinnedMessagesAsync()).Select(m => m.Id).ToList();

        private static void CheckPosts(IReadOnlyList<IMessage> posts)
        {
            posts.Should().NotContain(p => p.Type == MessageType.ChannelPinnedMessage, "Discord's notice of the pin doesn't stay");
            posts[^1].Content.Should().StartWith("**Requestarr · ", "the panel is last");
        }

        // The welcome read back after a change: still the first message, the same one, edited in place.
        private async Task<IMessage> WelcomeAsync(string step)
        {
            var posts = await OwnAsync();
            var welcome = posts[0];
            Log($"{step}:\n{welcome.Content}{Buttons(welcome)}");
            welcome.Id.Should().Be(_welcomeId, "edited in place, never posted again");
            posts.Count(p => p.Content.StartsWith("Welcome, ")).Should().Be(1);
            (await PinnedAsync()).Should().Equal(_welcomeId);
            posts.Should().NotContain(p => p.Type == MessageType.ChannelPinnedMessage, "Discord's notice of the pin doesn't stay");

            return welcome;
        }

        private static string Buttons(IMessage message)
        {
            var labels = message.Components.OfType<ActionRowComponent>().SelectMany(r => r.Components).OfType<ButtonComponent>().Select(b => $"[{b.Label}]").ToList();
            return labels.Any() ? "\n" + string.Join(" ", labels) : string.Empty;
        }

        private async Task<string> PressAsync(string customId)
        {
            var built = FakeInteraction.Button(customId).By(_discordId).InGuild(LiveDev.GuildId).InChannel(_channel).Build();
            var responder = new RecordingResponder(null, built.ChannelId, built.MessageId, false);
            await _dispatcher.DispatchAsync(built, responder);
            return responder.LastReply?.Content;
        }

        private RequestarrUser Member() => Mocker.Resolve<IRequestarrUserRepository>().Get(_member.Id);

        private static ulong CommandId(string name) => ulong.Parse(CommandMentions.Of(name).Split(':')[1].TrimEnd('>'));

        private async Task PostedAllAsync()
        {
            for (var i = 0; i < 120 && !(_posting.Status().State == HistoryPostingState.Idle && !Mocker.Resolve<IHistoryPostRepository>().Waiting().Any()); i++)
            {
                await Task.Delay(1000);
            }
        }

        // The bot's messages in the check's channel, oldest first.
        private async Task<IReadOnlyList<IMessage>> OwnAsync()
        {
            var channel = (IMessageChannel)await _client.Rest.GetChannelAsync(_channel);
            return (await channel.GetMessagesAsync(100).FlattenAsync()).Where(m => m.Author.Id == _client.CurrentUser.Id).OrderBy(m => m.Id).ToList();
        }

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
