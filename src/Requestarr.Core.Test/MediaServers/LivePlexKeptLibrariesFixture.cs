using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Portal;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.MediaServers
{
    // Live: a friend the admin shared before Requestarr keeps what they had, against the dev stack's plex.tv stand-in.
    // A made-up account is shared Movies, TV Shows and Photos with downloads on, as the admin would in Plex. Linked to a
    // member with movie, TV and music access, the share gains what that access adds (Music, and the test Plex's other TV
    // library) and loses nothing, downloads still on. With music access then taken away, Music goes and Photos stays.
    // And an invite the admin sent to the friend's email that still waits when the friend is linked by username, which
    // Plex lists by the email alone: while the access changes, an admin approves again, the link goes by the email and
    // back, and Requestarr restarts, there's no second invite and nobody is told of a failure; once it's accepted the
    // share gets its libraries.
    // The check's share and member end afterwards, pass or fail. Never runs in CI (ManualTest). Needs the dev stack's
    // Plex up (docker\dev.ps1 -Stack dev up); Discord isn't used.
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LivePlexKeptLibrariesFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LivePlexKeptLibrariesFixture : DbTest
    {
        private const string Friend = "automated-check-friend";

        // The stand-in knows this as the same account's email.
        private const string FriendsEmail = Friend + "@example.com";

        private const ulong AdminChannel = 3000;
        private static readonly Actor Admin = Actor.Web("qa-checks");

        private string _token;
        private string _serverId;

        [Test]
        public async Task a_friends_share_keeps_what_they_had_and_gains_what_access_adds()
        {
            if (!await LivePlexSharingFixture.StandInReadyAsync())
            {
                Assert.Ignore("the dev stack's test Plex isn't up (docker\\dev.ps1 -Stack dev up)");
            }

            try
            {
                var sections = ConnectPlex();
                await ShareAsFriendAsync(sections, Friend, "Movies", "TV Shows", "Photos");
                var member = AddMember();

                Mocker.Resolve<PortalServerUsersService>().Link(member, Friend, Admin).Success.Should().BeTrue();
                var linked = await ReadBackAsync("[linked]");
                linked.Libraries.Should().BeEquivalentTo("Movies", "TV Shows", "Anime", "Photos", "Music");
                linked.AllowSync.Should().Be("1", "downloads stay as the admin set them");

                TurnOff(member, ContentType.Music);
                await Mocker.Resolve<MediaServerSharing>().SyncAsync(member);

                var after = await ReadBackAsync("[music off]");
                after.Libraries.Should().BeEquivalentTo("Movies", "TV Shows", "Anime", "Photos");
                after.AllowSync.Should().Be("1");
                after.Id.Should().Be(linked.Id, "the friend's own share, never a new one");
            }
            finally
            {
                await LivePlexSharingFixture.EndStandInSharesAsync("username", Friend);
                Log("[cleanup] the check's share is gone from the stand-in");
            }
        }

        [Test]
        public async Task a_waiting_invite_is_no_failure_and_gets_its_libraries_once_accepted()
        {
            if (!await LivePlexSharingFixture.StandInReadyAsync())
            {
                Assert.Ignore("the dev stack's test Plex isn't up (docker\\dev.ps1 -Stack dev up)");
            }

            try
            {
                Mocker.GetMock<IGuildSetupService>().Setup(g => g.GetConfig()).Returns(new DiscordGuildConfig { AdminChannelId = AdminChannel.ToString() });
                await ShareAsFriendAsync(ConnectPlex(), FriendsEmail, "Photos");
                var sent = (await ReadBackAsync("[waiting] sent by the admin:", FriendsEmail)).Id;
                var member = AddMember();

                // A member stuck since before the update that brought this.
                Mocker.Resolve<IMediaServerAccountRepository>().Insert(new MediaServerAccount { UserId = member, Provider = MediaServerProvider.Plex, Username = Friend, ShareError = "Plex's account service refused the request (400).", Added = DateTime.UtcNow });
                var sharing = Mocker.Resolve<MediaServerSharing>();
                sharing.Execute(new MediaServerShareCheckCommand());
                await StillWaitsAsync("linked by the username", member, sent, "Photos");

                TurnOff(member, ContentType.Music);
                await sharing.SyncAsync(member);
                await StillWaitsAsync("access changed", member, sent, "Photos");

                sharing.HandleAsync(new MediaServerLinkedEvent(member));
                await StillWaitsAsync("approved again", member, sent, "Photos");

                // Plex lists the invite by the email, so its libraries are put right while it waits.
                await RelinkAsync(member, FriendsEmail);
                await StillWaitsAsync("linked by the email", member, sent, "Photos", "Movies", "TV Shows", "Anime");

                // The username can't be told to be the same account until they accept: what the invite has stays.
                await RelinkAsync(member, Friend);
                await StillWaitsAsync("linked by the username again", member, sent, "Photos", "Movies", "TV Shows", "Anime");

                // All a restart asks, and every 15 minutes after.
                sharing.Execute(new MediaServerShareCheckCommand());
                await StillWaitsAsync("restarted", member, sent, "Photos", "Movies", "TV Shows", "Anime");

                using (var accepted = await LivePlexSharingFixture.StandIn.PostAsync($"/stand-in/accept?username={Friend}", null))
                {
                    accepted.EnsureSuccessStatusCode();
                }

                sharing.Execute(new MediaServerShareCheckCommand());
                var share = await ReadBackAsync("[accepted]");
                share.Id.Should().Be(sent);
                share.Libraries.Should().BeEquivalentTo("Photos", "Movies", "TV Shows", "Anime");
                Account(member).ShareError.Should().BeNull();
                NobodyWasTold();
            }
            finally
            {
                await LivePlexSharingFixture.EndStandInSharesAsync("username", FriendsEmail);
                await LivePlexSharingFixture.EndStandInSharesAsync("username", Friend);
                Log("[cleanup] the check's invite is gone from the stand-in");
            }
        }

        // The invite the admin sent is the only one, as it was or with its libraries put right, and it's no failure.
        private async Task StillWaitsAsync(string step, int member, string sent, params string[] libraries)
        {
            var share = await ReadBackAsync($"[waiting] {step}:", FriendsEmail);
            share.Id.Should().Be(sent);
            share.Libraries.Should().BeEquivalentTo(libraries);
            Account(member).ShareStatus.Should().Be(ShareStatus.Invited);
            NobodyWasTold();
        }

        private void NobodyWasTold() =>
            Mocker.GetMock<IDiscordGuildGateway>().Verify(g => g.SendMessageAsync(It.IsAny<ulong>(), It.IsAny<InteractionReply>()), Times.Never());

        private MediaServerAccount Account(int member) => Mocker.Resolve<IMediaServerAccountRepository>().Find(member, MediaServerProvider.Plex);

        private async Task RelinkAsync(int member, string username)
        {
            var account = Account(member);
            account.Username = username;
            Mocker.Resolve<IMediaServerAccountRepository>().Update(account);
            await Mocker.Resolve<MediaServerSharing>().SyncAsync(member);
        }

        private void TurnOff(int member, ContentType type)
        {
            var access = Mocker.Resolve<IUserMediaAccessRepository>().GetForUser(member).Single(a => a.ContentType == type);
            access.State = AccessState.Off;
            Mocker.Resolve<IUserMediaAccessRepository>().Update(access);
        }

        // Signed in at the stand-in with the test Plex's libraries mapped by type, as the app's settings map them
        // (Photos isn't a type Requestarr requests, so it's mapped to none). Answers the libraries by name: plex.tv's id.
        private Dictionary<string, int> ConnectPlex()
        {
            UseRealHttp();
            _token = LivePlexSharingFixture.SignInAtStandIn(Mocker, out var plexTv);
            var server = plexTv.Servers(_token).Single();
            _serverId = server.Id;

            var listed = XDocument.Parse(GetAsPlex($"/api/servers/{server.Id}")).Descendants("Section").ToList();
            var libraries = listed.Select(s => new PlexLibrary { Key = (string)s.Attribute("key"), Title = (string)s.Attribute("title"), Type = TypeOf((string)s.Attribute("type")) }).ToList();
            var definition = new MediaServerDefinition { Id = 1, Name = "Plex", Implementation = nameof(Plex), Enable = true, Settings = new PlexSettings { AuthToken = _token, ServerId = server.Id, Libraries = libraries } };
            var plex = Mocker.Resolve<Plex>();
            plex.Definition = definition;
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition> { definition });
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.GetInstance(definition)).Returns(plex);
            Log($"[plex] signed in at the stand-in; {server.Name}'s libraries: {string.Join(", ", libraries.Select(l => $"{l.Title} ({l.Type?.ToString() ?? "not requested"})"))}");

            return listed.ToDictionary(s => (string)s.Attribute("title"), s => (int)s.Attribute("id"));
        }

        // As the admin shares a friend in Plex: these libraries, with downloads on.
        private async Task ShareAsFriendAsync(Dictionary<string, int> sections, string invited, params string[] titles)
        {
            var body = JsonSerializer.Serialize(new
            {
                server_id = _serverId,
                shared_server = new { library_section_ids = titles.Select(t => sections[t]).ToList(), invited_email = invited },
                sharing_settings = new { allowSync = "1" }
            });
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/servers/{_serverId}/shared_servers") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            request.Headers.Add("X-Plex-Token", _token);
            using var answer = await LivePlexSharingFixture.StandIn.SendAsync(request);
            answer.EnsureSuccessStatusCode();

            var shared = await ReadBackAsync("[shared]", invited);
            shared.AllowSync.Should().Be("1");
        }

        // An onboarded member (a channel and a Discord account; Discord itself isn't reached) with movie, TV and music access.
        private int AddMember()
        {
            UseRealRepositories();
            var user = Mocker.Resolve<IRequestarrUserRepository>().Insert(new RequestarrUser { DisplayName = "Friend", Status = UserStatus.Active, PrivateChannelId = "1000", Added = DateTime.UtcNow });
            Mocker.Resolve<IUserIdentityRepository>().Insert(new UserIdentity { UserId = user.Id, Provider = UserIdentity.DiscordProvider, ExternalId = "2000", Username = "automated-check-member", Linked = DateTime.UtcNow });

            foreach (var type in new[] { ContentType.Movie, ContentType.Tv, ContentType.Music })
            {
                Mocker.Resolve<IUserMediaAccessRepository>().Insert(new UserMediaAccess { UserId = user.Id, ContentType = type, State = AccessState.AutoApprove });
            }

            return user.Id;
        }

        private static async Task<(string Id, List<string> Libraries, string AllowSync)> ReadBackAsync(string step, string account = Friend)
        {
            using var read = JsonDocument.Parse(await LivePlexSharingFixture.StandIn.GetStringAsync("/stand-in/shares"));
            var share = read.RootElement.GetProperty("shares").EnumerateArray().Single(s => s.GetProperty("username").GetString() == account);
            var libraries = share.GetProperty("libraries").EnumerateArray().Select(l => l.GetString()).ToList();
            var allowSync = share.GetProperty("allowSync").GetString();
            Log($"{step} share {share.GetProperty("id").GetString()}: {string.Join(", ", libraries)}; downloads {(allowSync == "1" ? "on" : "off")}");

            return (share.GetProperty("id").GetString(), libraries, allowSync);
        }

        private string GetAsPlex(string path)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("X-Plex-Token", _token);
            using var answer = LivePlexSharingFixture.StandIn.Send(request);
            answer.EnsureSuccessStatusCode();
            return answer.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        }

        private void UseRealRepositories()
        {
            Mocker.SetConstant<IRequestarrUserRepository>(Mocker.Resolve<RequestarrUserRepository>());
            Mocker.SetConstant<IUserIdentityRepository>(Mocker.Resolve<UserIdentityRepository>());
            Mocker.SetConstant<IUserMediaAccessRepository>(Mocker.Resolve<UserMediaAccessRepository>());
            Mocker.SetConstant<IMediaServerAccountRepository>(Mocker.Resolve<MediaServerAccountRepository>());
            Mocker.SetConstant<IAuditRepository>(Mocker.Resolve<AuditRepository>());
            Mocker.SetConstant<IAuditService>(Mocker.Resolve<AuditService>());
            Mocker.SetConstant<IMediaServerDirectory>(Mocker.Resolve<MediaServerDirectory>());
            Mocker.SetConstant<IUserManagementService>(Mocker.Resolve<UserManagementService>());
            Mocker.SetConstant<IMediaServerConnections>(Mocker.Resolve<MediaServerConnections>());
            Mocker.SetConstant<IMediaServerLinks>(Mocker.Resolve<MediaServerLinks>());

            // A link is shared as the app does it: the sharing hears of it at once.
            var sharing = Mocker.Resolve<MediaServerSharing>();
            sharing.QuietPeriod = TimeSpan.Zero;
            Mocker.SetConstant(sharing);
            Mocker.GetMock<IEventAggregator>().Setup(e => e.PublishEvent(It.IsAny<MediaServerLinkedEvent>())).Callback<MediaServerLinkedEvent>(sharing.HandleAsync);
            Mocker.GetMock<IBackendService>().Setup(b => b.DefaultAccess(It.IsAny<ContentType>())).Returns(AccessState.Off);
        }

        private static ContentType? TypeOf(string plexType) => plexType switch
        {
            "movie" => ContentType.Movie,
            "show" => ContentType.Tv,
            "artist" => ContentType.Music,
            _ => null
        };

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
