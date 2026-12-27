using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Subtitles;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Upgrades;

namespace Requestarr.Core.Test.Library
{
    // /replace, /upgrade and /subtitles sent with a title typed and none picked from the list.
    [TestFixture(ReplaceRoutes.Command, ReplaceRoutes.Title)]
    [TestFixture(UpgradeRoutes.Command, UpgradeRoutes.Title)]
    [TestFixture(SubtitleRoutes.Command, SubtitleRoutes.Title)]
    public class SentWithoutPickingFixture : RequestMessageScenario
    {
        private readonly string _command;
        private readonly string _which;

        public SentWithoutPickingFixture(string command, string which)
        {
            _command = command;
            _which = which;
        }

        [SetUp]
        public void AShowAndAMovieInTheLibrary()
        {
            ConnectedSubtitles.IsConnected = true;
            Sonarr.Season(Sonarr.AddToLibrary(Severance), 1, aired: 1, withFiles: 1);
            var dune = Radarr.Catalog.Single(c => c.TmdbId == Dune);
            dune.LibraryId = 502;
            dune.HasFile = true;
        }

        private async Task<InteractionReply> Send(FakeInteraction interaction) =>
            (await Harness.SendAsync(interaction.By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)))).LastReply;

        private Task<InteractionReply> Typed(string title) => Send(FakeInteraction.SlashCommand(_command).WithOption("title", title));

        [Test]
        public async Task the_only_match_opens_its_card()
        {
            var card = await Typed("sever");

            card.Ephemeral.Should().BeTrue();
            card.Content.Should().Contain("Severance (2022)");
        }

        [Test]
        public async Task several_matches_ask_which_one_and_the_pick_opens_its_card()
        {
            var which = await Typed("e");

            which.Content.Should().Be(DiscordText.WhichOne);
            which.SelectMenu.CustomId.Should().Be(_which);
            which.SelectMenu.Options.Select(o => o.Label).Should().Contain("Severance (2022) · show · Sonarr").And.Contain("Dune (2021) · movie · Radarr");

            var movie = which.SelectMenu.Options.Single(o => o.Label == "Dune (2021) · movie · Radarr");
            (await Send(FakeInteraction.SelectMenu(_which, movie.Value))).Content.Should().Contain("Dune (2021)");
        }

        [Test]
        public async Task no_match_says_so()
        {
            (await Typed("Klingon Opera")).Content.Should().Be("Nothing in the library matches **Klingon Opera**.");
        }
    }
}
