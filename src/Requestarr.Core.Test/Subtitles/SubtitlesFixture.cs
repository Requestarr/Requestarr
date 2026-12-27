using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using Requestarr.Core.Audit;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Library;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Subtitles;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.Subtitles
{
    // /subtitles over the fake Sonarr, Radarr and subtitle app: a title, a card that starts on what most people want, and
    // the answer in the member's channel.
    [TestFixture]
    public class SubtitlesFixture : RequestMessageScenario
    {
        private const int MovieId = 502;

        private int _series;

        private FakeSubtitleApp App => ConnectedSubtitles.Connected;

        [SetUp]
        public void SeveranceAndDuneWithFiles()
        {
            ConnectedSubtitles.IsConnected = true;
            _series = Sonarr.AddToLibrary(Severance);
            Sonarr.Season(_series, 1, aired: 3, withFiles: 3);
            Sonarr.Season(_series, 2, aired: 4, withFiles: 3);

            var dune = Radarr.Catalog.Single(c => c.TmdbId == Dune);
            dune.LibraryId = MovieId;
            dune.HasFile = true;
        }

        private FakeInteraction Mine(FakeInteraction interaction) => interaction.By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice));

        private async Task<InteractionReply> Open(string instance, int item) =>
            (await Harness.SendAsync(Mine(FakeInteraction.SlashCommand(SubtitleRoutes.Command).WithOption("title", $"{Instance(instance).Id}:{item}")))).LastReply;

        private Task<InteractionReply> Show() => Open("Sonarr", _series);

        private Task<InteractionReply> Movie() => Open("Radarr", MovieId);

        private static IReadOnlyList<InteractionSelectMenu> Menus(InteractionReply card) => card.MoreMenus.Prepend(card.SelectMenu).ToList();

        private static InteractionSelectMenu Menu(InteractionReply card, string route) => Menus(card).Single(m => m.CustomId.StartsWith(route + ":"));

        private static IEnumerable<string> Labels(InteractionReply card, string route) => Menu(card, route).Options.Select(o => o.Label);

        private static string Picked(InteractionReply card, string route) => Menu(card, route).Options.Single(o => o.Default).Label;

        private Task<InteractionRun> Choose(InteractionReply card, string route, string label) =>
            Harness.SendAsync(Mine(FakeInteraction.SelectMenu(Menu(card, route).CustomId, Menu(card, route).Options.Single(o => o.Label == label).Value)));

        private async Task<InteractionReply> Pick(InteractionReply card, string route, string label) => (await Choose(card, route, label)).LastReply;

        private async Task<InteractionReply> TypeLanguage(InteractionReply card, string typed)
        {
            var form = (await Choose(card, SubtitleRoutes.Language, SubtitleText.AnotherLanguage)).Responder.LastModal;
            return (await Harness.SendAsync(Mine(FakeInteraction.ModalSubmit(form.CustomId).WithField(SubtitleRoutes.LanguageField, typed)))).LastReply;
        }

        private async Task<string> Get(InteractionReply card) =>
            (await Harness.SendAsync(Mine(FakeInteraction.Button(card.Buttons[0].CustomId)))).LastReply.Content;

        private string Told => Latest(Alice).Content;

        [Test]
        public async Task a_show_opens_on_its_newest_season_all_episodes_and_the_servers_defaults()
        {
            var card = await Show();

            card.Ephemeral.Should().BeTrue("only the member sees the card");
            card.Content.Should().Be("**Get subtitles for Severance (2022) · show**");
            Labels(card, SubtitleRoutes.Season).Should().Equal("Season 1", "Season 2");
            Picked(card, SubtitleRoutes.Season).Should().Be("Season 2");
            Labels(card, SubtitleRoutes.Episode).Should().HaveCount(4).And.StartWith("All episodes");
            Picked(card, SubtitleRoutes.Episode).Should().Be("All episodes");
            Labels(card, SubtitleRoutes.Language).Should().StartWith(new[] { "Server default (English)", "English", "Spanish" }).And.EndWith("Another language…");
            Picked(card, SubtitleRoutes.Language).Should().Be("Server default (English)");
            Labels(card, SubtitleRoutes.Type).Should().Equal("Server default (Full)", "Full", "SDH", "Forced", "All");
            Picked(card, SubtitleRoutes.Type).Should().Be("Server default (Full)");
            card.Buttons.Select(b => b.Label).Should().Equal("Get subtitles", "Cancel", "ℹ️");
        }

        [Test]
        public async Task a_movie_has_no_season_or_episode_and_one_button_gets_the_default()
        {
            var card = await Movie();
            Menus(card).Should().HaveCount(2, "a movie has only a language and a type");

            (await Get(card)).Should().Be("Looking for English subtitles for Dune (2021). You'll hear back here.");

            var order = App.Orders.Single();
            (order.Type, order.TitleId, order.Language).Should().Be((ContentType.Movie, MovieId, "en"));
            order.Episodes.Should().BeEmpty();
            order.Kinds.Should().Equal(SubtitleKind.Full);
            Told.Should().Contain("English subtitles for Dune (2021) are in.").And.Contain($"<@{Alice}>");
        }

        [Test]
        public async Task one_episode_in_another_language_and_type()
        {
            var card = await Pick(await Show(), SubtitleRoutes.Season, "Season 1");
            Picked(card, SubtitleRoutes.Episode).Should().Be("All episodes");
            card = await Pick(card, SubtitleRoutes.Episode, Labels(card, SubtitleRoutes.Episode).Last());
            card = await Pick(card, SubtitleRoutes.Language, "French");
            card = await Pick(card, SubtitleRoutes.Type, "SDH");

            (await Get(card)).Should().Be("Looking for French subtitles for Severance S1E3. You'll hear back here.");

            var order = App.Orders.Single();
            order.Episodes.Should().Equal(Sonarr.Episodes[_series].Single(e => e.SeasonNumber == 1 && e.EpisodeNumber == 3).Id);
            (order.Language, order.Kinds.Single()).Should().Be(("fr", SubtitleKind.Sdh));
            Told.Should().Contain("French subtitles for Severance S1E3 are in.");
        }

        [Test]
        public async Task a_whole_season_asks_for_every_episode_with_a_file_and_says_how_many_got_one()
        {
            App.Found[SubtitleKind.Full] = 2;

            (await Get(await Show())).Should().Be("Looking for English subtitles for Severance Season 2. You'll hear back here.");

            App.Orders.Single().Episodes.Should().HaveCount(3, "the fourth has no file");
            Told.Should().Contain("English subtitles for Severance Season 2 are in for 2 of 3 episodes.");
        }

        [Test]
        public async Task nothing_found_says_so()
        {
            App.Found[SubtitleKind.Full] = 0;
            await Get(await Movie());

            Told.Should().Contain("No English subtitles turned up for Dune (2021).");
            Mocker.GetMock<IMediaServerRefresh>().Verify(m => m.Refresh(It.IsAny<MediaServerTitle>()), Times.Never());
        }

        [Test]
        public async Task all_asks_for_the_three_types_and_names_what_came_and_what_did_not()
        {
            App.Found[SubtitleKind.Forced] = 0;
            await Get(await Pick(await Movie(), SubtitleRoutes.Type, "All"));

            App.Orders.Single().Kinds.Should().Equal(SubtitleKind.Full, SubtitleKind.Sdh, SubtitleKind.Forced);
            Told.Should().Contain("English subtitles for Dune (2021) are in: Full, SDH. No Forced ones turned up.");
        }

        [Test]
        public async Task another_language_is_typed_and_shows_on_the_card()
        {
            var card = await TypeLanguage(await Movie(), "icelandic ");

            Picked(card, SubtitleRoutes.Language).Should().Be("Icelandic");
            (await Get(card)).Should().Be("Looking for Icelandic subtitles for Dune (2021). You'll hear back here.");
            App.Orders.Single().Language.Should().Be("is");
        }

        [Test]
        public async Task a_language_nobody_knows_says_so_and_keeps_the_card()
        {
            var card = await TypeLanguage(await Pick(await Movie(), SubtitleRoutes.Type, "SDH"), "Klingon");

            card.Content.Should().Be("**Get subtitles for Dune (2021) · movie**\nNo language called \"Klingon\". Try its English name.");
            Picked(card, SubtitleRoutes.Type).Should().Be("SDH");
        }

        [Test]
        public async Task a_language_that_could_be_several_names_them()
        {
            var card = await TypeLanguage(await Movie(), "portu");

            card.Content.Should().Be("**Get subtitles for Dune (2021) · movie**\nSeveral languages match \"portu\": Portuguese, Portuguese (Brazil). Type one in full.");
        }

        [Test]
        public async Task the_servers_defaults_are_the_connections()
        {
            App.Defaults = new SubtitleDefaults("is", SubtitleTypes.All);
            var card = await Movie();

            Picked(card, SubtitleRoutes.Language).Should().Be("Server default (Icelandic)");
            Picked(card, SubtitleRoutes.Type).Should().Be("Server default (All)");
            await Get(card);
            App.Orders.Single().Kinds.Should().HaveCount(3);
        }

        [Test]
        public async Task info_explains_the_types_and_cancel_closes_the_card()
        {
            var card = await Movie();

            var info = await Harness.SendAsync(Mine(FakeInteraction.Button(card.Buttons[2].CustomId)));
            info.LastReply.Ephemeral.Should().BeTrue();
            info.LastReply.Content.Should().Be("**Full:** all spoken words\n**SDH:** spoken words and sounds\n**Forced:** foreign language parts only");

            (await Harness.SendAsync(Mine(FakeInteraction.Button(card.Buttons[1].CustomId)))).Responder.OriginalDeleted.Should().BeTrue();
            App.Orders.Should().BeEmpty();
        }

        [Test]
        public async Task a_failure_is_kept_from_the_member_and_told_to_the_admins_once()
        {
            App.Failure = new SubtitleException("http://bazarr:6767 couldn't be reached: refused");
            await Get(await Movie());
            Told.Should().Contain("Subtitles for Dune (2021) couldn't be looked for. The admins have been told.").And.NotContain("refused");

            await Get(await Movie());
            Discord.Channels[AdminChannel].Messages.Count(m => m.Content?.Contains("couldn't be reached: refused") == true).Should().Be(1);
            ExceptionVerification.ExpectedWarns(2);
        }

        [Test]
        public async Task a_title_the_app_cannot_look_for_tells_the_admins_why()
        {
            App.Found[SubtitleKind.Full] = 0;
            App.Problem = SubtitleText.NoProfile("Dune", "Bazarr");
            await Get(await Movie());

            Told.Should().Contain("Subtitles for Dune (2021) couldn't be looked for. The admins have been told.");
            Discord.Channels[AdminChannel].Messages[^1].Content.Should().Contain("Dune has no language profile in Bazarr");
        }

        [Test]
        public async Task a_download_has_the_media_servers_look_again_and_is_in_the_audit_log()
        {
            await Get(await Movie());

            Mocker.GetMock<IMediaServerRefresh>().Verify(m => m.Refresh(It.Is<MediaServerTitle>(t => t.Type == ContentType.Movie && t.Title == "Dune" && t.Ids.Contains($"tmdb://{Dune}"))), Times.Once());
            Mocker.Resolve<IAuditRepository>().All().Should().Contain(a => a.Action == SubtitleService.AskAction && a.Detail == "Dune (2021): English, Full");
        }

        [Test]
        public async Task without_a_connection_old_cards_and_the_command_say_so()
        {
            var card = await Movie();
            ConnectedSubtitles.IsConnected = false;

            (await Get(card)).Should().Be(SubtitleText.TurnedOff);
            (await Movie()).Content.Should().Be(SubtitleText.TurnedOff);
            App.Orders.Should().BeEmpty();
        }

        [Test]
        public async Task titles_are_the_ones_with_files_the_member_can_use_and_never_music()
        {
            var picker = Mocker.Resolve<ILibraryPicker>();
            var user = UserFor(Alice);
            var kinds = new[] { ContentType.Movie, ContentType.Tv };

            var all = await picker.TitleChoicesAsync(user, false, string.Empty, true, kinds);
            all.Select(c => c.Value).Should().Contain($"{Instance("Radarr").Id}:{MovieId}").And.Contain($"{Instance("Sonarr").Id}:{_series}");

            await SetAccess(Alice, "tv", "off");
            (await Show()).Content.Should().Contain("You can't request tv");
        }

        [Test]
        public void every_pick_fits_in_a_custom_id()
        {
            var longest = new SubtitlePick(99999, 999999, 9999, 99999, "zz", SubtitleTypes.Forced, 99, 99).Id;

            $"{SubtitleRoutes.OtherLanguage}:{longest}".Length.Should().BeLessThanOrEqualTo(100);
            SubtitlePick.Parse(longest.Split(':')).Id.Should().Be(longest);
            SubtitleLanguages.Common.Count.Should().BeLessThanOrEqualTo(22, "the default, a typed one and Another language share the menu's 25");
        }
    }
}
