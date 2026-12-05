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
    // (its add options still set), so the change waits for that instead of being undone.
    [TestFixture]
    public class SonarrTagChangeFixture
    {
        private const string StillAdding = "{\"id\":3,\"tags\":[1],\"addOptions\":{\"searchForMissingEpisodes\":true}}";
        private const string Added = "{\"id\":3,\"tags\":[1],\"addOptions\":null}";

        [Test]
        public async Task a_tag_change_waits_until_sonarr_has_finished_adding_the_show()
        {
            var http = new Mock<IHttpClient>();
            var answers = new Queue<string>(new[] { StillAdding, Added });
            string sent = null;
            http.Setup(h => h.GetAsync<JObject>(It.IsAny<HttpRequest>()))
                .ReturnsAsync((HttpRequest r) => new HttpResponse<JObject>(new HttpResponse(r, new HttpHeader(), new CookieCollection(), answers.Dequeue(), 0, HttpStatusCode.OK)));
            http.Setup(h => h.ExecuteAsync(It.IsAny<HttpRequest>()))
                .Callback<HttpRequest>(r => sent = Encoding.UTF8.GetString(r.ContentData))
                .ReturnsAsync((HttpRequest r) => new HttpResponse(r, new HttpHeader(), new CookieCollection(), "{}", 0, HttpStatusCode.Accepted));

            await new SonarrApi(http.Object).SetTagsAsync(new BackendSettings { Url = "http://sonarr.test/", ApiKey = "k" }, 3, new[] { 2 });

            answers.Should().BeEmpty("the show is read again once Sonarr has finished adding it");
            JObject.Parse(sent)["tags"].ToObject<int[]>().Should().Equal(2);
        }
    }
}
