using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;

namespace Requestarr.Core.Test.Removals
{
    // Removals for music go by artist or by album, as a show's go by show or by season. Lidarr has Radiohead with two
    // albums on disk, and Alice's request for all its albums is in.
    [TestFixture]
    public class MusicRemovalFixture : MusicScenario
    {
        private const int ArtistInLidarr = 7;

        private Request _alices;

        [SetUp]
        public async Task ArtistInTheLibrary()
        {
            Lidarr.Catalog.Single().LibraryId = ArtistInLidarr;
            Lidarr.Albums[ArtistInLidarr] = new List<LibraryAlbum>
            {
                new(70, OkComputer, true, 10, 10) { Title = "OK Computer", Year = 1997 },
                new(71, KidA, true, 10, 10) { Title = "Kid A", Year = 2000 }
            };

            var message = await AskArtist(Alice);
            await ClickOn(Alice, message, Message(Alice, message).Buttons.Single(b => b.Label == MusicText.AllAlbums).CustomId);
            _alices = LastRequest;
        }

        private int LidarrId => Mocker.Resolve<IBackendService>().All().Single(b => b.Implementation == BackendImplementations.Lidarr).Id;

        private Task<Requestarr.Core.Users.ServiceResult> Force(params int[] albums) =>
            Mocker.Resolve<IRemovalService>().StartByAdminAsync(Actor.System, "admin", null, LidarrId, ArtistInLidarr, albums, true);

        [Test]
        public async Task removing_one_album_deletes_its_files_and_keeps_the_artist()
        {
            var target = await Mocker.Resolve<IRemovalService>().TargetAsync(LidarrId, ArtistInLidarr);
            target.Value.Title.SeasonsWithFiles.Should().BeEquivalentTo(new[] { AlbumKey(OkComputer), AlbumKey(KidA) });
            DiscordText.RemovalScope(target.Value, new[] { AlbumKey(OkComputer) }).Should().Be("**Radiohead**, the album OK Computer (1997)");

            var result = await Force(AlbumKey(OkComputer));

            result.Success.Should().BeTrue(result.Message);
            result.Message.Should().Contain("those albums' files are deleted").And.Contain("The artist stays");
            Lidarr.AlbumsDeleted.Should().ContainSingle().Which.Albums.Should().Equal(OkComputer);
            Lidarr.Deletes.Should().BeEmpty("the artist stays");
            Lidarr.Albums[ArtistInLidarr].Single(a => a.ForeignId == OkComputer).Monitored.Should().BeFalse();
            Reload(_alices.Id).IsActive.Should().BeTrue("the rest of the artist stays requested");
        }

        [Test]
        public async Task removing_the_whole_artist_deletes_it_and_closes_the_request()
        {
            var result = await Force();

            result.Success.Should().BeTrue(result.Message);
            Lidarr.Deletes.Should().ContainSingle().Which.Id.Should().Be(ArtistInLidarr);
            Reload(_alices.Id).Status.Should().Be(RequestStatus.Removed);
        }

        [Test]
        public void a_long_album_scope_fits_in_a_button()
        {
            var albums = Enumerable.Range(40000, 24).ToList();
            var scope = RemovalRoutes.Encode(albums);

            $"{RemovalRoutes.AdminForceYes}:12:12345:{scope}".Length.Should().BeLessOrEqualTo(100);
            RemovalRoutes.Decode(scope).Should().Equal(albums);
            RemovalRoutes.Decode("1.2.3").Should().Equal(1, 2, 3);
        }

        // Past 46655 an album's number takes four base-36 digits: the menu then lets fewer be chosen at once, so whatever is
        // chosen still fits.
        [Test]
        public void the_menu_takes_only_as_many_albums_as_fit_in_a_button()
        {
            var albums = Enumerable.Range(50000, 24).ToList();
            var prefix = $"{RemovalRoutes.AdminForceYes}:12:12345:";
            var most = RemovalRoutes.MostThatFit(albums, 100 - prefix.Length);

            most.Should().BeLessThan(24);
            $"{prefix}{RemovalRoutes.Encode(albums.TakeLast(most).ToList())}".Length.Should().BeLessOrEqualTo(100);
            $"{prefix}{RemovalRoutes.Encode(albums.TakeLast(most + 1).ToList())}".Length.Should().BeGreaterThan(100);
            RemovalRoutes.MostThatFit(Enumerable.Range(40000, 24).ToList(), 100 - prefix.Length).Should().Be(24);
        }
    }
}
