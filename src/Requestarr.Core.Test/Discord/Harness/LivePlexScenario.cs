using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using Requestarr.Core.Backends;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Provisioning;
using Requestarr.Core.Remakes;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Discord.Harness
{
    // For the live checks of what a real Plex shows: the dev stack's TEST Sonarr and Radarr (in the automated run, its lane's
    // own), and a Plex of the check's own that matches the files itself, with a stand-in to find and "download" releases
    // (docker/test-similar-titles.py). Interactions run in process. What the script made goes when the check ends.
    public abstract class LivePlexScenario : FeedScenario
    {
        protected const int MovieLibrary = 1;
        protected const int ShowLibrary = 2;
        protected const int MusicLibrary = 4;
        protected const string Script = "test-similar-titles.py";
        private static readonly TimeSpan LookAgain = TimeSpan.FromSeconds(3);

        protected static JObject Apps { get; private set; }

        protected IHttpClient Http => Mocker.Resolve<IHttpClient>();

        protected IRadarrApi RadarrLive => Mocker.Resolve<IRadarrApi>();

        protected BackendInstance RadarrInstance => Mocker.Resolve<IBackendService>().Default(ContentType.Movie);

        protected BackendInstance SonarrInstance => Mocker.Resolve<IBackendService>().Default(ContentType.Tv);

        [OneTimeSetUp]
        public void StartApps()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.RadarrKey) || string.IsNullOrWhiteSpace(LiveDev.SonarrKey))
            {
                Assert.Ignore("RADARR_TEST_API_KEY / SONARR_TEST_API_KEY not set");
            }

            Apps = JObject.Parse(LiveStackScript.Run(Script, "up"));
        }

        [OneTimeTearDown]
        public void StopApps()
        {
            if (Apps != null)
            {
                LiveStackScript.Run(Script, "down");
            }
        }

        protected override ITitleSource TitleSource => Mocker.Resolve<TitleSource>();

        protected override void UseBackends()
        {
            UseRealHttp();
            Mocker.SetConstant<IRadarrApi>(Mocker.Resolve<RadarrApi>());
            Mocker.SetConstant<ISonarrApi>(Mocker.Resolve<SonarrApi>());
            Mocker.SetConstant<ILidarrApi>(Mocker.Resolve<LidarrApi>());
            Mocker.SetConstant<IBackendService>(Mocker.Resolve<BackendService>());
            Mocker.Resolve<IBackendService>().SyncFromProvisioning(Connections());
        }

        protected virtual BackendsProvisioning Connections() => new()
        {
            Radarr = new() { new() { Name = "Radarr (test)", Url = LiveDev.RadarrUrl, ApiKey = LiveDev.RadarrKey, DefaultAccess = "auto", QualityProfile = "HD-1080p", RootFolder = "/data/movies", Default = true } },
            Sonarr = new() { new() { Name = "Sonarr (test)", Url = LiveDev.SonarrUrl, ApiKey = LiveDev.SonarrKey, DefaultAccess = "auto", QualityProfile = "HD-1080p", RootFolder = "/data/tv", Default = true } }
        };

        // What the stand-in finds from now on, in place of what it did.
        protected Task OfferAsync(params object[] releases) => SendAsync(HttpMethod.Post, $"{Apps["standIn"]}/stand-in/offer", JArray.FromObject(releases));

        protected Task<JToken> PlexAsync(HttpMethod method, string path) => SendAsync(method, $"{Apps["plex"]}{path}", null);

        protected Task ScanAsync(int library) => PlexAsync(HttpMethod.Get, $"/library/sections/{library}/refresh");

        protected async Task<List<JToken>> ShownAsync(int library) => ((await PlexAsync(HttpMethod.Get, $"/library/sections/{library}/all?includeGuids=1"))["MediaContainer"]["Metadata"] ?? new JArray()).ToList();

        protected static bool IsShown(IEnumerable<JToken> entries, string id) => entries.Any(e => IdsOf(e).Contains(id));

        protected static List<string> IdsOf(JToken entry) => (entry["Guid"] ?? new JArray()).Select(g => (string)g["id"]).ToList();

        protected static List<string> PathsOf(JToken entry) => (entry["Media"] ?? new JArray()).SelectMany(m => m["Part"]).Select(p => (string)p["file"]).ToList();

        protected static string Describe(JToken entry) => $"{entry["title"]} ({entry["year"]}) {string.Join(" ", IdsOf(entry).Where(i => i.StartsWith("tmdb") || i.StartsWith("tvdb")))} [{string.Join(", ", PathsOf(entry))}]";

        protected static async Task RemoveAsync(IBackendApi api, BackendInstance instance, Func<LibraryTitle, bool> ours)
        {
            foreach (var queued in await api.GetDownloadsAsync(instance.Config))
            {
                try
                {
                    await api.BlockQueuedAsync(instance.Config, queued.QueueId);
                }
                catch (BackendException ex)
                {
                    // One that came in since the queue was read isn't there any more.
                    Log($"[clean-up] {queued.QueueId}: {ex.Message.Split('\n')[0]}");
                }
            }

            foreach (var title in (await api.GetLibraryAsync(instance.Config)).Where(ours))
            {
                await api.DeleteItemAsync(instance.Config, title.Id);
            }
        }

        protected static async Task<T> UntilAsync<T>(Func<Task<T>> read, Func<T, bool> isThere, TimeSpan within)
        {
            var until = DateTime.UtcNow + within;
            var found = await read();

            while (!isThere(found) && DateTime.UtcNow < until)
            {
                await Task.Delay(LookAgain);
                found = await read();
            }

            return found;
        }

        protected async Task<JToken> SendAsync(HttpMethod method, string url, JToken body, string key = null)
        {
            var request = new HttpRequestBuilder(url).Accept(HttpAccept.Json).Build();
            request.Method = method;
            request.RequestTimeout = TimeSpan.FromMinutes(2);

            if (key != null)
            {
                request.Headers.Add("X-Api-Key", key);
            }

            if (body != null)
            {
                request.Headers.ContentType = "application/json";
                request.SetContent(body.ToString());
            }

            var answer = (await Http.ExecuteAsync(request)).Content;

            return string.IsNullOrWhiteSpace(answer) ? null : JToken.Parse(answer);
        }

        protected static void Log(string line) => TestContext.Progress.WriteLine(line);

        protected void ConnectPlex(string url)
        {
            var plex = new MediaServerDefinition { Id = 1, Name = "Plex", Implementation = "Plex", Enable = true, Settings = new PlexSettings { AuthToken = "none", ServerId = "check", Url = url } };
            Mocker.SetConstant<IPlexServerApi>(Mocker.Resolve<PlexServerApi>());
            var server = Mocker.Resolve<Plex>();
            server.Definition = plex;
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition> { plex });
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.GetInstance(plex)).Returns(server);
        }
    }
}
