using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using Requestarr.Core.MediaServers;
using Requestarr.Test.Common.AutoMoq;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.MediaServers
{
    // Live: Plex sharing (LivePlexSharingCheck) against the dev stack's stand-in for plex.tv, which plays the test Plex's
    // account service and records who it's shared with. Plex is connected by signing in at the stand-in, its libraries
    // mapped as Plex names them, and a made-up Plex account is linked; every share is read back from the stand-in. The
    // fast check: LivePlexTvSharingFixture runs the same against real plex.tv. Never runs in CI (ManualTest). Needs the dev
    // stack's Plex up (docker\dev.ps1 -Stack dev up).
    [TestFixture]
    [ManualTest]
    public class LivePlexSharingFixture : LivePlexSharingCheck
    {
        // A made-up Plex account: the invite only ever reaches the stand-in.
        private const string PlexAccount = "automated-check-plex";

        // The dev stack's plex.tv stand-in, also compared with real plex.tv (LivePlexTvStandInFixture).
        internal static readonly HttpClient StandIn = new() { BaseAddress = new Uri($"http://localhost:{Environment.GetEnvironmentVariable("DEV_PLEX_TV_TEST_PORT") ?? "33401"}") };

        private string _token;

        protected override string Account => PlexAccount;
        protected override string AccountInLog => PlexAccount;

        [Test]
        public Task plex_sharing_follows_the_members_access() => RunCheckAsync();

        protected override async Task<string> NotReadyAsync() =>
            await StandInReadyAsync() ? null : "the dev stack's test Plex isn't up (docker\\dev.ps1 -Stack dev up)";

        // Signed in at the stand-in, the test Plex picked, its libraries mapped as Plex names them.
        protected override void ConnectPlex()
        {
            Mocker.SetConstant<IPlexServerApi>(Mocker.Resolve<PlexServerApi>());
            var token = SignInAtStandIn(Mocker, out var plexTv);
            _token = token;
            var server = plexTv.Servers(token).Single();
            var libraries = XDocument.Parse(Get(StandIn, $"/api/servers/{server.Id}", token)).Descendants("Section")
                .Select(s => new PlexLibrary { Key = (string)s.Attribute("key"), Title = (string)s.Attribute("title"), Type = TypeOf((string)s.Attribute("type")) })
                .ToList();

            UsePlex(Mocker.Resolve<Plex>(), new MediaServerDefinition { Id = 1, Name = "Plex", Implementation = nameof(Plex), Settings = new PlexSettings { AuthToken = token, ServerId = server.Id, Url = PlexTvTestAccounts.DevPlexUrl, Libraries = libraries } });
            Log($"[plex] signed in at the stand-in; {server.Name}'s libraries: {string.Join(", ", libraries.Select(l => $"{l.Title} ({l.Type?.ToString() ?? "not shared"})"))}");
        }

        // The stand-in shares at once, so what it holds now is the answer.
        protected override async Task<IReadOnlyList<string>> LibrariesAsync(string step, IReadOnlyCollection<string> expected)
        {
            using var read = JsonDocument.Parse(await StandIn.GetStringAsync("/stand-in/shares"));

            return read.RootElement.GetProperty("shares").EnumerateArray()
                .Where(s => s.GetProperty("username").GetString() == PlexAccount)
                .SelectMany(s => s.GetProperty("libraries").EnumerateArray().Select(l => l.GetString()))
                .ToList();
        }

        protected override bool InviteWaits => true;

        // As the account's owner would in Plex.
        protected override Task AcceptAsync()
        {
            AcceptAtStandIn(new[] { PlexAccount });

            return Task.CompletedTask;
        }

        internal static void AcceptAtStandIn(IEnumerable<string> accounts)
        {
            using var accepted = StandIn.PostAsync($"/stand-in/accept?{string.Join("&", accounts.Select(a => "username=" + a))}", null).GetAwaiter().GetResult();
            accepted.EnsureSuccessStatusCode();
        }

        protected override async Task<bool?> DownloadsInPlexAsync()
        {
            using var read = JsonDocument.Parse(await StandIn.GetStringAsync("/stand-in/shares"));

            return read.RootElement.GetProperty("shares").EnumerateArray()
                .Where(s => s.GetProperty("username").GetString() == PlexAccount)
                .Select(s => (bool?)(s.GetProperty("allowSync").GetString() == "1"))
                .SingleOrDefault();
        }

        protected override async Task SetDownloadsInPlexAsync(bool allowed)
        {
            using var read = JsonDocument.Parse(await StandIn.GetStringAsync("/stand-in/shares"));
            var id = read.RootElement.GetProperty("shares").EnumerateArray().Single(s => s.GetProperty("username").GetString() == PlexAccount).GetProperty("id").GetString();
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v2/sharing_settings")
            {
                Content = new StringContent($"{{\"invitedId\":{id},\"settings\":{{\"allowSync\":{(allowed ? "true" : "false")}}}}}", Encoding.UTF8, "application/json")
            };
            request.Headers.Add("X-Plex-Token", _token);
            using var answer = await StandIn.SendAsync(request);
            answer.EnsureSuccessStatusCode();
        }

        protected override Task CleanUpAsync() => EndStandInSharesAsync("username", PlexAccount);

        // Only the check's own shares end (by account, or one share by its id): the dev stack's test member keeps theirs.
        internal static async Task EndStandInSharesAsync(string by, string value)
        {
            using (await StandIn.DeleteAsync($"/stand-in/shares?{by}={Uri.EscapeDataString(value)}"))
            {
            }
        }

        // A PlexTv at the stand-in, signed in there the way the browser would: the token.
        internal static string SignInAtStandIn(AutoMoqer mocker, out PlexTv plexTv)
        {
            mocker.GetMock<IConfigService>().SetupGet(c => c.PlexClientIdentifier).Returns("automated-checks");
            plexTv = mocker.Resolve<PlexTv>();
            plexTv.Variable = name => name == PlexTv.AddressVariable ? StandIn.BaseAddress.ToString() : null;
            mocker.SetConstant<IPlexTv>(plexTv);

            var pin = plexTv.CreatePin();
            using (StandIn.PostAsync($"/stand-in/approve?code={pin.Code}", null).GetAwaiter().GetResult())
            {
            }

            return plexTv.TokenFor(pin.Id);
        }

        internal static async Task<bool> StandInReadyAsync()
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

        private static string Get(HttpClient client, string path, string token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("X-Plex-Token", token);
            using var answer = client.Send(request);
            answer.EnsureSuccessStatusCode();
            return answer.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        }
    }
}
