using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;
using Discord;
using FluentAssertions;
using Moq;
using NLog;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Datastore.Events;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Access;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Portal;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.MediaServers
{
    // Live: Plex sharing with the real bot in the dev server and the dev stack's stand-in for plex.tv (its test Plex's
    // libraries, and who they're shared with). Plex is connected by signing in at the stand-in, its libraries mapped as
    // Plex names them. The test member is onboarded (movies needing approval, TV automatic, music off), asks to link a
    // made-up Plex account from their panel's form, and the portal approves it: the stand-in shows the account invited
    // to exactly the movie and TV libraries, and the member's channel and the admin channel say so. TV turned off leaves
    // only movies; suspending unshares everything and restoring shares again; removing unshares and keeps the link. Every
    // share is read back from the stand-in. Never runs in CI (ManualTest). Needs the stack's Requestarr stopped (it uses
    // the dev bot) and the dev stack's Plex up (docker\dev.ps1 -Stack dev up).
    [TestFixture]
    [ManualTest]
    public class LivePlexSharingFixture : DbTest
    {
        // A made-up Plex account: the invite only ever reaches the stand-in.
        private const string PlexAccount = "automated-check-plex";

        private static readonly Actor Admin = Actor.Web("qa-checks");

        private static readonly HttpClient StandIn = new() { BaseAddress = new Uri($"http://localhost:{Environment.GetEnvironmentVariable("DEV_PLEX_TV_TEST_PORT") ?? "33401"}") };

        [Test]
        public async Task plex_sharing_follows_the_members_access()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.Token))
            {
                Assert.Ignore("DEV_DISCORD_BOT_TOKEN not set");
            }

            if (!await StandInReadyAsync())
            {
                Assert.Ignore("the dev stack's test Plex isn't up (docker\\dev.ps1 -Stack dev up)");
            }

            var live = Start();
            LiveLeftovers leftovers = null;

            try
            {
                await live.Host.StartAsync(live.Settings.Current);
                await live.Host.WaitUntilReadyAsync(LiveDev.ReadyTimeout);
                leftovers = new LiveLeftovers(live.Gateway);
                await leftovers.NoteAsync(live.AdminChannel);
                await Run(live);
            }
            finally
            {
                using (await StandIn.DeleteAsync("/stand-in/shares"))
                {
                }

                if (leftovers != null)
                {
                    var (removed, left) = await leftovers.RemoveAsync();
                    Log($"[cleanup] stand-in shares ended; {removed} admin channel posts removed, {left} left");
                }

                await live.Host.StopAsync();
                Log("[cleanup] bot disconnected (run docker\\dev.ps1 -Stack dev up to restore the dev stack)");
            }
        }

        private async Task Run(Live live)
        {
            var guild = live.Host.Client.GetGuild(live.Settings.Current.GuildId);
            var member = LiveTestMembers.Pick(await (await live.Host.Client.Rest.GetGuildAsync(guild.Id)).GetUsersAsync().FlattenAsync()).First();
            var people = Mocker.Resolve<PortalMemberActions>();
            Log($"[member] test member: {member.Username}");

            var access = new Dictionary<ContentType, AccessState> { [ContentType.Movie] = AccessState.NeedsApproval, [ContentType.Tv] = AccessState.AutoApprove, [ContentType.Music] = AccessState.Off };
            var added = await live.Users.AddAsync(member.Id, access, Admin);
            added.Success.Should().BeTrue(added.Message);
            var user = live.Users.FindByDiscordId(member.Id);
            var channel = ulong.Parse(user.PrivateChannelId);

            try
            {
                // 1. Link request and approval: the invite goes out for exactly the libraries their access allows.
                var asked = await live.Users.RequestMediaServerAccessAsync(user, member.Id, MediaServerProvider.Plex, PlexAccount);
                var request = Mocker.Resolve<IMediaServerAccessRequestRepository>().GetPendingForUser(user.Id).Single();
                var approved = await people.DecideMediaLinkAsync(request.Id, true, Admin);
                var shared = await SharedAsync();
                var told = await Latest(live, channel, "invite sent");
                var noted = await Latest(live, live.AdminChannel, "invite sent");
                Log($"[invite] asked: {asked.Message} | approved: {approved.Message} | the stand-in shares: {Describe(shared)}");
                Log($"[invite] their channel, read back: \"{told}\" | the admin channel: \"{noted}\"");
                shared.Should().ContainKey(PlexAccount).WhoseValue.Should().BeEquivalentTo("Movies", "TV Shows", "Anime");
                told.Should().Contain(PlexAccount).And.Contain("Accept it in Plex");
                noted.Should().Contain(PlexAccount);

                // 2. TV turned off: only movies stay shared, on the same share.
                var changed = people.ChangeAccess(user.Id, new[] { new MemberAccessChange(ContentType.Tv, AccessState.Off) }, Admin);
                shared = await SharedAsync();
                Log($"[access] TV off: {changed.Message} | the stand-in shares: {Describe(shared)}");
                shared.Should().ContainKey(PlexAccount).WhoseValue.Should().BeEquivalentTo("Movies");

                // 3. Suspended: nothing shared; restored: shared again (a new invite they accept).
                await people.SuspendAsync(user.Id, Admin);
                var whileSuspended = await SharedAsync();
                await people.UnsuspendAsync(user.Id, Admin);
                var restored = await SharedAsync();
                Log($"[suspend] while suspended: {Describe(whileSuspended)} | restored: {Describe(restored)}");
                whileSuspended.Should().NotContainKey(PlexAccount);
                restored.Should().ContainKey(PlexAccount).WhoseValue.Should().BeEquivalentTo("Movies");
            }
            finally
            {
                // 4. Removed: nothing shared, and the link is kept in their history.
                await people.RemoveAsync(user.Id, Admin);
                var afterRemoval = await SharedAsync();
                var account = Mocker.Resolve<IMediaServerAccountRepository>().Find(user.Id, MediaServerProvider.Plex);
                Log($"[remove] the stand-in shares: {Describe(afterRemoval)} | the link kept: {account?.Username} ({account?.ShareStatus})");
                afterRemoval.Should().NotContainKey(PlexAccount);
                account.Should().NotBeNull();
                account.ShareStatus.Should().Be(ShareStatus.Revoked);
            }
        }

        private sealed record Live(DiscordSettingsStore Settings, DiscordClientHost Host, IUserManagementService Users, IDiscordGuildGateway Gateway, IGuildSetupService GuildSetup)
        {
            public ulong AdminChannel => ulong.Parse(GuildSetup.GetConfig().AdminChannelId);
        }

        // The services as the app has them, over a real database and the real bot (as LivePortalActionsFixture builds
        // them), with Plex at the stand-in. Changes reach the sharing as the app's events do.
        private Live Start()
        {
            UseRealHttp();
            var settings = new DiscordSettingsStore();
            settings.Set(LiveDev.Settings());
            Mocker.SetConstant<IDiscordSettingsStore>(settings);
            UseRealRepositories();
            Mocker.SetConstant<IBackendService>(Mocker.Resolve<BackendService>());
            var connected = new FakeMediaServers();
            connected.Servers.Add(MediaServerProvider.Plex);
            Mocker.SetConstant<IMediaServerConnections>(connected);
            ConnectPlex();

            IGuildSetupService guildSetup = null;
            IUserManagementService users = null;
            IPanelService panels = null;
            IAccessRequestService access = null;
            Requestarr.Core.Requests.IRequestFeed feed = null;
            var host = new DiscordClientHost(settings,
                new Lazy<IInteractionDispatcher>(() => null),
                new Lazy<IGuildSetupService>(() => guildSetup),
                new Lazy<IUserManagementService>(() => users),
                new Lazy<IPanelService>(() => panels),
                new Lazy<Requestarr.Core.Requests.IRequestFeed>(() => feed),
                new Lazy<IAccessRequestService>(() => access),
                new Lazy<Requestarr.Core.Settings.IDiscordServerChoice>(() => null),
                new Lazy<IDiscordAdmins>(() => null),
                Mocker.Resolve<IEventAggregator>(),
                LogManager.GetLogger("LiveDiscord"));
            var gateway = new DiscordNetGateway(host, settings);
            Mocker.SetConstant<IDiscordClientHost>(host);
            Mocker.SetConstant<IDiscordGuildGateway>(gateway);
            guildSetup = Mocker.Resolve<GuildSetupService>();
            Mocker.SetConstant(guildSetup);
            feed = Mocker.Resolve<Requestarr.Core.Requests.RequestFeed>();
            Mocker.SetConstant(feed);
            Mocker.SetConstant<ICallerResolver>(Mocker.Resolve<CallerResolver>());
            Mocker.SetConstant<Requestarr.Core.Admin.IAdminQueue>(new Requestarr.Core.Admin.AdminQueue(new Requestarr.Core.Admin.IAdminQueueSource[] { Mocker.Resolve<Requestarr.Core.Admin.PendingRequestsSource>(), Mocker.Resolve<Requestarr.Core.Admin.TroubleSource>() }));
            Mocker.SetConstant<IConnectionMonitor>(Mocker.Resolve<ConnectionMonitor>());
            panels = Mocker.Resolve<PanelService>();
            Mocker.SetConstant(panels);
            users = Mocker.Resolve<UserManagementService>();
            Mocker.SetConstant(users);
            Mocker.SetConstant<Requestarr.Core.Requests.IRequestService>(Mocker.Resolve<Requestarr.Core.Requests.RequestService>());
            access = Mocker.Resolve<AccessRequestService>();
            Mocker.SetConstant(access);
            ForwardToSharing(Mocker.Resolve<MediaServerSharing>());

            return new Live(settings, host, users, gateway, guildSetup);
        }

        // Signed in at the stand-in, the test Plex picked, its libraries mapped as Plex names them.
        private void ConnectPlex()
        {
            Mocker.GetMock<IConfigService>().SetupGet(c => c.PlexClientIdentifier).Returns("automated-checks");
            var plexTv = Mocker.Resolve<PlexTv>();
            plexTv.Variable = name => name == PlexTv.AddressVariable ? StandIn.BaseAddress.ToString() : null;
            Mocker.SetConstant<IPlexTv>(plexTv);

            var pin = plexTv.CreatePin();
            using (StandIn.PostAsync($"/stand-in/approve?code={pin.Code}", null).GetAwaiter().GetResult())
            {
            }

            var token = plexTv.TokenFor(pin.Id);
            var server = plexTv.Servers(token).Single();
            var libraries = XDocument.Parse(Get($"/api/servers/{server.Id}", token)).Descendants("Section")
                .Select(s => new PlexLibrary { Key = (string)s.Attribute("key"), Title = (string)s.Attribute("title"), Type = TypeOf((string)s.Attribute("type")) })
                .ToList();

            var plex = Mocker.Resolve<Plex>();
            var definition = new MediaServerDefinition { Id = 1, Name = "Plex", Implementation = nameof(Plex), Settings = new PlexSettings { AuthToken = token, ServerId = server.Id, Libraries = libraries } };
            plex.Definition = definition;
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition> { definition });
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.GetInstance(definition)).Returns(plex);
            Log($"[plex] signed in at the stand-in; {server.Name}'s libraries: {string.Join(", ", libraries.Select(l => $"{l.Title} ({l.Type?.ToString() ?? "not shared"})"))}");
        }

        private static ContentType? TypeOf(string plexType) => plexType switch
        {
            "movie" => ContentType.Movie,
            "show" => ContentType.Tv,
            "artist" => ContentType.Music,
            _ => null
        };

        // The changes the sharing follows, handed to it when they're published, one at a time: nothing to let settle.
        private void ForwardToSharing(MediaServerSharing sharing)
        {
            sharing.QuietPeriod = TimeSpan.Zero;
            var events = Mocker.GetMock<IEventAggregator>();
            events.Setup(e => e.PublishEvent(It.IsAny<ModelEvent<UserMediaAccess>>())).Callback<ModelEvent<UserMediaAccess>>(sharing.HandleAsync);
            events.Setup(e => e.PublishEvent(It.IsAny<ModelEvent<RequestarrUser>>())).Callback<ModelEvent<RequestarrUser>>(sharing.HandleAsync);
            events.Setup(e => e.PublishEvent(It.IsAny<MediaServerLinkedEvent>())).Callback<MediaServerLinkedEvent>(sharing.HandleAsync);
        }

        private void UseRealRepositories()
        {
            Mocker.SetConstant<IRequestarrUserRepository>(Mocker.Resolve<RequestarrUserRepository>());
            Mocker.SetConstant<IUserIdentityRepository>(Mocker.Resolve<UserIdentityRepository>());
            Mocker.SetConstant<IUserMediaAccessRepository>(Mocker.Resolve<UserMediaAccessRepository>());
            Mocker.SetConstant<IMediaServerAccountRepository>(Mocker.Resolve<MediaServerAccountRepository>());
            Mocker.SetConstant<IMediaServerAccessRequestRepository>(Mocker.Resolve<MediaServerAccessRequestRepository>());
            Mocker.SetConstant<IAuditRepository>(Mocker.Resolve<AuditRepository>());
            Mocker.SetConstant<IAuditService>(Mocker.Resolve<AuditService>());
            Mocker.SetConstant<IDiscordGuildConfigRepository>(Mocker.Resolve<DiscordGuildConfigRepository>());
            Mocker.SetConstant<IBackendRepository>(Mocker.Resolve<BackendRepository>());
            Mocker.SetConstant<Requestarr.Core.Requests.IRequestRepository>(Mocker.Resolve<Requestarr.Core.Requests.RequestRepository>());
            Mocker.SetConstant<Requestarr.Core.Requests.IRequestSubscriberRepository>(Mocker.Resolve<Requestarr.Core.Requests.RequestSubscriberRepository>());
            Mocker.SetConstant<IOutageRepository>(Mocker.Resolve<OutageRepository>());
            Mocker.SetConstant<IAccessRequestRepository>(Mocker.Resolve<AccessRequestRepository>());
            Mocker.SetConstant<IWelcomeGuardRepository>(Mocker.Resolve<WelcomeGuardRepository>());
        }

        private static async Task<bool> StandInReadyAsync()
        {
            try
            {
                using var answer = await StandIn.GetAsync("/stand-in/ready");
                return answer.IsSuccessStatusCode;
            }
            catch (HttpRequestException)
            {
                return false;
            }
        }

        private static string Get(string path, string token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("X-Plex-Token", token);
            using var answer = StandIn.Send(request);
            answer.EnsureSuccessStatusCode();
            return answer.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        }

        // Who the stand-in's test Plex is shared with, and which libraries each.
        private static async Task<Dictionary<string, List<string>>> SharedAsync()
        {
            using var read = JsonDocument.Parse(await StandIn.GetStringAsync("/stand-in/shares"));

            return read.RootElement.GetProperty("shares").EnumerateArray().ToDictionary(
                s => s.GetProperty("username").GetString(),
                s => s.GetProperty("libraries").EnumerateArray().Select(l => l.GetString()).ToList());
        }

        private static string Describe(Dictionary<string, List<string>> shares) =>
            shares.Count == 0 ? "none" : string.Join("; ", shares.Select(s => $"{s.Key}: {string.Join(", ", s.Value)}"));

        // The bot's newest message in the channel that mentions the words.
        private static async Task<string> Latest(Live live, ulong channel, string mentioning)
        {
            var messages = await ((IMessageChannel)await live.Host.Client.Rest.GetChannelAsync(channel)).GetMessagesAsync(10).FlattenAsync();
            return messages.Where(m => m.Author.Id == live.Host.Client.CurrentUser.Id).Select(m => m.Content.Replace("\n", " | ")).FirstOrDefault(w => w.Contains(mentioning, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
        }

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
