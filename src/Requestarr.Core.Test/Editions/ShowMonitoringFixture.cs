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

namespace Requestarr.Core.Test.Editions
{
    // A show noted before a request changed it, then put back: what Sonarr is really sent.
    [TestFixture]
    public class ShowMonitoringFixture
    {
        private const int Show = 3;
        private const string Before = "{\"id\":3,\"qualityProfileId\":4,\"monitored\":false,\"monitorNewItems\":\"none\",\"seasons\":[{\"seasonNumber\":1,\"monitored\":true},{\"seasonNumber\":2,\"monitored\":false}]}";
        private const string Changed = "{\"id\":3,\"qualityProfileId\":9,\"monitored\":true,\"monitorNewItems\":\"all\",\"seasons\":[{\"seasonNumber\":1,\"monitored\":true},{\"seasonNumber\":2,\"monitored\":true}]}";
        private const string Episodes = "[{\"id\":11,\"seasonNumber\":1},{\"id\":21,\"seasonNumber\":2}]";
        private static readonly BackendSettings Sonarr = new() { Url = "http://sonarr.test/", ApiKey = "k" };

        [Test]
        public async Task a_show_goes_back_to_how_it_was()
        {
            var sent = new List<JObject>();
            var series = Before;
            var http = new Mock<IHttpClient>();
            http.Setup(h => h.GetAsync<JObject>(It.IsAny<HttpRequest>()))
                .ReturnsAsync((HttpRequest r) => new HttpResponse<JObject>(Answer(r, series)));
            http.Setup(h => h.GetAsync<List<JObject>>(It.IsAny<HttpRequest>()))
                .ReturnsAsync((HttpRequest r) => new HttpResponse<List<JObject>>(Answer(r, Episodes)));
            http.Setup(h => h.ExecuteAsync(It.IsAny<HttpRequest>()))
                .Callback<HttpRequest>(r => sent.Add(JObject.Parse(Encoding.UTF8.GetString(r.ContentData))))
                .ReturnsAsync((HttpRequest r) => Answer(r, "{}"));
            var api = new SonarrApi(http.Object);
            var before = await api.GetMonitoringAsync(Sonarr, Show);
            series = Changed;

            await api.RestoreMonitoringAsync(Sonarr, Show, before, new[] { 1, 2 });

            JToken.DeepEquals(sent[0], JObject.Parse(Before)).Should().BeTrue();
            sent[1]["episodeIds"].ToObject<int[]>().Should().Equal(21);
            ((bool)sent[1]["monitored"]).Should().BeFalse();
        }

        private static HttpResponse Answer(HttpRequest request, string body) =>
            new(request, new HttpHeader(), new CookieCollection(), body, 0, HttpStatusCode.OK);
    }
}
