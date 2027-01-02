using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Upgrades;
using Requestarr.Test.Common;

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
                FakeArr.VideoProfile(Sd, "DVD", 480, "dvd"),
                FakeArr.VideoProfile(HdWeb, "WEBDL-720p", 720, "webdl"),
                FakeArr.VideoProfile(FullHdWeb, "WEBDL-1080p", 1080, "webdl"),
                FakeArr.VideoProfile(FullHdRemux, "Remux-1080p", 1080, "bluray", "remux"),
                FakeArr.VideoProfile(UhdRemux, "Remux-2160p", 2160, "bluray", "remux")
            });
        }

        private FakeInteraction Mine(FakeInteraction interaction) => interaction.By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice));

        // /upgrade on Dune, on the profile given: the card.
        private async Task<InteractionReply> Card(int fromProfile)
        {
            Radarr.ProfileOf[MovieId] = fromProfile;
            return (await Harness.SendAsync(Mine(FakeInteraction.SlashCommand(UpgradeRoutes.Command).WithOption("title", $"{RadarrInstance.Id}:{MovieId}")))).LastReply;
        }

        private async Task<InteractionReply> Pick(InteractionSelectMenu menu, string label) =>
            (await Harness.SendAsync(Mine(FakeInteraction.SelectMenu(menu.CustomId, menu.Options.Single(o => o.Label == label).Value)))).LastReply;

        private async Task<string> Press(InteractionReply card) => (await Harness.SendAsync(Mine(FakeInteraction.Button(card.Buttons[0].CustomId)))).LastReply.Content;

        private static IEnumerable<string> Labels(InteractionSelectMenu menu) => menu.Options.Select(o => o.Label);

        private static string Picked(InteractionSelectMenu menu) => menu.Options.Single(o => o.Default).Label;

        private void SetRule(string tier, UpgradeMode moveUp, bool within)
        {
            var instance = RadarrInstance;
            instance.Config.Upgrades = new List<UpgradeRule> { new() { Tier = tier, MoveUp = moveUp, Within = within } };
            Mocker.Resolve<IBackendRepository>().Update(instance);
        }

        // The movie went to the temporary profile Requestarr made, never to one of the owner's.
        private void OnTemporary(string name)
        {
            var made = Radarr.ProfilesMade.Single();
            ((string)made["name"]).Should().Be(name);
            Radarr.ProfileChanges.Should().Equal((MovieId, (int)made["id"]));
        }

        [Test]
        public async Task the_card_says_what_you_have_and_offers_only_better_with_the_best_picked()
        {
            var card = await Card(FullHdWeb);

            card.Ephemeral.Should().BeTrue("only the member sees the card");
            card.Content.Should().Be("**Upgrade Dune (2021) · movie**\nYou have: 1080p WEB-DL (streaming copy)");
            Labels(card.SelectMenu).Should().Equal("Keep 1080p", "4K (an admin will need to OK it)");
            Labels(card.MoreMenus.Single()).Should().Equal("Keep WEB-DL (streaming copy)", "Remux (untouched disc copy, best)");
            Picked(card.SelectMenu).Should().Be("Keep 1080p");
            Picked(card.MoreMenus.Single()).Should().Be("Remux (untouched disc copy, best)");
            card.Buttons.Select(b => b.Label).Should().Equal(UpgradeText.UpgradeLabel, DiscordText.CancelLabel);
        }

        [Test]
        public async Task upgrade_starts_a_better_copy_in_the_same_resolution_at_once()
        {
            var card = await Card(FullHdWeb);
            var press = await Harness.SendAsync(Mine(FakeInteraction.Button(card.Buttons[0].CustomId)));

            press.Responder.Responses[0].Reply.Buttons.Should().BeNullOrEmpty("the card loses its buttons before the app is asked");
            press.LastReply.Content.Should().Be("Upgrading Dune (2021) to 1080p Remux. It'll swap in when it's found.");
            OnTemporary("Requestarr upgrade: 1080p Remux");
            Radarr.Searches.Should().Equal(MovieId);
        }

        // Sonarr's own 1080p profile, as installed: Upgrades Allowed off, the cutoff on its lowest quality.
        [TestCase(false, "1080p Blu-ray")]
        [TestCase(true, "1080p HDTV")]
        public void a_profile_that_never_upgrades_counts_as_the_best_copy_it_allows_short_of_a_remux(bool upgradeAllowed, string label)
        {
            JObject Item(int id, string name, int resolution, string source) => JObject.FromObject(new { allowed = true, quality = new { id, name, resolution, source } });
            var profile = JObject.FromObject(new
            {
                id = 4,
                name = "HD-1080p",
                cutoff = 9,
                upgradeAllowed,
                items = new[] { Item(9, "HDTV-1080p", 1080, "television"), Item(10, "Raw-HD", 1080, "televisionRaw"), Item(3, "WEBDL-1080p", 1080, "web"), Item(7, "Bluray-1080p", 1080, "bluray"), Item(20, "Bluray-1080p Remux", 1080, "blurayRaw"), Item(16, "HDTV-2160p", 2160, "television") }
            });

            QualityTiers.Sort(BackendImplementations.Sonarr, new[] { profile }).Single().Label.Should().Be(label);
            var temporary = RequestarrProfiles.UpTo(BackendImplementations.Sonarr, profile, "Temporary", QualityTiers.QualityOf(BackendImplementations.Sonarr, profile), upgrades: true);
            RequestarrProfiles.Allows(temporary, (JObject)profile["items"][1]["quality"]).Should().BeFalse("nobody means a raw recording");
            RequestarrProfiles.Allows(temporary, (JObject)profile["items"][2]["quality"]).Should().Be(!upgradeAllowed, "a web copy is good enough when the profile isn't held to HDTV");
        }

        [Test]
        public async Task keeping_both_asks_to_pick_something_first()
        {
            var card = await Card(FullHdWeb);
            var kept = await Pick(card.MoreMenus.Single(), "Keep WEB-DL (streaming copy)");

            (await Press(kept)).Should().Be(UpgradeText.PickFirst);
            Radarr.ProfileChanges.Should().BeEmpty();
        }

        [Test]
        public async Task picking_4K_switches_the_quality_list_and_waits_for_an_admin_who_approves_it()
        {
            var card = await Pick((await Card(FullHdWeb)).SelectMenu, "4K (an admin will need to OK it)");

            Picked(card.SelectMenu).Should().Be("4K (an admin will need to OK it)");
            Labels(card.MoreMenus.Single()).Should().Equal("Remux (untouched disc copy, best) (an admin will need to OK it)");

            (await Press(card)).Should().Be("Going to 4K needs an admin's OK. Asked. You'll hear back here.");
            Radarr.ProfileChanges.Should().BeEmpty();
            var ask = Discord.Channels[AdminChannel].Messages[^1];
            ask.Content.Should().Contain("Upgrade asked").And.Contain("1080p WEB-DL → 4K Remux");

            var press = await Harness.SendAsync(AsAdmin(FakeInteraction.Button(ask.Buttons.First().CustomId)));

            press.LastReply.Content.Should().Be("Approved: Dune (2021) goes to 4K Remux.");
            OnTemporary("Requestarr upgrade: 4K Remux");
            Latest(Alice).Content.Should().Contain("An admin approved it. Upgrading Dune (2021) to 4K Remux.");
            Mocker.Resolve<IUpgradeAskRepository>().All().Single().Status.Should().Be(UpgradeAskStatus.Approved);
        }

        [Test]
        public async Task with_nothing_better_in_its_resolution_the_card_opens_on_the_next_one_up()
        {
            var card = await Card(HdWeb);

            Labels(card.SelectMenu).Should().Equal("Keep 720p", "1080p", "4K (an admin will need to OK it)");
            Picked(card.SelectMenu).Should().Be("1080p");
            Picked(card.MoreMenus.Single()).Should().Be("Remux (untouched disc copy, best)");
            (await Press(card)).Should().Be("Upgrading Dune (2021) to 1080p Remux. It'll swap in when it's found.");
        }

        [Test]
        public async Task a_denied_ask_leaves_the_title_and_tells_the_member()
        {
            await Press(await Pick((await Card(FullHdRemux)).SelectMenu, "4K (an admin will need to OK it)"));
            var ask = Discord.Channels[AdminChannel].Messages[^1];

            await Harness.SendAsync(AsAdmin(FakeInteraction.Button(ask.Buttons.Last().CustomId)));

            Radarr.ProfileChanges.Should().BeEmpty();
            Latest(Alice).Content.Should().Contain("An admin said no to upgrading Dune (2021) to 4K Remux.");
        }

        [Test]
        public async Task the_admins_feed_has_an_upgrade_that_needs_nobody()
        {
            await Press(await Card(FullHdWeb));

            AdminFeed.Messages.Single().Content.Should().Be("**alice** asked to upgrade **Dune (2021)**\nWhy: has 1080p WEB-DL, wants 1080p Remux\nResult: searching");
            Discord.Channels[AdminChannel].Messages.Should().NotContain(m => m.Content != null && m.Content.Contains("Dune"), "nobody has to do anything");
        }

        [Test]
        public async Task the_admins_feed_has_an_upgrade_whose_app_is_away()
        {
            var card = await Card(FullHdWeb);
            await Mocker.Resolve<Requestarr.Core.Library.ILibraryTitles>().LatestAsync(new[] { RadarrInstance });
            Radarr.Unreachable = true;

            await Press(card);

            AdminFeed.Messages.Single().Content.Should().Be("**alice** asked to upgrade **Dune (2021)**\nWhy: wants a better copy\nResult: nothing changed: Radarr can't be reached");
            ExceptionVerification.IgnoreWarns();
        }

        // The approval card is in the admin channel; its line in the feed says who decided.
        [TestCase(true, "approved by owner, searching")]
        [TestCase(false, "denied by owner")]
        public async Task the_admins_feed_says_who_decided_an_upgrade(bool isApproved, string result)
        {
            await Press(await Pick((await Card(FullHdWeb)).SelectMenu, "4K (an admin will need to OK it)"));
            AdminFeed.Messages.Single().Content.Should().EndWith("Why: has 1080p WEB-DL, wants 4K Remux\nResult: waiting for an admin");
            var ask = Discord.Channels[AdminChannel].Messages[^1];

            await Harness.SendAsync(AsAdmin(FakeInteraction.Button((isApproved ? ask.Buttons.First() : ask.Buttons.Last()).CustomId)));

            AdminFeed.Messages.Single().Content.Should().EndWith($"Result: {result}");
        }

        [Test]
        public async Task at_the_top_it_says_so()
        {
            (await Card(UhdRemux)).Content.Should().Be("Dune (2021) is already the best quality this server keeps.");
        }

        [Test]
        public async Task the_two_controls_are_independent()
        {
            SetRule(UpgradeTiers.Hd1080, UpgradeMode.Disabled, false);

            var within = await Card(FullHdWeb);
            Labels(within.MoreMenus.Single()).Should().Contain("Remux (untouched disc copy, best) (an admin will need to OK it)");
            (await Press(within)).Should().Be("A better 1080p copy needs an admin's OK. Asked. You'll hear back here.");
            var asks = Mocker.Resolve<IUpgradeAskRepository>();
            asks.Delete(asks.All().Single());

            var intoDisabled = await Card(HdWeb);
            Labels(intoDisabled.SelectMenu).Should().Equal(new[] { "Keep 720p", "4K (an admin will need to OK it)" }, "1080p is off, so the next resolution on is 4K");
        }

        [Test]
        public async Task cancel_closes_the_card()
        {
            var run = await Harness.SendAsync(Mine(FakeInteraction.Button((await Card(FullHdWeb)).Buttons[1].CustomId)));

            run.Responder.OriginalDeleted.Should().BeTrue();
            Radarr.ProfileChanges.Should().BeEmpty();
        }

        [Test]
        public async Task titles_are_marked_with_their_kind_and_a_member_sees_only_kinds_they_can_use()
        {
            Task<InteractionRun> Suggest(FakeInteraction interaction) => Harness.SendAsync(interaction);
            var typed = FakeInteraction.Autocomplete(UpgradeRoutes.Command, "title", "dune");

            (await Suggest(Mine(typed))).Responder.Suggestions.Select(c => c.Name).Should().Contain("Dune (2021) · movie · Radarr", "two movie connections: each says which");

            await SetAccess(Alice, "movie", "off");
            (await Suggest(Mine(FakeInteraction.Autocomplete(UpgradeRoutes.Command, "title", "dune")))).Responder.Suggestions.Should().BeEmpty();
            (await Suggest(Mine(FakeInteraction.Autocomplete(UpgradeRoutes.Command, "title", "dune")).WithRoles(AdminRole))).Responder.Suggestions.Select(c => c.Name)
                .Should().Contain("Dune (2021) · movie · Radarr", "an admin uses every kind with a connection");
        }

        [Test]
        public async Task outside_their_own_channel_the_list_says_why()
        {
            var run = await Harness.SendAsync(FakeInteraction.Autocomplete(UpgradeRoutes.Command, "title", "dune").By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Bob)));

            run.Responder.Suggestions.Select(c => c.Name).Should().Equal(DiscordText.OwnChannelOnly);
        }

        [Test]
        public void profiles_are_placed_in_tiers_by_their_cutoff()
        {
            var tiers = QualityTiers.Sort(BackendImplementations.Radarr, Radarr.ProfileDetails);

            tiers.Select(t => t.Label).Should().Equal("480p DVD", "720p WEB-DL", "1080p WEB-DL", "1080p Remux", "4K Remux");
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

        [Test]
        public void a_lidarr_profile_cut_off_at_a_group_is_named_by_the_group()
        {
            var profile = JObject.FromObject(new
            {
                id = 3,
                name = "Lossless",
                cutoff = 1005,
                items = new object[] { new { id = 1005, name = "Lossless", allowed = true, items = new[] { new { allowed = true, quality = new { id = 6, name = "FLAC" } }, new { allowed = true, quality = new { id = 21, name = "ALAC 24bit" } } } } }
            });

            QualityTiers.Sort(BackendImplementations.Lidarr, new List<JObject> { profile }).Single().Quality.Text.Should().Be("Lossless (CD quality or better)");
        }

        [Test]
        public void a_music_card_has_one_quality_menu_with_no_keep_and_the_best_picked()
        {
            var qualities = new[] { new { id = 10, name = "MP3-192" }, new { id = 11, name = "MP3-320" }, new { id = 20, name = "FLAC" } };
            JObject Profile(int id, int cutoff) => JObject.FromObject(new { id, name = $"P{id}", cutoff, items = qualities.Select(q => new { allowed = true, quality = q }) });
            var profiles = QualityTiers.Sort(BackendImplementations.Lidarr, new List<JObject> { Profile(1, 10), Profile(2, 11), Profile(3, 20) });
            var view = new UpgradeView(new BackendInstance { Id = 9, Implementation = BackendImplementations.Lidarr }, 1, "Kid A", null, UpgradeMenus.Menu(profiles, profiles[0], null), null);

            var card = UpgradeCards.Card(view, music: true, null, null).Cards.Single();

            card.Text.Should().Be("**Upgrade Kid A · music**\nYou have: MP3 192 (compressed)");
            card.MoreMenus.Should().BeEmpty();
            Labels(card.Menu).Should().Equal("FLAC (CD quality, lossless)", "MP3 320 (compressed, better)");
            Picked(card.Menu).Should().Be("FLAC (CD quality, lossless)");
        }

        [TestCase("WEBDL-1080p", "WEB-DL (streaming copy)")]
        [TestCase("Bluray-2160p", "Blu-ray (disc copy, compressed)")]
        [TestCase("Remux-2160p", "Remux (untouched disc copy, best)")]
        [TestCase("HDTV-720p", "HDTV (recorded from TV)")]
        [TestCase("MP3-320", "MP3 320 (compressed, better)")]
        [TestCase("MP3-VBR-V0", "MP3 V0 (compressed, better)")]
        [TestCase("AAC-128", "AAC 128 (compressed, smaller)")]
        [TestCase("FLAC 24bit", "FLAC 24-bit (better than CD, lossless)")]
        [TestCase("Unknown", "Unknown (unknown quality)")]
        [TestCase("Lossless", "Lossless (CD quality or better)")]
        public void every_quality_has_a_plain_meaning(string appName, string text)
        {
            QualityNames.Describe(appName).Text.Should().Be(text);
        }
    }
}
