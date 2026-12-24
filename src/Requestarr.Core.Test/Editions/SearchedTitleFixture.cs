using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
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
    // A title that's in an app only while its releases are searched for: what the app is really sent about it.
    [TestFixture]
    public class SearchedTitleFixture
    {
        private const int SearchTag = 9;
        private const int OwnTag = 2;
        private const int ItemId = 3;
        private const string Known = "\"tmdbId\":438631,\"title\":\"Dune\",\"year\":2021";
        private static readonly BackendSettings Settings = new() { Url = "http://radarr.test/", ApiKey = "k" };

        private Mock<IHttpClient> _http;
        private RadarrApi _radarr;
        private string _item;
        private List<(HttpMethod Method, string Path, string Body)> _sent;

        [SetUp]
        public async Task AddDuneForItsSearch()
        {
            _sent = new List<(HttpMethod, string, string)>();
            _item = $"{{\"id\":{ItemId},{Known},\"path\":\"/data/Dune\",\"monitored\":false,\"tags\":[{SearchTag}],\"addOptions\":null}}";
            _http = new Mock<IHttpClient>();
            _http.Setup(h => h.GetAsync<List<JObject>>(It.IsAny<HttpRequest>()))
                .ReturnsAsync((HttpRequest r) => new HttpResponse<List<JObject>>(Answer(r, $"[{_item}]")));
            _http.Setup(h => h.GetAsync<JObject>(It.IsAny<HttpRequest>()))
                .ReturnsAsync((HttpRequest r) => new HttpResponse<JObject>(Answer(r, _item)));
            _http.Setup(h => h.ExecuteAsync(It.IsAny<HttpRequest>()))
                .Callback<HttpRequest>(r => _sent.Add((r.Method, r.Url.Path, r.ContentData == null ? null : Encoding.UTF8.GetString(r.ContentData))))
                .ReturnsAsync((HttpRequest r) => Answer(r, $"{{\"id\":{ItemId}}}"));
            _radarr = new RadarrApi(_http.Object);

            await _radarr.AddForSearchAsync(Settings, new MediaLookupResult { TmdbId = 438631, Title = "Dune", Raw = $"{{{Known}}}" }, 4, "/data", SearchTag);
            _sent.Clear();
        }

        private static HttpResponse Answer(HttpRequest request, string body) =>
            new(request, new HttpHeader(), new CookieCollection(), body, 0, HttpStatusCode.OK);

        [Test]
        public async Task a_request_made_meanwhile_adds_it_without_anything_of_the_searchs()
        {
            var seen = (await _radarr.LookupAsync(Settings, "Dune")).Single();
            seen.LibraryId.Should().BeNull();

            await _radarr.AddMovieAsync(Settings, seen, 4, "/data", new List<int>());

            var added = JObject.Parse(_sent.Single(s => s.Method == HttpMethod.Post).Body);
            added["tags"].Should().BeEmpty();
            added.Should().NotContainKey("id").And.NotContainKey("path");
        }

        [Test]
        public async Task it_is_taken_out_and_then_seen_again()
        {
            await _radarr.RemoveSearchedAsync(Settings, ItemId, SearchTag);

            _sent.Single().Method.Should().Be(HttpMethod.Delete);
            (await _radarr.LookupAsync(Settings, "Dune")).Single().LibraryId.Should().Be(ItemId);
        }

        [Test]
        public async Task one_an_admin_monitors_stays_without_the_tag()
        {
            _item = _item.Replace("\"monitored\":false", "\"monitored\":true").Replace($"[{SearchTag}]", $"[{SearchTag},{OwnTag}]");

            await _radarr.RemoveSearchedAsync(Settings, ItemId, SearchTag);

            var saved = _sent.Single();
            saved.Method.Should().Be(HttpMethod.Put);
            JObject.Parse(saved.Body)["tags"].ToObject<int[]>().Should().Equal(OwnTag);
        }

        [Test]
        public async Task one_somebody_took_out_already_is_gone()
        {
            _http.Setup(h => h.GetAsync<JObject>(It.IsAny<HttpRequest>()))
                .ThrowsAsync(new HttpException(new HttpResponse(new HttpRequest("http://radarr.test"), new HttpHeader(), new CookieCollection(), "{}", 0, HttpStatusCode.NotFound)));

            await _radarr.RemoveSearchedAsync(Settings, ItemId, SearchTag);

            _sent.Should().BeEmpty();
        }
    }
}
