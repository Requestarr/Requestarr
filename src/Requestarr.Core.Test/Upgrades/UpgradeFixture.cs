using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Upgrades;

namespace Requestarr.Core.Test.Upgrades
{
    // /upgrade on a movie, over the fake Radarr and its profiles: a better copy in the same tier first, otherwise the next
    // tier up, each as the connection's Upgrades setting says (the defaults unless a test changes them).
    [TestFixture]
    public class UpgradeFixture : RequestMessageScenario
    {
        private const int MovieId = 502;
        private const int Sd = 1;
        private const int HdWeb = 2;
        private const int FullHdWeb = 3;
        private const int FullHdRemux = 4;
        private const int UhdRemux = 5;

        private BackendInstance RadarrInstance => Instance("Radarr");

        [SetUp]
        public void DuneOnAProfile()
        {
            var dune = Radarr.Catalog.Single(c => c.TmdbId == Dune);
            dune.LibraryId = MovieId;
            dune.HasFile = true;
            Radarr.ProfileDetails.AddRange(new[]
            {
                FakeArr.VideoProfile(Sd, "SD", 480, "dvd"),
                FakeArr.VideoProfile(HdWeb, "HD-720p", 720, "webdl"),
                FakeArr.VideoProfile(FullHdWeb, "HD-1080p", 1080, "webdl"),
                FakeArr.VideoProfile(FullHdRemux, "Remux-1080p", 1080, "bluray", "remux"),
                FakeArr.VideoProfile(UhdRemux, "Remux-2160p", 2160, "bluray", "remux")
            });
        }

        private Task<InteractionRun> Upgrade(int fromProfile)
        {
            Radarr.ProfileOf[MovieId] = fromProfile;
            return Harness.SendAsync(FakeInteraction.SlashCommand(UpgradeRoutes.Command).WithOption("type", "movie").WithOption("title", $"{RadarrInstance.Id}:{MovieId}")
                .By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)));
        }

        private void SetRule(string tier, UpgradeMode moveUp, bool within)
        {
            var instance = RadarrInstance;
            instance.Config.Upgrades = new List<UpgradeRule> { new() { Tier = tier, MoveUp = moveUp, Within = within } };
            Mocker.Resolve<IBackendRepository>().Update(instance);
        }

        [Test]
        public async Task a_better_copy_in_the_same_tier_comes_first_and_starts_at_once()
        {
            var run = await Upgrade(FullHdWeb);

            run.LastReply.Content.Should().Be("Upgrading Dune (2021) from 1080p WEB to 1080p Remux. It'll swap in when it's found.");
            Radarr.ProfileChanges.Should().Equal((MovieId, FullHdRemux));
            Radarr.Searches.Should().Equal(MovieId);
        }

        [Test]
        public async Task with_nothing_better_in_the_tier_it_moves_up_one()
        {
            var run = await Upgrade(HdWeb);

            run.LastReply.Content.Should().Be("Upgrading Dune (2021) from 720p WEB to 1080p Remux. It'll swap in when it's found.");
        }

        [Test]
        public async Task going_to_4K_waits_for_an_admin_who_approves_it()
        {
            var run = await Upgrade(FullHdRemux);

            run.LastReply.Content.Should().Be("Going to 4K needs an admin's OK. Asked. You'll hear back here.");
            Radarr.ProfileChanges.Should().BeEmpty();
            var card = Discord.Channels[AdminChannel].Messages[^1];
            card.Content.Should().Contain("Upgrade asked").And.Contain("1080p Remux → 2160p Remux");

            var press = await Harness.SendAsync(AsAdmin(FakeInteraction.Button(card.Buttons.First().CustomId)));

            press.LastReply.Content.Should().Be("Approved: Dune (2021) goes to 2160p Remux.");
            Radarr.ProfileChanges.Should().Equal((MovieId, UhdRemux));
            Latest(Alice).Content.Should().Contain("An admin approved it. Upgrading Dune (2021) from 1080p Remux to 2160p Remux.");
            Mocker.Resolve<IUpgradeAskRepository>().All().Single().Status.Should().Be(UpgradeAskStatus.Approved);
        }

        [Test]
        public async Task a_denied_ask_leaves_the_title_and_tells_the_member()
        {
            await Upgrade(FullHdRemux);
            var card = Discord.Channels[AdminChannel].Messages[^1];

            await Harness.SendAsync(AsAdmin(FakeInteraction.Button(card.Buttons.Last().CustomId)));

            Radarr.ProfileChanges.Should().BeEmpty();
            Latest(Alice).Content.Should().Contain("An admin said no to upgrading Dune (2021) to 2160p Remux.");
        }

        [Test]
        public async Task at_the_top_it_says_so()
        {
            (await Upgrade(UhdRemux)).LastReply.Content.Should().Be("Dune (2021) is already the best quality this server keeps.");
        }

        [Test]
        public async Task the_two_controls_are_independent()
        {
            SetRule(UpgradeTiers.Hd1080, UpgradeMode.Disabled, false);

            var within = await Upgrade(FullHdWeb);
            within.LastReply.Content.Should().Be("A better 1080p copy needs an admin's OK. Asked. You'll hear back here.");
            var asks = Mocker.Resolve<IUpgradeAskRepository>();
            asks.Delete(asks.All().Single());

            var intoDisabled = await Upgrade(HdWeb);
            intoDisabled.LastReply.Content.Should().Be("Going to 4K needs an admin's OK. Asked. You'll hear back here.", "1080p is off, so the next tier on is 2160p");
        }

        [Test]
        public void profiles_are_placed_in_tiers_by_their_cutoff()
        {
            var tiers = QualityTiers.Sort(BackendImplementations.Radarr, Radarr.ProfileDetails);

            tiers.Select(t => t.Label).Should().Equal("480p DVD", "720p WEB", "1080p WEB", "1080p Remux", "2160p Remux");
        }

        [Test]
        public void a_lidarr_profile_with_a_lossless_cutoff_is_lossless()
        {
            var profiles = new List<JObject>
            {
                JObject.FromObject(new { id = 1, name = "Standard", cutoff = 10, items = new[] { new { allowed = true, quality = new { id = 10, name = "MP3-320" } } } }),
                JObject.FromObject(new { id = 2, name = "Lossless", cutoff = 20, items = new[] { new { allowed = true, quality = new { id = 20, name = "FLAC" } } } })
            };

            QualityTiers.Sort(BackendImplementations.Lidarr, profiles).Select(t => t.Tier).Should().Equal(UpgradeTiers.Lossy, UpgradeTiers.Lossless);
        }
    }
}
