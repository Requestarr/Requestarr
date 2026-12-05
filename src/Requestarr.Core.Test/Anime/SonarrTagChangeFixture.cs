using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using Requestarr.Core.Backends;

namespace Requestarr.Core.Test.Anime
{
    // A show's tags changed the moment it was added: Sonarr saves the show as it read it when adding it until it's done
    // (its add options still set), so the change is worked out from, and saved over, the show once it's added.
    [TestFixture]
    public class SonarrTagChangeFixture
    {
        private const string StillAdding = "{\"id\":3,\"tvdbId\":81797,\"tags\":[1],\"addOptions\":{\"searchForMissingEpisodes\":true}}";
        private const string Added = "{\"id\":3,\"tvdbId\":81797,\"tags\":[1,5],\"addOptions\":null}";
        private static readonly BackendSettings Sonarr = new() { Url = "http://sonarr.test/", ApiKey = "k" };

        private Mock<IHttpClient> _http;
        private Queue<string> _reads;
        private string _sent;

        [SetUp]
        public void SetUp()
        {
            _http = new Mock<IHttpClient>();
            _reads = new Queue<string>(new[] { StillAdding, Added });
            _sent = null;
            _http.Setup(h => h.GetAsync<List<JObject>>(It.IsAny<HttpRequest>()))
                .ReturnsAsync((HttpRequest r) => new HttpResponse<List<JObject>>(Answer(r, $"[{StillAdding}]")));
            _http.Setup(h => h.GetAsync<JObject>(It.IsAny<HttpRequest>()))
                .ReturnsAsync((HttpRequest r) => new HttpResponse<JObject>(Answer(r, _reads.Dequeue())));
            _http.Setup(h => h.ExecuteAsync(It.IsAny<HttpRequest>()))
                .Callback<HttpRequest>(r => _sent = Encoding.UTF8.GetString(r.ContentData))
                .ReturnsAsync((HttpRequest r) => Answer(r, "{}"));
        }

        [Test]
        public async Task a_shows_tags_are_read_once_sonarr_has_finished_adding_it()
        {
            var found = await new SonarrApi(_http.Object).FindTaggedAsync(Sonarr, 81797);

            found.Tags.Should().Equal(new[] { 1, 5 }, "the new tags are worked out from the show as it stays");
            _reads.Should().BeEmpty();
        }

        [Test]
        public async Task a_tag_change_is_saved_over_the_show_once_sonarr_has_finished_adding_it()
        {
            await new SonarrApi(_http.Object).SetTagsAsync(Sonarr, 3, new[] { 2 });

            var sent = JObject.Parse(_sent);
            sent["tags"].ToObject<int[]>().Should().Equal(2);
            sent["addOptions"].Type.Should().Be(JTokenType.Null, "the show sent back is the one read after adding finished");
        }

        private static HttpResponse Answer(HttpRequest request, string body) =>
            new(request, new HttpHeader(), new CookieCollection(), body, 0, HttpStatusCode.OK);
    }
}
