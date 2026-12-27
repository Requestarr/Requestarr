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
    // default Upgrades setting: a better copy in the same tier (automatic), 4K picked on the card (an admin's approval, then
    // approved) and the top, each on a temporary profile Requestarr makes and removes once the better copy is imported
    // (fake-download, by quality). Then a quality no profile there includes, and two movies on one temporary profile, one of
    // which nothing turns up for (the check's clock moved past the connection's days). The artist's upgrade goes to lossless,
    // one quality menu with no Keep. Both commands take only the title; the rest is picked on their cards. Removes the
    // movies, the artist, their files and the profiles made. Never runs in CI (ManualTest).
    //   set -a; . docker/secrets.env; set +a
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveReplaceAndUpgradeFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LiveReplaceAndUpgradeFixture : FeedScenario
    {
        private const int Heat = 949;
        private const string Portishead = "8f6bd1e4-fbe1-4f50-aa9b-94c450ec0f11";
        private const string Dummy = "Dummy";
        private const int Alien = 348;
        private const string WebProfile = "WEB-1080p (live check)";
        private const string DiscProfile = "BR-DISK (live check)";
        private const string BrDisk = "BR-DISK";
        private const int GiveUpDays = 1;

        // Lidarr reads a new artist's albums in the background, and a refresh must end before the artist is deleted.
        private const int WaitSeconds = 120;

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
            await SetMovieProfileAsync(movieId, await AddProfileAsync(WebProfile, IsWeb1080));
            LiveFakeDownload.Run("movie", "Heat");

            var first = await UpgradeCardAsync(RadarrInstance, movieId);
            Log($"[upgrade] the card -> {Describe(first)}");
            first.Content.Should().Be("**Upgrade Heat (1995) · movie**\nYou have: 1080p WEB-DL (streaming copy)");
            first.SelectMenu.Options[0].Label.Should().Be("Keep 1080p");
            first.MoreMenus.Single().Options[0].Label.Should().Be("Keep WEB-DL (streaming copy)");

            var within = await PressAsync(first);
            var made = await MovieProfileAsync(movieId);
            var searches = (await RadarrAsync(HttpMethod.Get, "command")).Children<JObject>().Where(c => (string)c["name"] == "MoviesSearch").SelectMany(c => c["body"]["movieIds"]).Select(i => (int)i).ToList();
            Log($"[upgrade] Upgrade with the best 1080p picked -> \"{within}\"; Radarr, read back: {DescribeProfile(made)}; searches for {string.Join(", ", searches)}");
            within.Should().Be("Upgrading Heat (1995) to 1080p Blu-ray. It'll swap in when it's found.");
            ((string)made["name"]).Should().Be("Requestarr upgrade: 1080p Blu-ray");
            ((bool)made["upgradeAllowed"]).Should().BeTrue();
            AllowedIn(made).Should().OnlyContain(q => (int)q["resolution"] == 1080);
            searches.Should().Contain(movieId);

            LiveFakeDownload.Run("movie", "Heat", "Bluray-1080p");
            await CheckAsync();
            await RestsOnAsync("upgrade", movieId, WebProfile, "its own profile includes the new quality");
            IsToldItsIn("upgrade", "**Heat (1995)** is now 1080p Blu-ray.");

            var second = await UpgradeCardAsync(RadarrInstance, movieId);
            var resolution = second.SelectMenu.Options.Single(o => o.Label.StartsWith("4K"));
            var uhd = (await Harness.SendAsync(Mine(FakeInteraction.SelectMenu(second.SelectMenu.CustomId, resolution.Value)))).LastReply;
            Log($"[approval] picked \"{resolution.Label}\" -> {Describe(uhd)}");
            uhd.MoreMenus.Single().Options.Should().OnlyContain(o => o.Label.EndsWith(UpgradeText.NeedsOk), "the quality list is 4K's");

            var up = await PressAsync(uhd);
            var card = Discord.Channels[AdminChannel].Messages.Last(m => m.Buttons.Any(b => b.CustomId.StartsWith(UpgradeRoutes.Approve)));
            Log($"[approval] into 4K -> \"{up}\"; the admins' card: \"{Flat(card.Content)}\" buttons {string.Join(", ", card.Buttons.Select(b => b.Label))}");
            up.Should().Be("Going to 4K needs an admin's OK. Asked. You'll hear back here.");
            ((string)(await MovieProfileAsync(movieId))["name"]).Should().Be(WebProfile, "nothing moves before an admin says yes");

            var approved = await Harness.SendAsync(AsAdmin(FakeInteraction.Button(card.Buttons.First().CustomId)));
            var afterApproval = await MovieProfileAsync(movieId);
            Log($"[approval] Approve -> \"{approved.LastReply.Content}\"; the member told \"{Flat(LastMessageIn(Alice))}\"; Radarr, read back: {DescribeProfile(afterApproval)}");
            ((string)afterApproval["name"]).Should().StartWith("Requestarr upgrade: 4K ");

            LiveFakeDownload.Run("movie", "Heat", "Remux-2160p");
            await CheckAsync();
            await RestsOnAsync("approval", movieId, "Ultra-HD", "the profile picked includes it, its own doesn't");
            IsToldItsIn("approval", "**Heat (1995)** is now 4K Remux.");

            var top = await UpgradeCardAsync(RadarrInstance, movieId);
            Log($"[best] at the top -> \"{top.Content}\"");
            top.Content.Should().Be("Heat (1995) is already the best quality this server keeps.");
        }

        [Test]
        public async Task a_movie_no_profile_fits_rests_on_requestarrs_own()
        {
            var movieId = await AddMovieAsync();
            await SetMovieProfileAsync(movieId, await AddProfileAsync(WebProfile, IsWeb1080));
            var disc = await AddProfileAsync(DiscProfile, i => Qualities(i).Any(q => (string)q["name"] == BrDisk));
            LiveFakeDownload.Run("movie", "Heat");

            var card = await UpgradeCardAsync(RadarrInstance, movieId);
            var quality = card.MoreMenus.Single();
            var picked = (await Harness.SendAsync(Mine(FakeInteraction.SelectMenu(quality.CustomId, quality.Options.Single(o => o.Label.StartsWith(BrDisk)).Value)))).LastReply;
            var reply = await PressAsync(picked);
            Log($"[resting] the card -> {Describe(picked)}; Upgrade -> \"{reply}\"; Radarr, read back: {DescribeProfile(await MovieProfileAsync(movieId))}");

            // The profile picked goes while the better copy is looked for, and Any, which has every quality, does without this
            // one until the check is over: none there includes it.
            await RadarrAsync(HttpMethod.Delete, $"qualityprofile/{disc}");
            await AllowInAnyAsync(BrDisk, false);
            LiveFakeDownload.Run("movie", "Heat", BrDisk);
            await CheckAsync();
            await RestsOnAsync("resting", movieId, "Requestarr: 1080p BR-DISK", "no other profile includes it");
            ((bool)(await MovieProfileAsync(movieId))["upgradeAllowed"]).Should().BeFalse();
        }

        [Test]
        public async Task two_movies_share_a_temporary_profile_and_one_gives_up()
        {
            var heat = await AddMovieAsync();
            var alien = await AddMovieAsync(Alien);
            var web = await AddProfileAsync(WebProfile, IsWeb1080);
            var instance = RadarrInstance;
            instance.Config.UpgradeGiveUpDays = GiveUpDays;
            Mocker.Resolve<IBackendRepository>().Update(instance);

            foreach (var (movieId, title) in new[] { (heat, "Heat"), (alien, "Alien") })
            {
                await SetMovieProfileAsync(movieId, web);
                LiveFakeDownload.Run("movie", title);
                Log($"[give up] {title}: \"{await PressAsync(await UpgradeCardAsync(RadarrInstance, movieId))}\"");
            }

            var temporary = (await RequestarrProfilesAsync(RadarrAsync)).Single();
            var listed = await Mocker.Resolve<ITitleUpgradeService>().ProfilesAsync(instance.Id);
            Log($"[give up] one temporary profile, as the connection lists it: {string.Join(", ", listed.Select(p => $"{p.Name}: {p.Titles}"))}");
            listed.Should().Equal(new UpgradeProfileUse(temporary, 2));

            LiveFakeDownload.Run("movie", "Heat", "Bluray-1080p");
            await CheckAsync();
            (await RequestarrProfilesAsync(RadarrAsync)).Should().Equal(new[] { temporary }, "Alien is still on it");

            await CheckAsync(GiveUpDays);
            Log($"[give up] nothing for Alien in {GiveUpDays} day; the member told \"{Flat(LastMessageIn(Alice))}\"");
            LastMessageIn(Alice).Should().Contain("No better copy of Alien (1979) turned up in 1 day. You still have 1080p WEB-DL.");
            await RestsOnAsync("give up", alien, WebProfile, "back to its own");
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
            LiveFakeDownload.Run("music", "Portishead", Dummy, "MP3-320");

            var card = await UpgradeCardAsync(LidarrInstance, artistId);
            card.MoreMenus.Should().BeEmpty("music has one quality menu");
            card.SelectMenu.Options.Should().NotContain(o => o.Label.StartsWith("Keep"));
            var reply = await PressAsync(card);
            var made = await ProfileOfAsync(LidarrAsync, $"artist/{artistId}");
            Log($"[music upgrade] the card -> {Describe(card)}; Upgrade -> \"{reply}\"; Lidarr, read back: {DescribeProfile(made)}");
            reply.Should().StartWith("Upgrading Portishead to ");
            ((string)made["name"]).Should().StartWith("Requestarr upgrade: ");

            LiveFakeDownload.Run("music", "Portishead", Dummy, "FLAC");
            await CheckAsync();
            var rests = (string)(await ProfileOfAsync(LidarrAsync, $"artist/{artistId}"))["name"];
            var top = await UpgradeCardAsync(LidarrInstance, artistId);
            Log($"[music upgrade] a FLAC copy imported -> Lidarr, read back: the artist rests on \"{rests}\"; Requestarr's profiles there: {(await RequestarrProfilesAsync(LidarrAsync)).Count}; /upgrade again -> \"{top.Content}\"");
            rests.Should().Be("Lossless");
            (await RequestarrProfilesAsync(LidarrAsync)).Should().BeEmpty();
            IsToldItsIn("music upgrade", "**Portishead** is now FLAC.");
        }

        private void IsToldItsIn(string part, string said)
        {
            Log($"[{part}] the member told \"{Flat(LastMessageIn(Alice))}\"");
            LastMessageIn(Alice).Should().EndWith("The upgrade is in: " + said);
        }

        // The check that ends upgrades, this many days after they started.
        private async Task CheckAsync(int days = 0)
        {
            var upgrades = (TitleUpgradeService)Mocker.Resolve<ITitleUpgradeService>();
            upgrades.Clock = () => DateTime.UtcNow.AddDays(days).AddMinutes(2);
            await upgrades.CheckAsync();
            upgrades.Clock = () => DateTime.UtcNow;
        }

        private async Task RestsOnAsync(string part, int movieId, string profile, string because)
        {
            var name = (string)(await MovieProfileAsync(movieId))["name"];
            var left = (await RequestarrProfilesAsync(RadarrAsync)).Where(RequestarrProfiles.IsTemporary).ToList();
            Log($"[{part}] Radarr, read back: the movie rests on \"{name}\" ({because}); temporary profiles left: {left.Count}");
            name.Should().Be(profile, because);
            left.Should().BeEmpty();
        }

        private Task<JObject> MovieProfileAsync(int movieId) => ProfileOfAsync(RadarrAsync, $"movie/{movieId}");

        private static async Task<JObject> ProfileOfAsync(Func<HttpMethod, string, JToken, Task<JToken>> app, string item) =>
            (JObject)await app(HttpMethod.Get, $"qualityprofile/{(int)(await app(HttpMethod.Get, item, null))["qualityProfileId"]}", null);

        private static async Task<List<string>> RequestarrProfilesAsync(Func<HttpMethod, string, JToken, Task<JToken>> app) =>
            (await ProfilesAsync(app)).Keys.Where(RequestarrProfiles.IsRequestarrs).ToList();

        private static IEnumerable<JObject> AllowedIn(JObject profile) => profile["items"].Children<JObject>().Where(i => (bool)i["allowed"]).SelectMany(Qualities);

        private static string DescribeProfile(JObject profile) =>
            $"\"{profile["name"]}\" (upgrades {((bool)profile["upgradeAllowed"] ? "on" : "off")}, allows {string.Join(", ", AllowedIn(profile).Select(q => q["name"]))})";

        private FakeInteraction Mine(FakeInteraction interaction) => interaction.By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice));

        // /replace with the title only, each menu on the card picked by its placeholder, then Replace: what the member's
        // channel shows.
        private async Task<string> ReplaceAsync(BackendInstance instance, int itemId, params (string Menu, string Value)[] picks)
        {
            var card = (await Harness.SendAsync(Mine(FakeInteraction.SlashCommand(ReplaceRoutes.Command).WithOption(LibraryTitleOption.Name, $"{instance.Id}:{itemId}")))).LastReply;

            foreach (var (menu, value) in picks)
            {
                var select = new[] { card.SelectMenu }.Concat(card.MoreMenus).Single(m => m.Placeholder == menu);
                card = (await Harness.SendAsync(Mine(FakeInteraction.SelectMenu(select.CustomId, value)))).LastReply;
            }

            await Harness.SendAsync(Mine(FakeInteraction.Button(card.Buttons[0].CustomId)));
            return LastMessageIn(Alice);
        }

        private async Task<InteractionReply> UpgradeCardAsync(BackendInstance instance, int itemId) =>
            (await Harness.SendAsync(Mine(FakeInteraction.SlashCommand(UpgradeRoutes.Command).WithOption(LibraryTitleOption.Name, $"{instance.Id}:{itemId}")))).LastReply;

        private async Task<string> PressAsync(InteractionReply card) => (await Harness.SendAsync(Mine(FakeInteraction.Button(card.Buttons[0].CustomId)))).LastReply.Content;

        // A card as the member reads it: its text, then each menu's choices with the picked one starred.
        private static string Describe(InteractionReply card) =>
            $"\"{Flat(card.Content)}\" " + string.Join(" | ", new[] { card.SelectMenu }.Concat(card.MoreMenus ?? new List<InteractionSelectMenu>()).Where(m => m != null)
                .Select(m => $"{m.Placeholder}: {string.Join(", ", m.Options.Select(o => o.Default ? $"*{o.Label}*" : o.Label))}"));

        private async Task<int> AddMovieAsync(int tmdbId = Heat)
        {
            var profiles = await ProfilesAsync(RadarrAsync);
            var movie = (JObject)await RadarrAsync(HttpMethod.Get, $"movie/lookup/tmdb?tmdbId={tmdbId}");
            movie["qualityProfileId"] = profiles["HD-1080p"];
            movie["rootFolderPath"] = "/data/movies";
            movie["monitored"] = true;
            movie["addOptions"] = new JObject { ["searchForMovie"] = false };
            return (int)(await RadarrAsync(HttpMethod.Post, "movie", movie))["id"];
        }

        // A copy of HD-1080p whose cutoff is the quality (or group) named by the test, allowed.
        private async Task<int> AddProfileAsync(string name, Func<JObject, bool> isCutoff)
        {
            var profile = (await RadarrAsync(HttpMethod.Get, "qualityprofile")).Children<JObject>().Single(p => (string)p["name"] == "HD-1080p");
            var cutoff = profile["items"].Children<JObject>().First(isCutoff);
            cutoff["allowed"] = true;
            profile.Remove("id");
            profile["name"] = name;
            profile["cutoff"] = cutoff["quality"] is JObject single ? single["id"] : cutoff["id"];
            return (int)(await RadarrAsync(HttpMethod.Post, "qualityprofile", profile))["id"];
        }

        private async Task AllowInAnyAsync(string quality, bool allowed)
        {
            var any = (await RadarrAsync(HttpMethod.Get, "qualityprofile")).Children<JObject>().Single(p => (string)p["name"] == "Any");
            any["items"].Children<JObject>().Single(i => Qualities(i).Any(q => (string)q["name"] == quality))["allowed"] = allowed;
            await RadarrAsync(HttpMethod.Put, $"qualityprofile/{(int)any["id"]}", any);
        }

        private static bool IsWeb1080(JObject item) => Qualities(item).Any(q => (int?)q["resolution"] == 1080 && ((string)q["source"])?.StartsWith("web") == true);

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

        // The movies, the artist, their files and the profiles the check made gone from the test apps.
        private async Task CleanUpAsync()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.RadarrKey) || string.IsNullOrWhiteSpace(LiveDev.LidarrKey))
            {
                return;
            }

            foreach (var movie in (await RadarrAsync(HttpMethod.Get, "movie")).Children<JObject>().Where(m => (int)m["tmdbId"] is Heat or Alien))
            {
                await RadarrAsync(HttpMethod.Delete, $"movie/{(int)movie["id"]}?deleteFiles=true");
                Log($"[cleanup] {movie["title"]} removed from the test Radarr");
            }

            await RemoveProfilesAsync(RadarrAsync);
            await AllowInAnyAsync(BrDisk, true);

            for (var second = 0; second < WaitSeconds && await RefreshingAsync(); second++)
            {
                await Task.Delay(TimeSpan.FromSeconds(1));
            }

            foreach (var artist in (await LidarrAsync(HttpMethod.Get, "artist")).Children<JObject>().Where(a => (string)a["foreignArtistId"] == Portishead))
            {
                await LidarrAsync(HttpMethod.Delete, $"artist/{(int)artist["id"]}?deleteFiles=true");
                Log($"[cleanup] {artist["artistName"]} removed from the test Lidarr");
            }

            await RemoveProfilesAsync(LidarrAsync);
        }

        private static async Task RemoveProfilesAsync(Func<HttpMethod, string, JToken, Task<JToken>> app)
        {
            foreach (var (name, id) in (await ProfilesAsync(app)).Where(p => p.Key is WebProfile or DiscProfile || RequestarrProfiles.IsRequestarrs(p.Key)))
            {
                await app(HttpMethod.Delete, $"qualityprofile/{id}", null);
                Log($"[cleanup] the profile \"{name}\" removed");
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
