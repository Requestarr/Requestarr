using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Music;
using Requestarr.Core.Provisioning;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.Requests
{
    // Live: music requests through the real handlers into the dev stack's TEST Lidarr (in the automated run, its lane's
    // own), read back from Lidarr itself. Portishead is small: three studio albums and a live one. Every check starts and
    // ends with the artist gone from the test Lidarr, and any metadata profile it added removed. Never runs in CI
    // (ManualTest).
    //   set -a; . docker/secrets.env; set +a
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveMusicFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LiveMusicFixture : FeedScenario
    {
        private const string Portishead = "8f6bd1e4-fbe1-4f50-aa9b-94c450ec0f11";

        // A second artist, kept in the library while Portishead is deleted: an app that answers with no titles closes nothing.
        private const string MassiveAttack = "10adbe5e-a2c0-4bf3-8249-2b4cbf6e6ca8";
        private const string Dummy = "Dummy";
        private const string LiveAlbum = "Live in Paris";

        // Lidarr reads a new artist's albums in the background: how long to wait for them, a second at a time.
        private const int AlbumWaitSeconds = 120;

        // How long a delete waits for Lidarr to finish refreshing an artist: a minute.
        private const int RefreshTries = 120;
        private const int RefreshWaitMilliseconds = 500;

        private static string LidarrUrl => LiveDev.LidarrUrl;
        private static string LidarrKey => LiveDev.LidarrKey;

        protected override void UseBackends()
        {
            if (string.IsNullOrWhiteSpace(LidarrKey))
            {
                Assert.Ignore("LIDARR_TEST_API_KEY not set");
            }

            UseRealHttp();
            Mocker.SetConstant<ILidarrApi>(Mocker.Resolve<LidarrApi>());
            Mocker.SetConstant<IBackendService>(Mocker.Resolve<BackendService>());
            Mocker.Resolve<IBackendService>().SyncFromProvisioning(new BackendsProvisioning
            {
                Lidarr = new List<BackendInstanceProvisioning>
                {
                    new() { Name = "Lidarr (test)", Url = LidarrUrl, ApiKey = LidarrKey, DefaultAccess = "auto", QualityProfile = "Standard", RootFolder = "/data/music", MetadataProfile = "Standard" }
                }
            });
            Mocker.Resolve<IBackendService>().CheckAllAsync().GetAwaiter().GetResult();
        }

        [SetUp]
        public Task StartClean() => CleanLidarrAsync();

        [TearDown]
        public Task CleanUp() => CleanLidarrAsync();

        [Test]
        public async Task all_albums_goes_in_monitored_with_new_releases()
        {
            await AskAllAlbumsAsync(Alice);

            var artist = await ArtistAsync();
            var albums = await AlbumsAsync((int)artist["id"], a => a.Any(x => (string)x["title"] == Dummy));
            Log($"[all] request #{LastRequest.Id} {LastRequest.Status}; Lidarr, read back: monitored={artist["monitored"]} new albums={artist["monitorNewItems"]}; albums {Describe(albums)}");

            LastRequest.Status.Should().Be(RequestStatus.Approved);
            ((bool)artist["monitored"]).Should().BeTrue();
            ((string)artist["monitorNewItems"]).Should().Be("all");
            albums.Where(a => (string)a["albumType"] == "Album").Should().OnlyContain(a => (bool)a["monitored"]);
        }

        [Test]
        public async Task chosen_albums_monitor_only_those()
        {
            var request = await AskForAsync(Alice, ("Studio", Dummy));
            var artist = await ArtistAsync();
            var albums = await AlbumsAsync((int)artist["id"], a => a.Any(x => (bool)x["monitored"]));
            Log($"[albums] request #{request.Id} {request.Status}; Lidarr, read back: new albums={artist["monitorNewItems"]}; albums {Describe(albums)}");

            request.Status.Should().Be(RequestStatus.Approved);
            ((string)artist["monitorNewItems"]).Should().Be("none");
            albums.Where(a => (bool)a["monitored"]).Select(a => (string)a["title"]).Should().Equal(Dummy);
        }

        // A live album waits for an admin even with automatic access; approved, only it is monitored, and the artist's
        // metadata profile is a copy of the default with live albums added.
        [Test]
        public async Task a_live_album_is_approved_and_only_it_is_monitored()
        {
            var request = await AskForAsync(Alice, ("Live", LiveAlbum));
            Log($"[approved] before: request #{request.Id} {request.Status}; member told \"{Flat(LastMessageIn(Alice))}\"");
            request.Status.Should().Be(RequestStatus.Pending);

            await AdminButton($"{RequestRoutes.Approve}:{request.Id}");

            var artist = await ArtistAsync();
            var albums = await AlbumsAsync((int)artist["id"], a => a.Any(x => (string)x["title"] == LiveAlbum && (bool)x["monitored"]));
            var profile = (await GetAsync("metadataprofile")).Children<JObject>().Single(p => (int)p["id"] == (int)artist["metadataProfileId"]);
            Log($"[approved] after: request #{request.Id} {Reload(request.Id).Status}; Lidarr, read back: metadata profile \"{profile["name"]}\"; albums {Describe(albums)}");

            Reload(request.Id).Status.Should().Be(RequestStatus.Approved);
            ((string)profile["name"]).Should().Contain("live");
            albums.Where(a => (bool)a["monitored"]).Select(a => (string)a["title"]).Should().Equal(LiveAlbum);
        }

        [Test]
        public async Task a_denied_live_album_tells_the_member_and_adds_nothing()
        {
            var request = await AskForAsync(Alice, ("Live", LiveAlbum));

            await AdminModal($"req-deny-reason:{request.Id}", RequestRoutes.ReasonField, "live albums aren't kept here");

            var artist = await FindArtistAsync();
            Log($"[denied] request #{request.Id} {Reload(request.Id).Status}; member told \"{Flat(LastMessageIn(Alice))}\"; Lidarr, read back: {(artist == null ? "no artist" : "artist added")}");
            Reload(request.Id).Status.Should().Be(RequestStatus.Denied);
            LastMessageIn(Alice).Should().Contain("live albums aren't kept here");
            artist.Should().BeNull();
        }

        [Test]
        public async Task a_second_member_follows_the_artist()
        {
            await AskAllAlbumsAsync(Alice);
            var request = LastRequest;

            var card = await AskArtist(Bob);
            var follow = await ClickOn(Bob, card, Message(Bob, card).Buttons.Single(b => b.Label == DiscordText.FollowLabel).CustomId);
            var followers = Mocker.Resolve<IRequestSubscriberRepository>().ForRequest(request.Id).Select(s => s.UserId).ToList();
            Log($"[follower] bob on request #{request.Id}: \"{Flat(follow.LastReply.Content)}\"; followers, read back: {string.Join(", ", followers)}; requests for the artist: {RequestStore.All().Count(r => r.MusicBrainzId == Portishead)}");

            followers.Should().ContainSingle();
            RequestStore.All().Count(r => r.MusicBrainzId == Portishead).Should().Be(1);
        }

        // An admin's forced removal of one album: Lidarr unmonitors it, and the artist and its other albums stay.
        [Test]
        public async Task removing_one_album_leaves_the_artist()
        {
            var artistId = await AllAlbumsByAliceAsync();
            await AlbumsAsync(artistId, a => a.Any(x => (string)x["title"] == Dummy));

            var removals = Mocker.Resolve<IRemovalService>();
            var target = (await removals.TargetAsync(LidarrInstance.Id, artistId)).Value;
            var dummy = target.Title.AlbumNames.Single(n => n.Value.StartsWith(Dummy)).Key;
            var result = await removals.StartByAdminAsync(Actor.System, "admin", null, LidarrInstance.Id, artistId, new[] { dummy }, true);

            var albums = await AlbumsAsync(artistId, _ => true);
            Log($"[album removed] \"{Flat(result.Message)}\"; Lidarr, read back: artist {((await FindArtistAsync()) == null ? "gone" : "still there")}; albums {Describe(albums)}; request #{LastRequest.Id} {Reload(LastRequest.Id).Status}");

            result.Success.Should().BeTrue(result.Message);
            (await FindArtistAsync()).Should().NotBeNull();
            albums.Single(a => (string)a["title"] == Dummy)["monitored"].Value<bool>().Should().BeFalse();
            albums.Where(a => (string)a["albumType"] == "Album" && (string)a["title"] != Dummy).Should().OnlyContain(a => (bool)a["monitored"]);
            Reload(LastRequest.Id).IsActive.Should().BeTrue();
        }

        // The artist deleted from Lidarr by hand: the availability check ends the request as removed.
        [Test]
        public async Task an_artist_deleted_in_lidarr_closes_its_request()
        {
            var other = await Ask(Bob, "music", $"lidarr:{MassiveAttack}");
            await ClickOn(Bob, other, Message(Bob, other).Buttons.Single(b => b.Label == MusicText.AllAlbums).CustomId);
            await AskAllAlbumsAsync(Alice);
            var request = LastRequest;

            // Only a request that came in is closed when its title leaves the library. The test Lidarr downloads nothing,
            // so the request is stored as available, as the deleted movie check does.
            request.Status = RequestStatus.Available;
            RequestStore.Update(request);
            await DeleteArtistsAsync(Portishead);
            await Availability.CheckAllAsync();

            Log($"[artist gone] request #{request.Id}, read back: {Reload(request.Id).Status}; member told \"{Flat(LastMessageIn(Alice))}\"");
            Reload(request.Id).Status.Should().Be(RequestStatus.Removed);
        }

        // Bob picks a higher quality on Alice's artist: Lidarr's artist takes the profile and is searched, with no approval.
        [Test]
        public async Task a_higher_quality_from_a_second_member_switches_the_artist()
        {
            var artistId = await AllAlbumsByAliceAsync();
            var profiles = await ProfilesAsync();
            var since = DateTime.UtcNow;

            var (message, card) = await PickQualityAsync(Bob, profiles["Lossless"]);
            Log($"[higher] bob's card: \"{Flat(card.Content)}\"");
            await ClickOn(Bob, message, card.Buttons.Single(b => b.Label == MusicText.SwitchQualityLabel).CustomId);

            var artist = await ArtistAsync();
            var searched = await SearchedSinceAsync(artistId, since);
            Log($"[higher] Lidarr, read back: quality profile {Name(profiles, (int)artist["qualityProfileId"])}; artist searched since: {searched}; alice told \"{Flat(LastMessageIn(Alice))}\"");

            ((int)artist["qualityProfileId"]).Should().Be(profiles["Lossless"]);
            searched.Should().BeTrue();
        }

        // Bob picks a lower quality: the card warns what it costs, the ask waits, and approved, Lidarr's artist takes it.
        [Test]
        public async Task a_lower_quality_warns_and_goes_in_when_approved()
        {
            var artistId = await AllAlbumsByAliceAsync();
            var profiles = await ProfilesAsync();
            await Mocker.Resolve<IQualitySwitchService>().AdminSwitchAsync(LastRequest.Id, profiles["Lossless"], Actor.System, "admin");

            var (message, card) = await PickQualityAsync(Bob, profiles["Standard"]);
            Log($"[lower] bob's card: \"{Flat(card.Content)}\"");
            card.Content.Should().ContainAll(MusicText.LowerQualityWarnings("Standard"));

            await ClickOn(Bob, message, card.Buttons.Single(b => b.Label == MusicText.AskQualityLabel).CustomId);
            var ask = Mocker.Resolve<IQualitySwitchRepository>().Pending().Single();
            var before = (int)(await ArtistAsync())["qualityProfileId"];
            var since = DateTime.UtcNow;

            await AdminButton($"{MusicRoutes.ApproveQuality}:{ask.Id}");

            var after = (int)(await ArtistAsync())["qualityProfileId"];
            var searched = await SearchedSinceAsync(artistId, since);
            Log($"[lower] admin card: \"{Flat(LastAdminMessage.Content)}\"; Lidarr, read back: before approval {Name(profiles, before)}, after {Name(profiles, after)}; searched: {searched}; bob told \"{Flat(LastMessageIn(Bob))}\"");

            before.Should().Be(profiles["Lossless"], "nothing changes until an admin approves");
            after.Should().Be(profiles["Standard"]);
            searched.Should().BeTrue();
        }

        private BackendInstance LidarrInstance => Mocker.Resolve<IBackendService>().Default(ContentType.Music);

        private Task<ulong> AskArtist(ulong user) => Ask(user, "music", $"lidarr:{Portishead}");

        private async Task AskAllAlbumsAsync(ulong user)
        {
            var message = await AskArtist(user);
            await ClickOn(user, message, Message(user, message).Buttons.Single(b => b.Label == MusicText.AllAlbums).CustomId);
        }

        private async Task<int> AllAlbumsByAliceAsync()
        {
            await AskAllAlbumsAsync(Alice);
            return (int)(await ArtistAsync())["id"];
        }

        // Choose albums: each pick is a kind whose label holds the word, then an album title; Continue, then Request.
        private async Task<Request> AskForAsync(ulong user, params (string Kind, string Album)[] picks)
        {
            var message = await AskArtist(user);
            var picker = (await ClickOn(user, message, Message(user, message).Buttons.Single(b => b.Label == MusicText.ChooseAlbumsLabel).CustomId)).LastReply;

            foreach (var (kind, album) in picks)
            {
                var kindValue = picker.SelectMenu.Options.First(o => o.Label.Contains(kind, StringComparison.OrdinalIgnoreCase)).Value;
                picker = (await ChooseOn(user, message, picker.SelectMenu.CustomId, kindValue)).LastReply;
                var albums = picker.MoreMenus.Single();
                picker = (await ChooseOn(user, message, albums.CustomId, albums.Options.First(o => o.Label.StartsWith(album)).Value)).LastReply;
            }

            var confirm = (await ClickOn(user, message, picker.Buttons.Single(b => b.Label == DiscordText.ContinueLabel).CustomId)).LastReply;
            await ClickOn(user, message, confirm.Buttons.First().CustomId);
            return LastRequest;
        }

        private async Task<(ulong Message, InteractionReply Card)> PickQualityAsync(ulong user, int quality)
        {
            var message = await AskArtist(user);
            var card = (await ChooseOn(user, message, Message(user, message).SelectMenu.CustomId, quality.ToString())).LastReply;
            return (message, card);
        }

        private IHttpClient Http => Mocker.Resolve<IHttpClient>();

        private async Task<JArray> GetAsync(string resource)
        {
            var request = new HttpRequestBuilder($"{LidarrUrl}/api/v1/").Resource(resource).SetHeader("X-Api-Key", LidarrKey).Build();
            return JArray.Parse((await Http.GetAsync(request)).Content);
        }

        private async Task SendAsync(string resource, System.Net.Http.HttpMethod method)
        {
            var request = new HttpRequestBuilder($"{LidarrUrl}/api/v1/").Resource(resource).SetHeader("X-Api-Key", LidarrKey).Build();
            request.Method = method;
            await Http.ExecuteAsync(request);
        }

        private async Task<JObject> FindArtistAsync() =>
            (await GetAsync("artist")).Children<JObject>().FirstOrDefault(a => (string)a["foreignArtistId"] == Portishead);

        private async Task<JObject> ArtistAsync() => await FindArtistAsync() ?? throw new AssertionException("Portishead isn't in the test Lidarr");

        // The artist's albums once they satisfy the condition (Lidarr fills them in after adding or refreshing).
        private async Task<List<JObject>> AlbumsAsync(int artistId, Func<List<JObject>, bool> ready)
        {
            var albums = new List<JObject>();

            for (var second = 0; second < AlbumWaitSeconds; second++)
            {
                albums = (await GetAsync($"album?artistId={artistId}")).Children<JObject>().ToList();

                if (albums.Count > 0 && ready(albums))
                {
                    return albums;
                }

                await Task.Delay(TimeSpan.FromSeconds(1));
            }

            return albums;
        }

        private async Task<Dictionary<string, int>> ProfilesAsync() =>
            (await GetAsync("qualityprofile")).Children<JObject>().ToDictionary(p => (string)p["name"], p => (int)p["id"]);

        private async Task<bool> SearchedSinceAsync(int artistId, DateTime since) =>
            (await GetAsync("command")).Children<JObject>().Any(c =>
                (string)c["name"] == "ArtistSearch" && (int?)c["body"]?["artistId"] == artistId && (DateTime?)c["queued"] >= since.AddSeconds(-5));

        // The artists and their files gone from the test Lidarr, and any metadata profile a check added.
        private async Task CleanLidarrAsync()
        {
            if (string.IsNullOrWhiteSpace(LidarrKey))
            {
                return;
            }

            await DeleteArtistsAsync(Portishead, MassiveAttack);

            foreach (var profile in (await GetAsync("metadataprofile")).Children<JObject>().Where(p => ((string)p["name"]).StartsWith("Standard +")))
            {
                await SendAsync($"metadataprofile/{(int)profile["id"]}", System.Net.Http.HttpMethod.Delete);
                Log($"[cleanup] metadata profile \"{profile["name"]}\" removed");
            }
        }

        // As an admin deletes an artist in Lidarr by hand: with its files.
        // Lidarr finishes adding an artist in the background, in its RefreshArtist command; an artist deleted before that
        // ends comes back under a new id. A person deletes it long after, so a delete waits until no refresh is running.
        private async Task DeleteArtistsAsync(params string[] musicBrainzIds)
        {
            await RefreshesDoneAsync();

            foreach (var artist in (await GetAsync("artist")).Children<JObject>().Where(a => musicBrainzIds.Contains((string)a["foreignArtistId"])))
            {
                await SendAsync($"artist/{(int)artist["id"]}?deleteFiles=true", System.Net.Http.HttpMethod.Delete);
                Log($"[cleanup] {artist["artistName"]} removed from the test Lidarr");
            }
        }

        private async Task RefreshesDoneAsync()
        {
            for (var tries = 0; tries < RefreshTries; tries++)
            {
                var commands = (await GetAsync("command")).Children<JObject>();

                if (!commands.Any(c => (string)c["name"] == "RefreshArtist" && (string)c["status"] is "queued" or "started"))
                {
                    return;
                }

                await Task.Delay(RefreshWaitMilliseconds);
            }

            Assert.Fail("The test Lidarr was still refreshing an artist after a minute.");
        }

        private static string Describe(IEnumerable<JObject> albums) =>
            string.Join(", ", albums.Select(a => $"{a["title"]} ({a["albumType"]}{(((JArray)a["secondaryTypes"])?.Count > 0 ? "/" + string.Join("/", a["secondaryTypes"]) : string.Empty)})={((bool)a["monitored"] ? "monitored" : "unmonitored")}"));

        private static string Name(Dictionary<string, int> profiles, int id) => profiles.FirstOrDefault(p => p.Value == id).Key ?? id.ToString();

        private static string Flat(string text) => text?.Replace("\n", " | ");

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
