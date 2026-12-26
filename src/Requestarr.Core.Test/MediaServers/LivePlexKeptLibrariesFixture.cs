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
    // The check's share and member end afterwards, pass or fail. Never runs in CI (ManualTest). Needs the dev stack's
    // Plex up (docker\dev.ps1 -Stack dev up); Discord isn't used.
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LivePlexKeptLibrariesFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LivePlexKeptLibrariesFixture : DbTest
    {
        private const string Friend = "automated-check-friend";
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
                await ShareAsFriendAsync(sections, "Movies", "TV Shows", "Photos");
                var member = AddMember();

                Mocker.Resolve<PortalServerUsersService>().Link(member, Friend, Admin).Success.Should().BeTrue();
                var linked = await ReadBackAsync("[linked]");
                linked.Libraries.Should().BeEquivalentTo("Movies", "TV Shows", "Anime", "Photos", "Music");
                linked.AllowSync.Should().Be("1", "downloads stay as the admin set them");

                var music = Mocker.Resolve<IUserMediaAccessRepository>().GetForUser(member).Single(a => a.ContentType == ContentType.Music);
                music.State = AccessState.Off;
                Mocker.Resolve<IUserMediaAccessRepository>().Update(music);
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
        private async Task ShareAsFriendAsync(Dictionary<string, int> sections, params string[] titles)
        {
            var body = JsonSerializer.Serialize(new
            {
                server_id = _serverId,
                shared_server = new { library_section_ids = titles.Select(t => sections[t]).ToList(), invited_email = Friend },
                sharing_settings = new { allowSync = "1" }
            });
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/servers/{_serverId}/shared_servers") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            request.Headers.Add("X-Plex-Token", _token);
            using var answer = await LivePlexSharingFixture.StandIn.SendAsync(request);
            answer.EnsureSuccessStatusCode();

            var shared = await ReadBackAsync("[shared]");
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

        private static async Task<(string Id, List<string> Libraries, string AllowSync)> ReadBackAsync(string step)
        {
            using var read = JsonDocument.Parse(await LivePlexSharingFixture.StandIn.GetStringAsync("/stand-in/shares"));
            var share = read.RootElement.GetProperty("shares").EnumerateArray().Single(s => s.GetProperty("username").GetString() == Friend);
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
