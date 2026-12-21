using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.BadEpisodes
{
    // /replace on a movie, over the fake Radarr: its one file goes, the grab it came from is marked failed and the movie is
    // searched for; a new file for the movie ends it.
    [TestFixture]
    public class ReplaceMovieFixture : RequestMessageScenario
    {
        private const int MovieId = 501;
        private const int OldFile = 7001;
        private const string Release = "Dune.2021.1080p.WEB-DL-GOOD";

        private BackendInstance RadarrInstance => Instance("Radarr");

        private EpisodeFlagService Flags => (EpisodeFlagService)Mocker.Resolve<IEpisodeFlagService>();

        [SetUp]
        public void DuneInTheLibrary()
        {
            var dune = Radarr.Catalog.Single(c => c.TmdbId == Dune);
            dune.LibraryId = MovieId;
            dune.HasFile = true;
            Radarr.MovieFiles[MovieId] = OldFile;
            Radarr.MovieHistory[MovieId] = new List<EpisodeHistoryEvent>
            {
                new(12, MovieId, EpisodeHistoryEvents.Imported, "dl1", Release, null),
                new(11, MovieId, EpisodeHistoryEvents.Grabbed, "dl1", Release, null)
            };
        }

        // Replace pressed on a movie's card with the reason picked.
        private FakeInteraction Replace(ulong user) =>
            FakeInteraction.Button($"{ReplaceRoutes.Go}:{new ReplaceState(RadarrInstance.Id, MovieId, null, null, "audio", 0, 0).Id}")
                .By(user).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(user));

        [Test]
        public async Task a_movie_loses_its_file_blocks_its_release_and_is_searched_for()
        {
            await Harness.SendAsync(Replace(Alice));

            Radarr.DeletedMovieFiles.Should().Equal(OldFile);
            Radarr.MarkedFailed.Should().Equal(11);
            Radarr.MovieSearches.Should().Equal(MovieId);
            Latest(Alice).Content.Should().Contain("Replacing Dune (2021) (Audio problem). The bad copy is removed and blocked, and a new one is on its way.");

            var record = RequestStore.All().Should().ContainSingle().Subject;
            record.TmdbId.Should().Be(Dune);
            record.HasRequester.Should().BeFalse();
        }

        [Test]
        public async Task a_new_file_for_the_movie_is_the_replacement()
        {
            await Harness.SendAsync(Replace(Alice));
            Radarr.MovieFiles[MovieId] = OldFile + 1;

            await Flags.CheckAsync();

            Mocker.Resolve<IEpisodeFlagRepository>().All().Single().State.Should().Be(FlagState.Replaced);
            Latest(Alice).Content.Should().Contain(DiscordText.FlagHeader(FlagState.Replaced)).And.Contain("**Dune (2021)**");
        }

        [Test]
        public async Task a_movie_the_app_unmonitors_when_its_file_goes_is_monitored_again()
        {
            await Harness.SendAsync(Replace(Alice));
            Radarr.Monitored[MovieId] = false;

            await Flags.CheckAsync();

            Radarr.Monitored[MovieId].Should().BeTrue();
        }

        [Test]
        public async Task a_member_without_movie_access_is_refused_and_not_offered_movies()
        {
            await SetAccess(Alice, "movie", "off");

            (await Harness.SendAsync(Replace(Alice))).LastReply.Content.Should().Be(DiscordText.AccessOff(ContentType.Movie));
            var titles = await Harness.SendAsync(FakeInteraction.Autocomplete(ReplaceRoutes.Command, "title", "dune").By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)));

            titles.Responder.Suggestions.Should().BeEmpty();
            Radarr.DeletedMovieFiles.Should().BeEmpty();
        }

        [Test]
        public async Task a_movies_card_asks_only_the_reason()
        {
            var command = FakeInteraction.SlashCommand(ReplaceRoutes.Command).WithOption("title", $"{RadarrInstance.Id}:{MovieId}").By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice));
            var titles = await Harness.SendAsync(FakeInteraction.Autocomplete(ReplaceRoutes.Command, "title", "dune").By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)));

            var card = (await Harness.SendAsync(command)).LastReply;

            titles.Responder.Suggestions.Select(c => c.Name).Should().Contain("Dune (2021) · movie · Radarr");
            card.SelectMenu.Placeholder.Should().Be(DiscordText.ReplaceReasonPlaceholder);
            card.MoreMenus.Should().BeEmpty();
        }
    }

    // /replace on music, over the fake Lidarr: a track's file (or a whole album's) goes, the album grab it came from is
    // marked failed and the album is searched for; the track coming back with a new file ends it.
    [TestFixture]
    public class ReplaceMusicFixture : MusicScenario
    {
        private const int ArtistLibraryId = 601;
        private const int AlbumId = 61;

        private BackendInstance LidarrInstance => Instance("Lidarr");

        private EpisodeFlagService Flags => (EpisodeFlagService)Mocker.Resolve<IEpisodeFlagService>();

        [SetUp]
        public void KidAInTheLibrary()
        {
            var artist = Lidarr.Catalog.Single(c => c.MusicBrainzId == ArtistId);
            artist.LibraryId = ArtistLibraryId;
            artist.HasFile = true;
            Lidarr.Albums[ArtistLibraryId] = new List<LibraryAlbum> { new(AlbumId, KidA, true, 2, 2) { Title = "Kid A", Year = 2000 } };
            Lidarr.Tracks[AlbumId] = new List<TrackInfo> { new(611, 1, "Everything in Its Right Place", 7101), new(612, 2, "Kid A", 7102) };
            Lidarr.AlbumHistory[AlbumId] = new List<EpisodeHistoryEvent>
            {
                new(22, 611, EpisodeHistoryEvents.TrackImported, "dl2", "Radiohead-Kid.A-FLAC", null),
                new(21, 0, EpisodeHistoryEvents.Grabbed, "dl2", "Radiohead-Kid.A-FLAC", null)
            };
        }

        // Replace pressed on an artist's card with Kid A, the track (0: the whole album) and the reason picked.
        private FakeInteraction Replace(ulong user, int track) =>
            FakeInteraction.Button($"{ReplaceRoutes.Go}:{new ReplaceState(LidarrInstance.Id, ArtistLibraryId, AlbumId, track, "audio", 0, 0).Id}")
                .By(user).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(user));

        private FakeInteraction Mine(FakeInteraction interaction) => interaction.By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice));

        [Test]
        public async Task a_track_loses_its_file_blocks_the_album_grab_and_the_album_is_searched_for()
        {
            await Harness.SendAsync(Replace(Alice, 611));

            Lidarr.DeletedTrackFiles.Should().Equal(7101);
            Lidarr.MarkedFailed.Should().Equal(21);
            Lidarr.ReplaceSearches.Should().Equal(AlbumId);
            Latest(Alice).Content.Should().Contain("Replacing Everything in Its Right Place from Kid A (2000) (Audio problem).");

            var record = RequestStore.All().Should().ContainSingle().Subject;
            record.ArtistKey.Should().Be(Artist);
        }

        [Test]
        public async Task the_whole_album_drops_every_track_file()
        {
            await Harness.SendAsync(Replace(Alice, 0));

            Lidarr.DeletedTrackFiles.Should().BeEquivalentTo(new[] { 7101, 7102 });
            Latest(Alice).Content.Should().Contain("Replacing Kid A (2000) by Radiohead (Audio problem).");
        }

        [Test]
        public async Task a_track_no_longer_there_replaces_nothing()
        {
            var run = await Harness.SendAsync(Replace(Alice, 999));

            Lidarr.DeletedTrackFiles.Should().BeEmpty();
            Lidarr.ReplaceSearches.Should().BeEmpty();
            run.LastReply.Content.Should().Be(DiscordText.FlagMusicNotFound);
        }

        [Test]
        public async Task the_track_back_with_a_new_file_is_the_replacement()
        {
            await Harness.SendAsync(Replace(Alice, 611));
            Lidarr.Tracks[AlbumId] = new List<TrackInfo> { new(611, 1, "Everything in Its Right Place", 7201), new(612, 2, "Kid A", 7102) };

            await Flags.CheckAsync();

            Mocker.Resolve<IEpisodeFlagRepository>().All().Single().State.Should().Be(FlagState.Replaced);
        }

        [Test]
        public async Task the_card_asks_the_album_then_the_whole_album_or_one_track()
        {
            var card = (await Harness.SendAsync(Mine(FakeInteraction.SlashCommand(ReplaceRoutes.Command).WithOption("title", $"{LidarrInstance.Id}:{ArtistLibraryId}")))).LastReply;
            card.SelectMenu.Options.Should().Equal(new InteractionSelectOption("Kid A (2000)", AlbumId.ToString()));

            var album = (await Harness.SendAsync(Mine(FakeInteraction.SelectMenu(card.SelectMenu.CustomId, AlbumId.ToString())))).LastReply;

            album.SelectMenu.Options.Single().Default.Should().BeTrue("the picked album stays picked");
            album.MoreMenus[0].Options.Select(o => o.Label).Should().Equal(DiscordText.WholeAlbumChoice, "1. Everything in Its Right Place", "2. Kid A");
        }
    }
}
