using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using Requestarr.Core.Backends;

namespace Requestarr.Core.Test.Music
{
    // Lidarr's API as Requestarr reads it: version 1, and each metadata profile's allowed kinds.
    [TestFixture]
    public class LidarrApiFixture
    {
        // Lidarr's Standard profile as it ships, shortened: each kind with whether it's allowed.
        private const string Profiles =
            "[{\"id\":1,\"name\":\"Standard\"," +
            "\"primaryAlbumTypes\":[{\"albumType\":{\"id\":0,\"name\":\"Album\"},\"allowed\":true},{\"albumType\":{\"id\":2,\"name\":\"EP\"},\"allowed\":false}]," +
            "\"secondaryAlbumTypes\":[{\"albumType\":{\"id\":0,\"name\":\"Studio\"},\"allowed\":true},{\"albumType\":{\"id\":6,\"name\":\"Live\"},\"allowed\":false}]," +
            "\"releaseStatuses\":[{\"releaseStatus\":{\"id\":0,\"name\":\"Official\"},\"allowed\":true},{\"releaseStatus\":{\"id\":2,\"name\":\"Bootleg\"},\"allowed\":false}]}]";

        [Test]
        public async Task a_metadata_profile_is_read_from_lidarrs_version_1_api_with_only_its_allowed_kinds()
        {
            var http = new Mock<IHttpClient>();
            string asked = null;
            http.Setup(h => h.GetAsync<List<JObject>>(It.IsAny<HttpRequest>()))
                .Callback<HttpRequest>(r => asked = r.Url.FullUri)
                .ReturnsAsync((HttpRequest r) => new HttpResponse<List<JObject>>(new HttpResponse(r, new HttpHeader(), new CookieCollection(), Profiles, 0, HttpStatusCode.OK)));

            var profiles = await new LidarrApi(http.Object).GetMetadataProfilesAsync(new BackendSettings { Url = "http://lidarr.test/", ApiKey = "k" });

            asked.Should().Be("http://lidarr.test/api/v1/metadataprofile");
            profiles.Should().ContainSingle();
            (profiles[0].Id, profiles[0].Name).Should().Be((1, "Standard"));
            profiles[0].PrimaryTypes.Should().Equal("Album");
            profiles[0].SecondaryTypes.Should().Equal("Studio");
            profiles[0].Statuses.Should().Equal("Official");
        }

        [Test]
        public async Task an_artists_picture_is_never_where_lidarrs_own_copy_is()
        {
            var artist = JObject.Parse("""
                { "id": 3, "artistName": "Radiohead", "remotePoster": "/config/MediaCover/3/poster.jpg",
                  "images": [{ "coverType": "poster", "url": "/MediaCover/3/poster.jpg", "remoteUrl": "/config/MediaCover/3/poster.jpg" }] }
                """);
            var http = new Mock<IHttpClient>();
            http.Setup(h => h.GetAsync<JObject>(It.IsAny<HttpRequest>()))
                .ReturnsAsync((HttpRequest r) => new HttpResponse<JObject>(new HttpResponse(r, new HttpHeader(), new CookieCollection(), artist.ToString(), 0, HttpStatusCode.OK)));

            var item = await new LidarrApi(http.Object).GetItemAsync(new BackendSettings { Url = "http://lidarr.test/", ApiKey = "k" }, 3);

            item.PosterUrl.Should().BeNull();
        }
    }
}
