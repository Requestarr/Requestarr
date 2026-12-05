using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Configuration.Events;
using NzbDrone.Core.ThingiProvider.Events;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Backends.MediaManagers;
using Requestarr.Core.Provisioning;
using Requestarr.Core.Requests;
using Requestarr.Core.SeriesFixes;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.TitleSettings;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.SeriesFixes
{
    // Live, on the dev stack's TEST Sonarr and Radarr, read back from them: the shipped Pokémon fix is built only when
    // Pokémon is requested and reused after; the server's setting turned off and on takes its tag off the show and puts it
    // back; the test Sonarr's own Apply series fixes overrides the setting, and the show's own choice overrides both; and a movie fix (a temporary entry, the shipped list has none) is
    // built the same way in Radarr. The titles, the fixes' tags and their profiles are removed afterwards, pass or fail,
    // and the owner's own tags and profiles are never touched.
    //   set -a; . docker/secrets.env; set +a
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveSeriesFixFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LiveSeriesFixFixture : DiscordScenario
    {
        private const int Pokemon = ShippedFixes.PokemonTvdbId;
        private const int Matrix = 603;

        private static readonly TitleFix MovieFix = new(ContentType.Movie, Matrix, "The Matrix (1999)", "live-check-matrix", new List<string>(), new List<string> { "Resurrections" }, "The Matrix (1999): live check", "A live check's temporary movie fix.");

        private static readonly App TestSonarr = new(LiveDev.SonarrUrl, LiveDev.SonarrKey, "series", "tvdbId");
        private static readonly App TestRadarr = new(LiveDev.RadarrUrl, LiveDev.RadarrKey, "movie", "tmdbId");

        private readonly Actor _admin = Actor.Web("owner");

        private IHttpClient Http => Mocker.Resolve<IHttpClient>();
        private ISeriesFixService Fixes => Mocker.Resolve<ISeriesFixService>();
        private IConfigService Settings => Mocker.Resolve<IConfigService>();
        private TitleFix PokemonFix => ShippedFixes.All.Single(f => f.ExternalId == Pokemon);

        protected override void UseBackends()
        {
            if (string.IsNullOrWhiteSpace(TestSonarr.Key) || string.IsNullOrWhiteSpace(TestRadarr.Key))
            {
                Assert.Ignore("SONARR_TEST_API_KEY / RADARR_TEST_API_KEY not set");
            }

            UseRealHttp();
            Mocker.SetConstant<ISonarrApi>(Mocker.Resolve<SonarrApi>());
            Mocker.SetConstant<IRadarrApi>(Mocker.Resolve<RadarrApi>());
            Mocker.SetConstant<IBackendService>(Mocker.Resolve<BackendService>());
            Mocker.SetConstant<ISeriesFixRepository>(Mocker.Resolve<SeriesFixRepository>());
            var catalog = Mocker.Resolve<SeriesFixCatalog>();
            catalog.Shipped = ShippedFixes.All.Append(MovieFix).ToList();
            Mocker.SetConstant<ISeriesFixCatalog>(catalog);
            Mocker.SetConstant<ISeriesFixService>(Mocker.Resolve<SeriesFixService>());
            Mocker.Resolve<IBackendService>().SyncFromProvisioning(new BackendsProvisioning
            {
                Radarr = new List<BackendInstanceProvisioning>
                {
                    new() { Name = "Radarr (test)", Url = TestRadarr.Url, ApiKey = TestRadarr.Key, DefaultAccess = "approval", QualityProfile = "HD-1080p", RootFolder = "/data/movies", Purpose = "everything" }
                },
                Sonarr = new List<BackendInstanceProvisioning>
                {
                    new() { Name = "Sonarr (test)", Url = TestSonarr.Url, ApiKey = TestSonarr.Key, DefaultAccess = "approval", QualityProfile = "HD-1080p", RootFolder = "/data/tv", SeriesType = "standard", Purpose = "everything" }
                }
            });
        }

        [Test]
        public async Task a_shows_fix_follows_the_server_setting_and_its_own_choice_read_back_from_sonarr()
        {
            try
            {
                await CleanUp(TestSonarr, PokemonFix);
                (await Names(TestSonarr, "tag")).Should().NotContain(PokemonFix.TagName, "nothing is made before anyone asks");
                await AddMembers("tv");

                var reply = await RequestShow(Alice);
                var tagId = await TagId(TestSonarr, PokemonFix);
                (await ItemTags(TestSonarr, Pokemon)).Should().Contain(tagId);
                (await Names(TestSonarr, "releaseprofile")).Count(n => n == PokemonFix.ProfileName).Should().Be(1);
                reply.Should().Contain("Series fix:");
                Log($"[fix] built on request: tag {PokemonFix.TagName}={tagId}, profile \"{PokemonFix.ProfileName}\"");

                await RequestShow(Bob);
                (await Names(TestSonarr, "tag")).Count(n => n == PokemonFix.TagName).Should().Be(1);
                (await Names(TestSonarr, "releaseprofile")).Count(n => n == PokemonFix.ProfileName).Should().Be(1);
                Log("[fix] reused: one tag and one profile after a second request");

                ServerSetting(false);
                (await ItemTags(TestSonarr, Pokemon)).Should().NotContain(tagId);
                Requests(Pokemon).Should().OnlyContain(r => r.AppliedFix == null);
                Log($"[setting] off: tags now [{string.Join(", ", await ItemTags(TestSonarr, Pokemon))}]");

                (await Fixes.ChooseAsync(ContentType.Tv, Pokemon, true, _admin)).Success.Should().BeTrue();
                (await ItemTags(TestSonarr, Pokemon)).Should().Contain(tagId, "the show's own choice wins over the setting");
                Mocker.Resolve<ITitleSettingRepository>().For(ContentType.Tv, Pokemon).SeriesFix.Should().BeTrue();
                Log($"[choice] on while the setting is off: tags [{string.Join(", ", await ItemTags(TestSonarr, Pokemon))}]");

                (await Fixes.ChooseAsync(ContentType.Tv, Pokemon, null, _admin)).Success.Should().BeTrue();
                (await ItemTags(TestSonarr, Pokemon)).Should().NotContain(tagId, "following the setting again, which is off");

                ServerSetting(true);
                (await ItemTags(TestSonarr, Pokemon)).Should().Contain(tagId);
                Log($"[setting] on again: tags [{string.Join(", ", await ItemTags(TestSonarr, Pokemon))}]");

                ConnectionSetting(SeriesFixDefaults.Off);
                (await ItemTags(TestSonarr, Pokemon)).Should().NotContain(tagId, "the connection's Off wins over the global default");
                Log($"[connection] Sonarr (test) set to Off: tags [{string.Join(", ", await ItemTags(TestSonarr, Pokemon))}]");
                ConnectionSetting(SeriesFixDefaults.Global);
                (await ItemTags(TestSonarr, Pokemon)).Should().Contain(tagId, "back on the global default, which is on");
                Log($"[connection] back to Global Default (On): tags [{string.Join(", ", await ItemTags(TestSonarr, Pokemon))}]");

                (await Fixes.ChooseAsync(ContentType.Tv, Pokemon, false, _admin)).Success.Should().BeTrue();
                (await ItemTags(TestSonarr, Pokemon)).Should().NotContain(tagId, "the show's own off wins over the setting");
                ServerSetting(false);
                ServerSetting(true);
                (await ItemTags(TestSonarr, Pokemon)).Should().NotContain(tagId, "a show with its own choice ignores the setting");
                Log("[choice] off while the setting is on: stays off through a setting change");
                LogAudit();
            }
            finally
            {
                ServerSetting(true);
                ConnectionSetting(SeriesFixDefaults.Global);
                await CleanUp(TestSonarr, PokemonFix);
            }
        }

        [Test]
        public async Task a_movie_fix_is_built_in_radarr_on_request_and_switched_off_from_its_page()
        {
            try
            {
                await CleanUp(TestRadarr, MovieFix);
                await AddMembers("movie");

                var reply = await RequestMovie(Alice);
                var tagId = await TagId(TestRadarr, MovieFix);
                var profile = (await Get(TestRadarr, "releaseprofile")).Children<JObject>().Single(p => (string)p["name"] == MovieFix.ProfileName);
                (await ItemTags(TestRadarr, Matrix)).Should().Contain(tagId);
                profile["ignored"].Select(t => (string)t).Should().Equal("Resurrections");
                profile["tags"].Select(t => (int)t).Should().Equal(tagId);
                Requests(Matrix).Single().AppliedFix.Should().Be(MovieFix.Description);
                Log($"[movie] request: {reply.Replace("\n", " | ")}");
                Log($"[movie] radarr: tag {MovieFix.TagName}={tagId}, profile \"{profile["name"]}\" ignored={string.Join(",", profile["ignored"])}");

                (await Fixes.ChooseAsync(ContentType.Movie, Matrix, false, _admin)).Success.Should().BeTrue();
                (await ItemTags(TestRadarr, Matrix)).Should().NotContain(tagId);
                Requests(Matrix).Single().AppliedFix.Should().BeNull();
                Log($"[movie] off from its page: tags [{string.Join(", ", await ItemTags(TestRadarr, Matrix))}]");
                LogAudit();
            }
            finally
            {
                await CleanUp(TestRadarr, MovieFix);
            }
        }

        private async Task AddMembers(string type)
        {
            await AddUser(Alice);
            await AddUser(Bob);
            await Harness.SendAsync(AdminCommand("user access", Alice).WithOption("type", type).WithOption("level", "auto"));
            await Harness.SendAsync(AdminCommand("user access", Bob).WithOption("type", type).WithOption("level", "auto"));
        }

        // Settings, Series Fixes' "Automatically apply series fixes", saved as the web app saves it.
        private void ServerSetting(bool on)
        {
            Settings.SaveConfigDictionary(new Dictionary<string, object> { [nameof(IConfigService.AutoApplySeriesFixes)] = on });
            ((SeriesFixService)Fixes).HandleAsync(new ConfigSavedEvent());
        }

        // The test Sonarr's Apply series fixes, saved as its connection window saves it.
        private void ConnectionSetting(string choice)
        {
            var repository = Mocker.Resolve<IBackendRepository>();
            var sonarr = repository.FindByName("Sonarr (test)");
            sonarr.Config.ApplySeriesFixes = choice;
            repository.Update(sonarr);
            ((SeriesFixService)Fixes).HandleAsync(new ProviderUpdatedEvent<IMediaManager>(sonarr));
        }

        private async Task<string> RequestShow(ulong user)
        {
            var run = await Harness.SendAsync(FakeInteraction.SelectMenu($"{RequestRoutes.Seasons}:{Pokemon}", "s1").By(user).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(user)));
            return run.LastReply.Content;
        }

        private async Task<string> RequestMovie(ulong user)
        {
            var run = await Harness.SendAsync(FakeInteraction.Button($"{RequestRoutes.Make}:movie:{Matrix}").By(user).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(user)));
            return run.LastReply.Content;
        }

        private List<Request> Requests(int externalId) => Mocker.Resolve<IRequestRepository>().All().Where(r => r.ExternalId == externalId).ToList();

        private void LogAudit()
        {
            foreach (var entry in Mocker.Resolve<IAuditRepository>().All().Where(a => a.Action.StartsWith("seriesfix")))
            {
                Log($"[audit] {entry.Action} {entry.TargetType} {entry.TargetId}: {entry.Detail}");
            }
        }

        private async Task<int> TagId(App app, TitleFix fix) =>
            (int)(await Get(app, "tag")).Children<JObject>().Single(t => (string)t["label"] == fix.TagName)["id"];

        private async Task<List<int>> ItemTags(App app, int externalId) =>
            (await Get(app, app.Items)).Children<JObject>().Single(s => (int)s[app.IdField] == externalId)["tags"].Select(t => (int)t).ToList();

        private async Task<List<string>> Names(App app, string resource) =>
            (await Get(app, resource)).Children<JObject>().Select(i => (string)(i["label"] ?? i["name"])).ToList();

        // Only what this check made: the title, and the tag and profile named as its fix.
        private async Task CleanUp(App app, TitleFix fix)
        {
            foreach (var item in (await Get(app, app.Items)).Children<JObject>().Where(s => (int)s[app.IdField] == fix.ExternalId))
            {
                await Delete(app, $"{app.Items}/{(int)item["id"]}?deleteFiles=true");
            }

            foreach (var profile in (await Get(app, "releaseprofile")).Children<JObject>().Where(p => (string)p["name"] == fix.ProfileName))
            {
                await Delete(app, $"releaseprofile/{(int)profile["id"]}");
            }

            foreach (var tag in (await Get(app, "tag")).Children<JObject>().Where(t => (string)t["label"] == fix.TagName))
            {
                await Delete(app, $"tag/{(int)tag["id"]}");
            }
        }

        private async Task<JArray> Get(App app, string resource)
        {
            var request = new HttpRequestBuilder($"{app.Url}/api/v3/").Resource(resource).SetHeader("X-Api-Key", app.Key).Build();
            return JArray.Parse((await Http.GetAsync(request)).Content);
        }

        private Task Delete(App app, string resource)
        {
            var request = new HttpRequestBuilder($"{app.Url}/api/v3/").Resource(resource).SetHeader("X-Api-Key", app.Key).Build();
            request.Method = System.Net.Http.HttpMethod.Delete;
            return Http.ExecuteAsync(request);
        }

        private static void Log(string line) => TestContext.Progress.WriteLine(line);

        // A test app: its address and key, its library's resource and the ID field a title is found by.
        private sealed record App(string Url, string Key, string Items, string IdField);
    }
}
