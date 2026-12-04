using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Anime;
using Requestarr.Core.Discord;
using Requestarr.Core.Requests;

namespace Requestarr.Core.Test.Anime
{
    // Anime (genre "Anime") gets its Sonarr's default language, with nothing for the member to pick; a series already
    // there shows its language and the ask to switch it.
    [TestFixture]
    public class AnimeDefaultLanguageFixture : AnimeScenario
    {
        [Test]
        public async Task an_anime_card_says_the_default_and_goes_straight_to_seasons()
        {
            var card = (await Harness.SendAsync(Search(Alice, "tv", $"tvdb:{OnePiece}"))).LastReply;

            card.Content.Should().Contain(DiscordText.NewLanguageLine(AnimeLanguage.Dub, false));
            card.Buttons.Select(b => b.CustomId).Should().StartWith(new[] { $"req-tv-all:{OnePiece}", $"req-tv-choose:{OnePiece}" });
            card.Buttons.Should().NotContain(b => b.CustomId.StartsWith(RequestRoutes.TvLanguage), "members don't choose the language");
        }

        [Test]
        public async Task other_tv_says_nothing_about_language()
        {
            var card = (await Harness.SendAsync(Search(Alice, "tv", $"tvdb:{Severance}"))).LastReply;

            card.Content.Should().NotContain("Language:");
        }

        [Test]
        public async Task all_seasons_adds_it_as_anime_tagged_with_the_default()
        {
            var tags = await SetUp();

            var message = await RequestAnime(Alice);

            Message(Alice, message).Content.Should().StartWith(DiscordText.FinalSent).And.Contain(DiscordText.LanguageLine(AnimeLanguage.Dub));
            Sonarr.Adds.Single().SeriesType.Should().Be("anime");
            Sonarr.Adds.Single().Tags.Should().Equal(tags.Dub);
            RequestFor().Language.Should().Be(AnimeLanguage.Dub);
        }

        [Test]
        public async Task with_sub_as_the_default_every_step_of_choose_seasons_says_so()
        {
            DefaultLanguage(AnimeDefaults.SubKey);
            var tags = await SetUp();
            var message = await Ask(Alice, "tv", $"tvdb:{OnePiece}");

            var picker = (await ClickOn(Alice, message, $"req-tv-choose:{OnePiece}")).LastReply;
            picker.Content.Should().Contain(DiscordText.NewLanguageLine(AnimeLanguage.Sub, false));

            var picked = (await ChooseOn(Alice, message, picker.SelectMenu.CustomId, "s1", "s2")).LastReply;
            var confirm = (await ClickOn(Alice, message, picked.Buttons.Single(b => b.Label == DiscordText.ContinueLabel).CustomId)).LastReply;
            confirm.Content.Should().Contain(DiscordText.NewLanguageLine(AnimeLanguage.Sub, false));

            await ClickOn(Alice, message, confirm.Buttons.First().CustomId);

            Sonarr.Adds.Single().Tags.Should().Equal(tags.Sub);
            Sonarr.Adds.Single().Seasons.Should().Equal(1, 2);
            RequestFor().Language.Should().Be(AnimeLanguage.Sub);
        }

        // Buttons on messages from before the default language carry a choice; the default wins over it.
        [Test]
        public async Task an_old_season_button_with_a_language_gets_the_default_instead()
        {
            var tags = await SetUp();

            await Click(Alice, $"req-tv-all:{OnePiece}:s");

            RequestFor().Language.Should().Be(AnimeLanguage.Dub);
            Sonarr.Adds.Single().Tags.Should().Equal(tags.Dub);
        }

        [Test]
        public async Task an_old_dub_or_sub_button_on_a_new_title_shows_the_card_and_says_its_changed()
        {
            var message = await Ask(Alice, "tv", $"tvdb:{OnePiece}");

            var run = await ClickOn(Alice, message, $"req-tv-lang:{OnePiece}:s");

            Message(Alice, message).Buttons.Select(b => b.CustomId).Should().Contain($"req-tv-all:{OnePiece}");
            run.LastReply.Content.Should().Be(DiscordText.LanguageChoiceGone);
            RequestStore.All().Should().BeEmpty();
            LanguageAsks.All().Should().BeEmpty();
        }

        [Test]
        public async Task the_card_says_what_an_existing_series_is_set_to_and_offers_the_ask()
        {
            var tags = await SetUp();
            Sonarr.AddToLibrary(OnePiece, "anime", 41, tags.Sub);

            var card = (await Harness.SendAsync(Search(Alice, "tv", $"tvdb:{OnePiece}"))).LastReply;

            card.Content.Should().Contain(DiscordText.CurrentlySetTo(AnimeLanguage.Sub));
            card.Buttons.Select(b => (b.Label, b.CustomId)).Should().Contain(("Ask to switch to Dub", $"req-tv-lang:{OnePiece}:d"));
        }

        [Test]
        public void old_priority_values_map_to_a_default_language()
        {
            AnimeDefaults.ParseLanguage(null).Should().Be(AnimeLanguage.Dub);
            AnimeDefaults.ParseLanguage("dub").Should().Be(AnimeLanguage.Dub);
            AnimeDefaults.ParseLanguage(" SUB ").Should().Be(AnimeLanguage.Sub);
            AnimeDefaults.ParseLanguage("first").Should().Be(AnimeLanguage.Dub, "whoever asked first becomes Dub, the first choice");
            AnimeDefaults.LanguageKey(AnimeLanguage.Sub).Should().Be(AnimeDefaults.SubKey);
        }

        [Test]
        public void a_provisioning_file_from_before_still_sets_the_default()
        {
            var service = Mocker.Resolve<Requestarr.Core.Backends.IBackendService>();
            service.SyncFromProvisioning(new Requestarr.Core.Provisioning.BackendsProvisioning
            {
                Sonarr = { new() { Name = "Sonarr", Url = "http://sonarr-test:8989", ApiKey = "k", Anime = new() { Priority = "sub" } } }
            });

            SonarrInstance.Config.AnimeLanguage.Should().Be(AnimeDefaults.SubKey);
        }
    }
}
