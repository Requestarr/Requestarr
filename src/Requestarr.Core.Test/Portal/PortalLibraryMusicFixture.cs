using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.Portal;
using Requestarr.Core.Test.Discord.Harness;

namespace Requestarr.Core.Test.Portal
{
    [TestFixture]
    public class PortalLibraryMusicFixture : MusicScenario
    {
        private const int ArtistItem = 31;

        [Test]
        public async Task an_artists_page_counts_the_albums_and_tracks_that_are_in()
        {
            Mocker.SetConstant<IPortalQueries>(Mocker.Resolve<PortalQueries>());
            var artist = Lidarr.Catalog.Single();
            artist.LibraryId = ArtistItem;
            Lidarr.Albums[ArtistItem] = new List<LibraryAlbum>
            {
                new(1, KidA, true, 10, 10),
                new(2, OkComputer, true, 4, 12),
                new(3, Amnesiac, true, 0, 11)
            };
            Lidarr.FilesOf[ArtistItem] = Enumerable.Range(1, 14).Select(i => new LibraryFile(i, new JObject { ["name"] = "FLAC" }) { Path = $"/data/music/Radiohead/{i}.flac", Size = 10 }).ToList();

            Lidarr.Pictures[ArtistId] = "https://pictures.test/radiohead.jpg";

            var page = (await Mocker.Resolve<PortalLibrary>().PageAsync(Instance("Lidarr").Id, ArtistItem)).Value;

            page.Label.Should().Be("Radiohead");
            page.Media.Poster.Should().Be("https://pictures.test/radiohead.jpg");
            page.Downloaded.Should().BeEquivalentTo(new PortalDownloaded("FLAC", false, 140, new List<int>(), 2, 14));
        }
    }
}
