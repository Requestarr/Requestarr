using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord.Handlers;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Provisioning;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Upgrades;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.Upgrades
{
    // Live: /replace on a movie and a track, and /upgrade on a movie and an artist, through the real handlers into the dev
    // stack's TEST Radarr and Lidarr (in the automated run, its lane's own), read back from those apps. Discord is the
    // in-process one; the live replace episode check covers the real bot. A movie is added to the test Radarr and given a
    // placeholder file (fake-download's helper), and so is an album in the test Lidarr. Replacing removes the file and
    // starts a search (no grab in either app's history, so nothing is blocked). The movie's upgrades walk the connection's
    // default Upgrades setting: a quality profile with a 1080p WEB cutoff made for the check, a better copy in the same tier
    // (automatic), 4K picked on the card (an admin's approval, then approved) and the top. The artist's upgrades walk to the
    // best profile, one quality menu with no Keep. Both commands take only the title; the rest is picked on their cards.
    // Removes the movie, the artist, their files and the profile it made. Never runs in CI (ManualTest).
    //   set -a; . docker/secrets.env; set +a
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveReplaceAndUpgradeFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LiveReplaceAndUpgradeFixture : FeedScenario
    {
        private const int Heat = 949;
        private const string Portishead = "8f6bd1e4-fbe1-4f50-aa9b-94c450ec0f11";
        private const string Dummy = "Dummy";
        private const string WebProfile = "WEB-1080p (live check)";

        // Lidarr reads a new artist's albums in the background, and a refresh must end before the artist is deleted.
        private const int WaitSeconds = 120;

        // At most this many /upgrades from Lidarr's lowest profile to its best.
        private const int MusicSteps = 4;

        private static string RadarrUrl => LiveDev.RadarrUrl;
        private static string LidarrUrl => LiveDev.LidarrUrl;

        private IHttpClient Http => Mocker.Resolve<IHttpClient>();

        private BackendInstance RadarrInstance => Mocker.Resolve<IBackendService>().Default(ContentType.Movie);

        private BackendInstance LidarrInstance => Mocker.Resolve<IBackendService>().Default(ContentType.Music);

        protected override void UseBackends()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.RadarrKey) || string.IsNullOrWhiteSpace(LiveDev.LidarrKey))
            {
                Assert.Ignore("RADARR_TEST_API_KEY / LIDARR_TEST_API_KEY not set");
            }

            UseRealHttp();
            Mocker.SetConstant<IRadarrApi>(Mocker.Resolve<RadarrApi>());
            Mocker.SetConstant<ISonarrApi>(Mocker.Resolve<SonarrApi>());
            Mocker.SetConstant<ILidarrApi>(Mocker.Resolve<LidarrApi>());
            Mocker.SetConstant<IBackendService>(Mocker.Resolve<BackendService>());
            Mocker.Resolve<IBackendService>().SyncFromProvisioning(new BackendsProvisioning
            {
                Radarr = new List<BackendInstanceProvisioning>
                {
                    new() { Name = "Radarr (test)", Url = RadarrUrl, ApiKey = LiveDev.RadarrKey, DefaultAccess = "auto", QualityProfile = "HD-1080p", RootFolder = "/data/movies", Default = true }
                },
                Lidarr = new List<BackendInstanceProvisioning>
                {
                    new() { Name = "Lidarr (test)", Url = LidarrUrl, ApiKey = LiveDev.LidarrKey, DefaultAccess = "auto", QualityProfile = "Standard", RootFolder = "/data/music", MetadataProfile = "Standard" }
                }
            });
            Mocker.Resolve<IBackendService>().CheckAllAsync().GetAwaiter().GetResult();
        }

        [SetUp]
        public Task StartClean() => CleanUpAsync();

        [TearDown]
        public Task CleanUp() => CleanUpAsync();

        [Test]
        public async Task replacing_a_movie_removes_its_file_and_searches_again()
        {
            var movieId = await AddMovieAsync();
            LiveFakeDownload.Run("movie", "Heat");

            var posted = await ReplaceAsync(RadarrInstance, movieId, ("What's wrong", "picture"));
            var flag = Mocker.Resolve<IEpisodeFlagRepository>().All().Single();
            var movie = await RadarrAsync(HttpMethod.Get, $"movie/{movieId}");
            var search = await RadarrAsync(HttpMethod.Get, $"command/{flag.SearchCommandId}");
            Log($"[movie replace] /replace title only, the card's reason, Replace -> \"{Flat(posted)}\"; Radarr, read back: hasFile={movie["hasFile"]}; command {flag.SearchCommandId} {search["name"]} {search["status"]}; blocked: {flag.Block}");

            posted.Should().Contain("Replacing Heat (1995) (Picture problem). The bad copy is removed, and a new one is on its way.");
            ((bool)movie["hasFile"]).Should().BeFalse();
            ((string)search["name"]).Should().Be("MoviesSearch");
            ((JArray)search["body"]["movieIds"]).Select(i => (int)i).Should().Equal(movieId);
            flag.Block.Should().Be(BlockOutcome.NoRecord, "a manual import has no grab to block");
        }

        [Test]
        public async Task a_movie_upgrades_within_its_tier_then_into_4k_with_approval_then_stops_at_the_top()
        {
            var movieId = await AddMovieAsync();
            var profiles = await ProfilesAsync(RadarrAsync);
            var web = await AddWebProfileAsync(profiles["HD-1080p"]);
            await SetMovieProfileAsync(movieId, web);
            Log($"[upgrade] tiers: {string.Join(", ", QualityTiers.Sort(BackendImplementations.Radarr, (await RadarrAsync(HttpMethod.Get, "qualityprofile")).Children<JObject>().ToList()).Select(t => $"{t.Label} (#{t.Id})"))}");

            var first = await UpgradeCardAsync(RadarrInstance, movieId);
            Log($"[upgrade] the card -> {Describe(first)}");
            first.Content.Should().Be("**Upgrade Heat (1995)**\nYou have: 1080p WEB-DL (streaming copy)");
            first.SelectMenu.Options[0].Label.Should().Be("Keep 1080p");
            first.MoreMenus.Single().Options[0].Label.Should().Be("Keep WEB-DL (streaming copy)");

            var within = await PressAsync(first);
            var afterWithin = (int)(await RadarrAsync(HttpMethod.Get, $"movie/{movieId}"))["qualityProfileId"];
            Log($"[upgrade] Upgrade with the best 1080p picked -> \"{within}\"; Radarr, read back: profile #{afterWithin}");
            within.Should().Be("Upgrading Heat (1995) to 1080p Blu-ray. It'll swap in when it's found.");
            afterWithin.Should().Be(profiles["HD-1080p"]);

            var second = await UpgradeCardAsync(RadarrInstance, movieId);
            var resolution = second.SelectMenu.Options.Single(o => o.Label.StartsWith("4K"));
            var uhd = (await Harness.SendAsync(Mine(FakeInteraction.SelectMenu(second.SelectMenu.CustomId, resolution.Value)))).LastReply;
            Log($"[approval] picked \"{resolution.Label}\" -> {Describe(uhd)}");
            uhd.MoreMenus.Single().Options.Should().OnlyContain(o => o.Label.EndsWith(UpgradeText.NeedsOk), "the quality list is 4K's");

            var up = await PressAsync(uhd);
            var card = Discord.Channels[AdminChannel].Messages.Last(m => m.Buttons.Any(b => b.CustomId.StartsWith(UpgradeRoutes.Approve)));
            Log($"[approval] into 4K -> \"{up}\"; the admins' card: \"{Flat(card.Content)}\" buttons {string.Join(", ", card.Buttons.Select(b => b.Label))}");
            up.Should().Be("Going to 4K needs an admin's OK. Asked. You'll hear back here.");
            ((int)(await RadarrAsync(HttpMethod.Get, $"movie/{movieId}"))["qualityProfileId"]).Should().Be(profiles["HD-1080p"], "nothing moves before an admin says yes");

            var approved = await Harness.SendAsync(AsAdmin(FakeInteraction.Button(card.Buttons.First().CustomId)));
            var afterApproval = (int)(await RadarrAsync(HttpMethod.Get, $"movie/{movieId}"))["qualityProfileId"];
            Log($"[approval] Approve -> \"{approved.LastReply.Content}\"; the member told \"{Flat(LastMessageIn(Alice))}\"; Radarr, read back: profile #{afterApproval}");
            afterApproval.Should().Be(profiles["Ultra-HD"]);

            var top = await UpgradeCardAsync(RadarrInstance, movieId);
            Log($"[best] at the top -> \"{top.Content}\"");
            top.Content.Should().Be("Heat (1995) is already the best quality this server keeps.");
        }

        [Test]
        public async Task replacing_a_track_removes_only_its_file_and_searches_its_album()
        {
            var (artistId, albumId) = await AddArtistAsync();
            LiveFakeDownload.Run("music", "Portishead", Dummy);
            var before = await TracksAsync(albumId);
            var track = before.First();

            var posted = await ReplaceAsync(LidarrInstance, artistId, ("Album", albumId.ToString()), ("Track", ((int)track["id"]).ToString()), ("What's wrong", "audio"));
            var flag = Mocker.Resolve<IEpisodeFlagRepository>().All().Single();
            var after = await TracksAsync(albumId);
            var search = await LidarrAsync(HttpMethod.Get, $"command/{flag.SearchCommandId}");
            Log($"[track replace] /replace title only, the card's album, track and reason, Replace -> \"{Flat(posted)}\"; Lidarr, read back: tracks with files {before.Count(t => (bool)t["hasFile"])} before, {after.Count(t => (bool)t["hasFile"])} after; command {flag.SearchCommandId} {search["name"]} {search["status"]}");

            posted.Should().Contain($"Replacing {track["title"]} from Dummy (1994) (Audio problem).");
            after.Single(t => (int)t["id"] == (int)track["id"])["hasFile"].Value<bool>().Should().BeFalse();
            after.Count(t => (bool)t["hasFile"]).Should().Be(before.Count(t => (bool)t["hasFile"]) - 1, "only that track's file goes");
            ((string)search["name"]).Should().Be("AlbumSearch");
        }

        [Test]
        public async Task an_artist_upgrades_to_the_best_music_profile()
        {
            var (artistId, _) = await AddArtistAsync();
            var profiles = await ProfilesAsync(LidarrAsync);
            var replies = new List<string>();

            for (var step = 0; step < MusicSteps && replies.LastOrDefault()?.Contains("already the best") != true; step++)
            {
                var card = await UpgradeCardAsync(LidarrInstance, artistId);

                if (card.SelectMenu != null)
                {
                    card.MoreMenus.Should().BeEmpty("music has one quality menu");
                    card.SelectMenu.Options.Should().NotContain(o => o.Label.StartsWith("Keep"));
                }

                replies.Add(card.SelectMenu == null ? card.Content : await PressAsync(card));
                var profile = (int)(await LidarrAsync(HttpMethod.Get, $"artist/{artistId}"))["qualityProfileId"];
                Log($"[music upgrade] the card -> {Describe(card)}; Upgrade -> \"{replies[^1]}\"; Lidarr, read back: profile {profiles.First(p => p.Value == profile).Key}");
            }

            replies.First().Should().StartWith("Upgrading Portishead to ");
            replies.Last().Should().Be("Portishead is already the best quality this server keeps.");
            ((int)(await LidarrAsync(HttpMethod.Get, $"artist/{artistId}"))["qualityProfileId"]).Should().Be(profiles["Lossless"]);
        }

        private FakeInteraction Mine(FakeInteraction interaction) => interaction.By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice));

        // /replace with the title only, each menu on the card picked by its placeholder, then Replace: what the member's
        // channel shows.
        private async Task<string> ReplaceAsync(BackendInstance instance, int itemId, params (string Menu, string Value)[] picks)
        {
            var card = (await Harness.SendAsync(Mine(FakeInteraction.SlashCommand(ReplaceRoutes.Command).WithOption(ReplaceHandler.TitleOption, $"{instance.Id}:{itemId}")))).LastReply;

            foreach (var (menu, value) in picks)
            {
                var select = new[] { card.SelectMenu }.Concat(card.MoreMenus).Single(m => m.Placeholder == menu);
                card = (await Harness.SendAsync(Mine(FakeInteraction.SelectMenu(select.CustomId, value)))).LastReply;
            }

            await Harness.SendAsync(Mine(FakeInteraction.Button(card.Buttons[0].CustomId)));
            return LastMessageIn(Alice);
        }

        private async Task<InteractionReply> UpgradeCardAsync(BackendInstance instance, int itemId) =>
            (await Harness.SendAsync(Mine(FakeInteraction.SlashCommand(UpgradeRoutes.Command).WithOption(UpgradeHandler.TitleOption, $"{instance.Id}:{itemId}")))).LastReply;

        private async Task<string> PressAsync(InteractionReply card) => (await Harness.SendAsync(Mine(FakeInteraction.Button(card.Buttons[0].CustomId)))).LastReply.Content;

        // A card as the member reads it: its text, then each menu's choices with the picked one starred.
        private static string Describe(InteractionReply card) =>
            $"\"{Flat(card.Content)}\" " + string.Join(" | ", new[] { card.SelectMenu }.Concat(card.MoreMenus ?? new List<InteractionSelectMenu>()).Where(m => m != null)
                .Select(m => $"{m.Placeholder}: {string.Join(", ", m.Options.Select(o => o.Default ? $"*{o.Label}*" : o.Label))}"));

        private async Task<int> AddMovieAsync()
        {
            var profiles = await ProfilesAsync(RadarrAsync);
            var movie = (JObject)await RadarrAsync(HttpMethod.Get, $"movie/lookup/tmdb?tmdbId={Heat}");
            movie["qualityProfileId"] = profiles["HD-1080p"];
            movie["rootFolderPath"] = "/data/movies";
            movie["monitored"] = true;
            movie["addOptions"] = new JObject { ["searchForMovie"] = false };
            return (int)(await RadarrAsync(HttpMethod.Post, "movie", movie))["id"];
        }

        // A copy of HD-1080p whose cutoff is its 1080p WEB quality (or group): a 1080p profile below HD-1080p's Bluray.
        private async Task<int> AddWebProfileAsync(int fullHd)
        {
            var profile = (JObject)await RadarrAsync(HttpMethod.Get, $"qualityprofile/{fullHd}");
            var web = profile["items"].Children<JObject>().First(i => Qualities(i).Any(q => (int?)q["resolution"] == 1080 && ((string)q["source"])?.StartsWith("web") == true));
            profile.Remove("id");
            profile["name"] = WebProfile;
            profile["cutoff"] = web["quality"] is JObject single ? single["id"] : web["id"];
            return (int)(await RadarrAsync(HttpMethod.Post, "qualityprofile", profile))["id"];
        }

        private async Task SetMovieProfileAsync(int movieId, int profileId)
        {
            var movie = (JObject)await RadarrAsync(HttpMethod.Get, $"movie/{movieId}");
            movie["qualityProfileId"] = profileId;
            await RadarrAsync(HttpMethod.Put, $"movie/{movieId}", movie);
        }

        private static IEnumerable<JObject> Qualities(JObject item) =>
            item["quality"] is JObject quality ? new[] { quality } : item["items"].Children<JObject>().Select(i => (JObject)i["quality"]);

        // Portishead with its albums read, Dummy's id with them.
        private async Task<(int Artist, int Album)> AddArtistAsync()
        {
            var profiles = await ProfilesAsync(LidarrAsync);
            var metadata = (await LidarrAsync(HttpMethod.Get, "metadataprofile")).Children<JObject>().First(p => (string)p["name"] == "Standard");
            var artist = (JObject)((JArray)await LidarrAsync(HttpMethod.Get, $"artist/lookup?term=lidarr:{Portishead}")).First();
            artist["qualityProfileId"] = profiles["Standard"];
            artist["metadataProfileId"] = metadata["id"];
            artist["rootFolderPath"] = "/data/music";
            artist["monitored"] = true;
            artist["addOptions"] = new JObject { ["monitor"] = "all", ["searchForMissingAlbums"] = false };
            var id = (int)(await LidarrAsync(HttpMethod.Post, "artist", artist))["id"];

            for (var second = 0; second < WaitSeconds; second++)
            {
                var dummy = (await LidarrAsync(HttpMethod.Get, $"album?artistId={id}")).Children<JObject>().FirstOrDefault(a => (string)a["title"] == Dummy);

                if (dummy != null && !await RefreshingAsync())
                {
                    return (id, (int)dummy["id"]);
                }

                await Task.Delay(TimeSpan.FromSeconds(1));
            }

            throw new AssertionException("The test Lidarr didn't read Portishead's albums in time");
        }

        private async Task<List<JObject>> TracksAsync(int albumId) => (await LidarrAsync(HttpMethod.Get, $"track?albumId={albumId}")).Children<JObject>().OrderBy(t => (int)t["absoluteTrackNumber"]).ToList();

        private async Task<bool> RefreshingAsync() =>
            (await LidarrAsync(HttpMethod.Get, "command")).Children<JObject>().Any(c => (string)c["name"] == "RefreshArtist" && (string)c["status"] is "queued" or "started");

        private static async Task<Dictionary<string, int>> ProfilesAsync(Func<HttpMethod, string, JToken, Task<JToken>> app) =>
            (await app(HttpMethod.Get, "qualityprofile", null)).Children<JObject>().ToDictionary(p => (string)p["name"], p => (int)p["id"]);

        // The movie, the artist, their files and the profile the check made gone from the test apps.
        private async Task CleanUpAsync()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.RadarrKey) || string.IsNullOrWhiteSpace(LiveDev.LidarrKey))
            {
                return;
            }

            foreach (var movie in (await RadarrAsync(HttpMethod.Get, "movie")).Children<JObject>().Where(m => (int)m["tmdbId"] == Heat))
            {
                await RadarrAsync(HttpMethod.Delete, $"movie/{(int)movie["id"]}?deleteFiles=true");
                Log($"[cleanup] {movie["title"]} removed from the test Radarr");
            }

            foreach (var profile in (await RadarrAsync(HttpMethod.Get, "qualityprofile")).Children<JObject>().Where(p => (string)p["name"] == WebProfile))
            {
                await RadarrAsync(HttpMethod.Delete, $"qualityprofile/{(int)profile["id"]}");
                Log($"[cleanup] the profile \"{WebProfile}\" removed from the test Radarr");
            }

            for (var second = 0; second < WaitSeconds && await RefreshingAsync(); second++)
            {
                await Task.Delay(TimeSpan.FromSeconds(1));
            }

            foreach (var artist in (await LidarrAsync(HttpMethod.Get, "artist")).Children<JObject>().Where(a => (string)a["foreignArtistId"] == Portishead))
            {
                await LidarrAsync(HttpMethod.Delete, $"artist/{(int)artist["id"]}?deleteFiles=true");
                Log($"[cleanup] {artist["artistName"]} removed from the test Lidarr");
            }
        }

        private Task<JToken> RadarrAsync(HttpMethod method, string resource, JToken body = null) => CallAsync($"{RadarrUrl}/api/v3/", LiveDev.RadarrKey, method, resource, body);

        private Task<JToken> LidarrAsync(HttpMethod method, string resource, JToken body = null) => CallAsync($"{LidarrUrl}/api/v1/", LiveDev.LidarrKey, method, resource, body);

        private async Task<JToken> CallAsync(string api, string key, HttpMethod method, string resource, JToken body)
        {
            var request = new HttpRequestBuilder(api + resource).SetHeader("X-Api-Key", key).Build();
            request.Method = method;

            if (body != null)
            {
                request.Headers.ContentType = "application/json";
                request.SetContent(body.ToString());
            }

            var response = await Http.ExecuteAsync(request);
            return string.IsNullOrWhiteSpace(response.Content) ? null : JToken.Parse(response.Content);
        }

        private static string Flat(string text) => text?.Replace("\n", " | ");

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
