using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.MediaServers
{
    // What Plex shows for a title's file, corrected by the title's own ID when it's another title's. Plex's answers are the
    // ones a real server gave for two movies it had put under one.
    [TestFixture]
    public class PlexMatchFixture : CoreTest<Plex>
    {
        private const string Address = "http://plex:32400";
        private const string File = "Runner (2026)/Runner (2026).mkv";
        private const string OtherFile = "/movies/The Runner (2026)/The Runner (2026).mkv";
        private const string ById = "/library/metadata/5/matches?manual=1&title=tmdb-1377237";
        private const string Found = "{\"MediaContainer\":{\"SearchResult\":[{\"guid\":\"plex://movie/right\",\"name\":\"Runner\"}]}}";

        private static readonly MediaServerTitle Runner = new(ContentType.Movie, "Runner", 2026, new[] { "tmdb://1377237", "imdb://tt31349844" });

        private Dictionary<string, string> _answers;
        private List<string> _changes;
        private Action _onSplit;

        [SetUp]
        public void Setup()
        {
            _changes = new List<string>();
            _onSplit = () => { };
            _answers = new Dictionary<string, string>
            {
                ["/library/sections"] = "{\"MediaContainer\":{\"Directory\":[{\"key\":\"1\",\"title\":\"Movies\",\"type\":\"movie\"},{\"key\":\"2\",\"title\":\"TV\",\"type\":\"show\"}]}}",
                ["/library/sections/1/all?type=1&file=Runner%20%282026%29.mkv"] = Entries(Entry("5", null, "/movies/" + File)),
                [ById] = Found
            };

            var http = new Mock<IHttpClient>();
            http.Setup(h => h.Execute(It.IsAny<HttpRequest>())).Returns((HttpRequest r) => Answer(r));
            Mocker.SetConstant<IPlexServerApi>(new PlexServerApi(http.Object));
            Subject.Definition = new MediaServerDefinition { Name = "Plex", Implementation = "Plex", Settings = new PlexSettings { AuthToken = "token", ServerId = "abc", Url = Address } };
        }

        [Test]
        public void the_server_names_its_owner()
        {
            _answers["/"] = "{\"MediaContainer\":{\"machineIdentifier\":\"abc\",\"myPlexUsername\":\"boss\"}}";

            Mocker.Resolve<IPlexServerApi>().Owner(Address, "token").Should().Be("boss");
        }

        // A real Plex passes over a folder of a library that has nothing in it yet.
        [TestCase(0, "")]
        [TestCase(1, "?path=%2Fmovies%2FRunner%20%282026%29")]
        public void a_folder_is_scanned_on_its_own_unless_the_library_is_still_empty(int titles, string scanned)
        {
            _answers["/library/sections/1/all?X-Plex-Container-Start=0&X-Plex-Container-Size=1"] = $"{{\"MediaContainer\":{{\"totalSize\":{titles}}}}}";
            _answers[$"/library/sections/1/refresh{scanned}"] = string.Empty;

            // Any other address has no answer here.
            FluentActions.Invoking(() => Mocker.Resolve<IPlexServerApi>().Scan(Address, "token", "1", "/movies/Runner (2026)")).Should().NotThrow();
        }

        [Test]
        public void the_right_title_is_left_alone()
        {
            Shows("tmdb://1377237", "/movies/" + File);

            Subject.CheckMatch(Runner, File, _ => true).Should().Be(MatchState.Right);
            _changes.Should().BeEmpty();
        }

        [Test]
        public void an_entry_with_no_id_of_the_kind_is_left_alone()
        {
            Shows("imdb://tt999", "/movies/" + File);

            Subject.CheckMatch(Runner, File, _ => true).Should().Be(MatchState.Right);
            _changes.Should().BeEmpty();
        }

        [Test]
        public void another_titles_information_is_corrected_by_the_id()
        {
            Shows("tmdb://1386315", "/movies/" + File);

            Subject.CheckMatch(Runner, File, _ => true).Should().Be(MatchState.Corrected);
            _changes.Should().Equal("PUT /library/metadata/5/match?guid=plex%3A%2F%2Fmovie%2Fright&name=Runner");
        }

        [Test]
        public void two_titles_under_one_are_split_first()
        {
            Shows("tmdb://1386315", "/movies/" + File, OtherFile);
            _onSplit = () => Shows("tmdb://1386315", "/movies/" + File);

            Subject.CheckMatch(Runner, File, _ => true).Should().Be(MatchState.Corrected);
            _changes.Should().HaveCount(2);
            _changes[0].Should().Be("PUT /library/metadata/5/split");
        }

        [Test]
        public void nothing_is_matched_while_the_other_titles_file_is_still_there()
        {
            Shows("tmdb://1386315", "/movies/" + File, OtherFile);

            Subject.CheckMatch(Runner, File, _ => true).Should().Be(MatchState.Wrong);
            _changes.Should().Equal("PUT /library/metadata/5/split");
        }

        [Test]
        public void an_id_plex_does_not_know_changes_nothing()
        {
            Shows("tmdb://1386315", "/movies/" + File);
            _answers[ById] = "{\"MediaContainer\":{\"SearchResult\":[{\"guid\":\"a\",\"name\":\"A\"},{\"guid\":\"b\",\"name\":\"B\"}]}}";

            Subject.CheckMatch(Runner, File, _ => true).Should().Be(MatchState.Wrong);
            _changes.Should().BeEmpty();
        }

        [Test]
        public void a_file_plex_has_not_scanned_yet_is_waited_for()
        {
            _answers["/library/sections/1/all?type=1&file=Runner%20%282026%29.mkv"] = Entries(Entry("6", null, "/movies/Marathon Runner (2026)/Marathon Runner (2026).mkv"));

            Subject.CheckMatch(Runner, File, _ => true).Should().Be(MatchState.NotThere);
        }

        [Test]
        public void an_episode_stands_for_its_show()
        {
            var show = new MediaServerTitle(ContentType.Tv, "Kingdom", 2025, new[] { "tvdb://469578" });
            _answers["/library/sections/2/all?type=4&file=e1.mkv"] = Entries("{\"ratingKey\":\"51\",\"grandparentRatingKey\":\"5\",\"Media\":[{\"Part\":[{\"file\":\"/tv/Kingdom (2025)/Season 1/e1.mkv\"}]}]}");
            _answers["/library/metadata/5?includeGuids=1"] = Entries(Entry("5", "tvdb://462015"));
            _answers["/library/metadata/5"] = Entries(Entry("5", "tvdb://462015"));
            _answers["/library/metadata/5/allLeaves"] = Entries(Entry("51", null, "/tv/Kingdom (2025)/Season 1/e1.mkv"));
            _answers["/library/metadata/5/matches?manual=1&title=tvdb-469578"] = Found;

            Subject.CheckMatch(show, "Kingdom (2025)/Season 1/e1.mkv", _ => true).Should().Be(MatchState.Corrected);
        }

        private void Shows(string id, params string[] files)
        {
            _answers["/library/metadata/5?includeGuids=1"] = Entries(Entry("5", id, files));
            _answers["/library/metadata/5"] = Entries(Entry("5", id, files));
        }

        private static string Entries(params string[] entries) => $"{{\"MediaContainer\":{{\"Metadata\":[{string.Join(',', entries)}]}}}}";

        private static string Entry(string key, string id, params string[] files) =>
            $"{{\"ratingKey\":\"{key}\",\"title\":\"Shown\",\"year\":2026,\"Guid\":[{(id == null ? null : $"{{\"id\":\"{id}\"}}")}],\"Media\":[{string.Join(',', files.Select(f => $"{{\"Part\":[{{\"file\":\"{f}\"}}]}}"))}]}}";

        private HttpResponse Answer(HttpRequest request)
        {
            var resource = request.Url.FullUri[Address.Length..];

            if (request.Method != HttpMethod.Get)
            {
                _changes.Add($"{request.Method} {resource}");

                if (resource.EndsWith("/split", StringComparison.Ordinal))
                {
                    _onSplit();
                }

                return new HttpResponse(request, new HttpHeader(), new CookieCollection(), string.Empty);
            }

            return _answers.TryGetValue(resource, out var body)
                ? new HttpResponse(request, new HttpHeader(), new CookieCollection(), body)
                : throw new InvalidOperationException($"Nothing answers {resource}");
        }
    }
}
