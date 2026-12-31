using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Upgrades;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Upgrades
{
    // What an upgrade does in the app, over the fake Radarr: the temporary profile it makes, where the title rests once the
    // better copy is in, and going back when none comes. The owner's own profiles are never changed.
    [TestFixture]
    public class TitleUpgradeFixture : RequestMessageScenario
    {
        private const int MovieId = 502;
        private const int OtherMovieId = 503;

        // The owner's profiles.
        private const int WebOnly = 11;
        private const int Everything = 12;
        private const int RemuxOnly = 13;
        private const int Bluray = 14;

        // Qualities, and Radarr's group of the two web ones.
        private const int Web720 = 5;
        private const int Hdtv1080 = 9;
        private const int WebRip1080 = 15;
        private const int WebDl1080 = 3;
        private const int WebGroup = 1003;
        private const int Bluray1080 = 7;
        private const int Remux1080 = 30;
        private const int RawHd = 10;

        private const string Temporary = "Requestarr upgrade: 1080p Remux";

        private static readonly (int Id, string Name, int Resolution, string Source, string Modifier)[] Qualities =
        {
            (0, "Unknown", 0, "unknown", "none"),
            (Web720, "WEBDL-720p", 720, "webdl", "none"),
            (Hdtv1080, "HDTV-1080p", 1080, "tv", "none"),
            (WebRip1080, "WEBRip-1080p", 1080, "webrip", "none"),
            (WebDl1080, "WEBDL-1080p", 1080, "webdl", "none"),
            (Bluray1080, "Bluray-1080p", 1080, "bluray", "none"),
            (RawHd, "Raw-HD", 1080, "tv", "rawhd"),
            (Remux1080, "Remux-1080p", 1080, "bluray", "remux")
        };

        private TitleUpgradeService Upgrades => (TitleUpgradeService)Mocker.Resolve<ITitleUpgradeService>();

        private string MovieProfile => (string)Radarr.ProfileDetails.Single(p => (int)p["id"] == Radarr.ProfileOf[MovieId])["name"];

        [SetUp]
        public void DuneOnWebOnly()
        {
            InLibrary(Dune, MovieId, WebOnly);
            Radarr.ProfileDetails.Add(Profile(WebOnly, "Web", WebGroup, WebRip1080, WebDl1080));
            Radarr.ProfileDetails.Add(Profile(RemuxOnly, "Remux", Remux1080, Remux1080));
        }

        private void InLibrary(int tmdbId, int movieId, int profile)
        {
            var movie = Radarr.Catalog.Single(c => c.TmdbId == tmdbId);
            movie.LibraryId = movieId;
            movie.HasFile = true;
            Radarr.ProfileOf[movieId] = profile;
            Has(movieId, movieId, WebDl1080);
        }

        private void Has(int movieId, int fileId, int quality) => Radarr.FilesOf[movieId] = new List<LibraryFile> { new(fileId, Quality(quality)) };

        private static JObject Quality(int id)
        {
            var (_, name, resolution, source, modifier) = Qualities.Single(q => q.Id == id);
            return JObject.FromObject(new { id, name, resolution, source, modifier });
        }

        // As Radarr sends a profile: every quality in its order, the web ones in a group.
        private static JObject Profile(int id, string name, int cutoff, params int[] allowed)
        {
            JObject Item(int quality) => JObject.FromObject(new { quality = Quality(quality), items = Array.Empty<object>(), allowed = allowed.Contains(quality) });
            var web = JObject.FromObject(new { id = WebGroup, name = "WEB 1080p", allowed = allowed.Contains(WebDl1080), items = new[] { Item(WebRip1080), Item(WebDl1080) } });
            var items = Qualities.Where(q => q.Id != WebRip1080).Select(q => q.Id == WebDl1080 ? web : Item(q.Id));

            return JObject.FromObject(new { id, name, cutoff, upgradeAllowed = false, items = new JArray(items), language = new { id = 1, name = "English" }, formatItems = new[] { new { format = 4, score = 50 } } });
        }

        // The movie's card, confirmed: 1080p Remux, the best there.
        private async Task Upgrade(int movieId = MovieId)
        {
            FakeInteraction Mine(FakeInteraction interaction) => interaction.By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice));
            var card = (await Harness.SendAsync(Mine(FakeInteraction.SlashCommand(UpgradeRoutes.Command).WithOption("title", $"{Instance("Radarr").Id}:{movieId}")))).LastReply;

            (await Harness.SendAsync(Mine(FakeInteraction.Button(card.Buttons[0].CustomId)))).LastReply.Content.Should().Contain("to 1080p Remux");
        }

        // The check, this many days after the upgrades started (a few minutes, when not said).
        private Task Check(int days = 0)
        {
            Upgrades.Clock = () => DateTime.UtcNow.AddDays(days).AddMinutes(5);
            return Upgrades.CheckAsync();
        }

        private static IEnumerable<int> Allowed(JObject profile) => profile["items"]
            .SelectMany(i => i["quality"] is JObject ? new[] { i } : i["items"].ToArray()).Where(i => (bool)i["allowed"]).Select(i => (int)i["quality"]["id"]);

        [Test]
        public async Task the_temporary_profile_allows_the_choice_and_what_is_below_it_at_that_resolution()
        {
            await Upgrade();

            var made = Radarr.ProfilesMade.Single();
            ((string)made["name"]).Should().Be(Temporary);
            ((bool)made["upgradeAllowed"]).Should().BeTrue();
            ((int)made["cutoff"]).Should().Be(Remux1080);
            Allowed(made).Should().Equal(new[] { Hdtv1080, WebRip1080, WebDl1080, Bluray1080, Remux1080 }, "not 720p, and not Raw-HD, which nobody picked");
            ((int)made["formatItems"][0]["score"]).Should().Be(50, "the chosen profile's custom formats count here too");
            MovieProfile.Should().Be(Temporary);
            Radarr.Searches.Should().Equal(MovieId);
        }

        [Test]
        public async Task a_title_goes_back_to_its_own_profile_when_that_includes_the_new_quality()
        {
            Radarr.ProfileDetails.Add(Profile(Everything, "Everything", Web720, Web720, WebDl1080, Bluray1080, Remux1080));
            Radarr.ProfileOf[MovieId] = Everything;
            await Upgrade();

            await Check();
            MovieProfile.Should().Be(Temporary, "nothing came yet");

            Has(MovieId, 900, Remux1080);
            await Check();

            MovieProfile.Should().Be("Everything");
            Radarr.ProfilesRemoved.Should().HaveCount(1, "no title is on the temporary profile any more");
            Radarr.Profiles.Select(p => p.Name).Should().NotContain(Temporary);
        }

        [Test]
        public async Task otherwise_it_goes_to_a_profile_there_that_includes_it()
        {
            await Upgrade();
            Has(MovieId, 900, Remux1080);

            await Check();

            MovieProfile.Should().Be("Remux");
        }

        [Test]
        public async Task whoever_asked_is_told_once_when_the_better_copy_is_in()
        {
            await Upgrade();
            Has(MovieId, 900, Bluray1080);
            var before = ChannelFor(Alice).Messages.Count;

            await Check();
            await Check();

            Latest(Alice).Content.Should().Be($"<@{Alice}> The upgrade is in: **Dune (2021)** is now 1080p Blu-ray.");
            ChannelFor(Alice).Messages.Count.Should().Be(before + 1);
        }

        [Test]
        public async Task whoever_follows_the_title_from_the_feed_is_told_too_and_whoever_asked_only_once()
        {
            var request = RequestStore.Insert(new Request { Title = "Dune", Year = 2021, TmdbId = Dune, ContentType = ContentType.Movie, Status = RequestStatus.Available, BackendId = Instance("Radarr").Id, ExternalItemId = MovieId });
            var followers = Mocker.Resolve<IRequestSubscriberRepository>();
            followers.Insert(new RequestSubscriber { RequestId = request.Id, UserId = UserFor(Alice).Id, FromFeed = true });
            followers.Insert(new RequestSubscriber { RequestId = request.Id, UserId = UserFor(Bob).Id, FromFeed = true });
            await Upgrade();
            Has(MovieId, 900, Bluray1080);
            var (alices, bobs) = (ChannelFor(Alice).Messages.Count, ChannelFor(Bob).Messages.Count);

            await Check();
            await Check();

            ChannelFor(Alice).Messages.Count.Should().Be(alices + 1);
            ChannelFor(Bob).Messages.Count.Should().Be(bobs + 1);
            Latest(Bob).Content.Should().Be($"<@{Bob}> The upgrade is in: **Dune (2021)** is now 1080p Blu-ray.");
        }

        [Test]
        public async Task an_episode_is_named_by_its_number()
        {
            await Upgrade();
            var upgrades = Mocker.Resolve<ITitleUpgradeRepository>();
            var upgrade = upgrades.All().Single();
            upgrade.ContentType = ContentType.Tv;
            upgrades.Update(upgrade);
            Has(MovieId, 900, Remux1080);
            Sonarr.Episodes[MovieId] = new List<EpisodeInfo> { new(1, 2, DateTime.UtcNow.AddDays(-1), true, true) { EpisodeFileId = 900 } };

            await Check(7);

            Latest(Alice).Content.Should().EndWith("The upgrade is in: **Dune S1E2** is now 1080p Remux.");
        }

        [TestCase("FLAC", "FLAC")]
        [TestCase("MP3-320", "MP3 320")]
        public void music_is_told_in_its_own_words(string quality, string said) =>
            QualityTiers.OfQuality(BackendImplementations.Lidarr, 0, JObject.FromObject(new { id = 1, name = quality })).Label.Should().Be(said);

        [Test]
        public async Task with_no_fitting_profile_it_rests_on_one_that_never_upgrades()
        {
            await Upgrade();
            Has(MovieId, 900, Bluray1080);

            await Check();

            MovieProfile.Should().Be("Requestarr: 1080p Blu-ray");
            var resting = Radarr.ProfilesMade[^1];
            ((bool)resting["upgradeAllowed"]).Should().BeFalse();
            Allowed(resting).Should().Equal(Hdtv1080, WebRip1080, WebDl1080, Bluray1080);

            await Check();
            Radarr.ProfilesRemoved.Should().Equal(new[] { (int)Radarr.ProfilesMade[0]["id"] }, "the one the title rests on stays");
        }

        [Test]
        public async Task a_worse_file_is_not_the_better_copy()
        {
            await Upgrade();
            Has(MovieId, 900, Hdtv1080);

            await Check();

            MovieProfile.Should().Be(Temporary);
        }

        [Test]
        public async Task when_nothing_comes_in_time_it_goes_back_and_everyone_is_told()
        {
            await Upgrade();

            await Check(6);
            MovieProfile.Should().Be(Temporary);

            await Check(7);

            MovieProfile.Should().Be("Web");
            Radarr.ProfilesRemoved.Should().HaveCount(1);
            Latest(Alice).Content.Should().Contain("No better copy of Dune (2021) turned up in 7 days. You still have 1080p WEB-DL.");
            AdminFeed.Messages.Should().ContainSingle().Which.Content.Should().Be("**alice** asked to upgrade **Dune (2021)**\nWhy: has 1080p WEB-DL, wants 1080p Remux\nResult: nothing better turned up in 7 days");
            Admins.Messages.Should().NotContain(m => m.Content != null && m.Content.Contains("Dune"), "it isn't in both");
        }

        [Test]
        public async Task the_connection_says_how_long_to_wait()
        {
            var instance = Instance("Radarr");
            instance.Config.UpgradeGiveUpDays = 2;
            Mocker.Resolve<IBackendRepository>().Update(instance);
            await Upgrade();

            await Check(2);

            MovieProfile.Should().Be("Web");
        }

        [Test]
        public async Task two_titles_share_the_temporary_profile_until_both_are_done()
        {
            InLibrary(693134, OtherMovieId, WebOnly);
            await Upgrade();
            await Upgrade(OtherMovieId);
            Radarr.ProfilesMade.Should().HaveCount(1);

            Has(MovieId, 900, Remux1080);
            await Check();
            Radarr.ProfilesRemoved.Should().BeEmpty();

            Has(OtherMovieId, 901, Remux1080);
            await Check();
            Radarr.ProfilesRemoved.Should().HaveCount(1);
        }

        [Test]
        public async Task a_title_the_owner_moved_meanwhile_is_left_alone()
        {
            await Upgrade();
            Radarr.ProfileOf[MovieId] = RemuxOnly;

            await Check(8);

            MovieProfile.Should().Be("Remux");
            Mocker.Resolve<ITitleUpgradeRepository>().All().Single().Status.Should().Be(TitleUpgradeStatus.Ended);
        }

        [Test]
        public async Task a_temporary_profile_renamed_in_the_app_is_the_owners()
        {
            await Upgrade();
            var id = (int)Radarr.ProfilesMade.Single()["id"];
            Radarr.ProfileDetails.Single(p => (int)p["id"] == id)["name"] = "Mine now";
            Radarr.Profiles.RemoveAll(p => p.Id == id);
            Radarr.Profiles.Add(new NamedItem(id, "Mine now"));
            Radarr.ProfileOf[MovieId] = WebOnly;

            await Check();

            Radarr.ProfilesRemoved.Should().BeEmpty();
        }

        [Test]
        public async Task when_the_search_cannot_start_the_title_goes_back()
        {
            Radarr.FailSearches = true;
            var start = new UpgradeStart(Instance("Radarr"), MovieId, "Dune (2021)", 1, RemuxOnly, "1080p WEB-DL", "1080p Remux");

            await Upgrades.Invoking(u => u.StartAsync(start)).Should().ThrowAsync<BackendException>();

            MovieProfile.Should().Be("Web");
            Mocker.Resolve<ITitleUpgradeRepository>().All().Should().BeEmpty();
        }

        [Test]
        public async Task asking_again_keeps_the_first_profile_to_go_back_to()
        {
            await Upgrade();
            await Upgrade();

            Mocker.Resolve<ITitleUpgradeRepository>().Running().Single().OriginalProfileId.Should().Be(WebOnly);
        }

        [Test]
        public async Task the_connection_lists_the_profiles_requestarr_made()
        {
            await Upgrade();

            (await Upgrades.ProfilesAsync(Instance("Radarr").Id)).Should().Equal(new UpgradeProfileUse(Temporary, 1));
        }

        [Test]
        public async Task deleting_the_connection_puts_its_titles_back()
        {
            await Upgrade();

            await Upgrades.EndAllAsync(Instance("Radarr"));

            MovieProfile.Should().Be("Web");
            Radarr.ProfilesRemoved.Should().HaveCount(1);
        }

        [Test]
        public async Task deleting_the_connection_leaves_a_title_the_owner_moved()
        {
            await Upgrade();
            Radarr.ProfileOf[MovieId] = RemuxOnly;

            (await Upgrades.EndAllAsync(Instance("Radarr"))).Should().BeEmpty();

            MovieProfile.Should().Be("Remux");
        }

        [Test]
        public async Task asking_again_after_a_better_copy_came_does_not_go_back_to_a_profile_without_it()
        {
            Radarr.ProfileDetails.Add(Profile(Bluray, "Blu-ray", Bluray1080, WebDl1080, Bluray1080));
            await Upgrade();
            Has(MovieId, 900, Bluray1080);

            await Upgrade();
            await Check(7);

            MovieProfile.Should().Be("Blu-ray");
            Latest(Alice).Content.Should().Contain("You still have 1080p Blu-ray.");
        }

        [Test]
        public async Task a_title_found_on_a_temporary_profile_never_goes_back_to_it()
        {
            await Upgrade();
            Mocker.Resolve<ITitleUpgradeRepository>().Purge();

            await Upgrade();
            await Check(7);

            Radarr.ProfileOf[MovieId].Should().Be(WebOnly, "it includes the file the title has");
        }

        [Test]
        public async Task an_upgrade_the_title_caught_up_with_is_not_started()
        {
            Has(MovieId, 900, Remux1080);

            var started = await Upgrades.StartAsync(new UpgradeStart(Instance("Radarr"), MovieId, "Dune (2021)", 1, RemuxOnly, "1080p WEB-DL", "1080p Remux"));

            started.Should().Be(UpgradeStarted.AlreadyThere);
            MovieProfile.Should().Be("Web");
            Radarr.ProfilesMade.Should().BeEmpty();
        }

        [Test]
        public async Task a_show_that_had_no_files_waits_for_the_limit()
        {
            await Upgrade();
            var upgrades = Mocker.Resolve<ITitleUpgradeRepository>();
            var upgrade = upgrades.All().Single();
            upgrade.ContentType = ContentType.Tv;
            upgrade.OldFiles.Clear();
            upgrades.Update(upgrade);
            Has(MovieId, 900, Remux1080);

            await Check();
            MovieProfile.Should().Be(Temporary, "more episodes may be on their way");

            await Check(7);
            MovieProfile.Should().Be("Remux");
        }

        [Test]
        public void a_group_with_other_resolutions_in_it_is_split()
        {
            var basis = Profile(1, "Mixed", Remux1080, Remux1080);
            var group = JObject.FromObject(new { id = 1010, name = "Web", allowed = true, items = new[] { new { quality = Quality(Web720), allowed = true }, new { quality = Quality(WebDl1080), allowed = true } } });
            basis["items"] = new JArray(group, JObject.FromObject(new { quality = Quality(Remux1080), allowed = true }));

            var made = RequestarrProfiles.UpTo(BackendImplementations.Radarr, basis, "x", Quality(Remux1080), upgrades: true);

            Allowed(made).Should().Equal(WebDl1080, Remux1080);
        }
    }
}
