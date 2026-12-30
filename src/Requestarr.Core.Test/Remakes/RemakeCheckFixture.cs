using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Remakes;
using Requestarr.Core.Users;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.Remakes
{
    // Albums of one artist, one of them made with another and shown under them.
    [TestFixture]
    public class RemakeCheckFixture : TestBase<RemakeCheck>
    {
        private const int Artist = 9;
        private const string Folder = "/data/music/Alison Krauss";

        private static readonly BackendInstance Lidarr = new() { Id = 3, Name = "Lidarr", Implementation = "Lidarr", Enable = true };
        private static readonly MediaServerTitle Other = new(ContentType.Music, "Robert Plant", null, new[] { "mbid://plant" });

        [SetUp]
        public void ThreeAlbums()
        {
            var api = Mocker.GetMock<IBackendApi>();
            api.Setup(a => a.GetItemAsync(It.IsAny<BackendSettings>(), Artist)).ReturnsAsync(new MediaLookupResult { Title = "Alison Krauss", MusicBrainzId = "krauss", Path = Folder });
            api.Setup(a => a.GetFilesAsync(It.IsAny<BackendSettings>(), Artist)).ReturnsAsync(new List<LibraryFile> { Song(1, "Forget About It"), Song(2, "Windy City"), Song(3, "Raising Sand") });
            Mocker.GetMock<IBackendService>().Setup(b => b.ApiFor(It.IsAny<BackendInstance>())).Returns(api.Object);
            Mocker.GetMock<ILidarrApi>().Setup(l => l.GetAlbumsAsync(It.IsAny<BackendSettings>(), Artist))
                .ReturnsAsync(new List<LibraryAlbum> { Album(1, "Forget About It"), Album(2, "Windy City"), Album(3, "Raising Sand") });
            Mocker.GetMock<ITitleSource>().Setup(t => t.FactsAsync(It.IsAny<BackendInstance>(), ContentType.Music, It.IsAny<MediaServerTitle>()))
                .ReturnsAsync((BackendInstance _, ContentType _, MediaServerTitle title) => title.Title == Other.Title
                    ? new TitleFacts(title.Title, null) { Ids = title.Ids, Albums = new[] { "Raising Sand", "Now and Zen", "Manic Nirvana" } }
                    : new TitleFacts(title.Title, null) { Ids = title.Ids, Albums = new[] { "Raising Sand", "Forget About It", "Windy City" } });
        }

        [TestCase("Raising Sand", false)]
        [TestCase("Windy City", true)]
        public async Task only_the_album_asked_about_says_whose_it_is(string album, bool isTheirs) =>
            (await Subject.IsAppsAsync(Lidarr, ContentType.Music, Artist, Other, new[] { $"Alison Krauss/{album}/1.flac" })).Should().Be(isTheirs);

        [Test]
        public async Task an_artist_asked_about_whole_is_known_by_all_their_albums() =>
            (await Subject.CheckAsync(Lidarr, ContentType.Music, Artist, Other, Array.Empty<string>())).FileCount.Should().Be(3);

        private static LibraryAlbum Album(int id, string title) => new(id, title, true, 1, 1) { Title = title };

        private static LibraryFile Song(int album, string title) => new(album, new JObject()) { AlbumId = album, Path = $"{Folder}/{title}/1.flac" };
    }
}
