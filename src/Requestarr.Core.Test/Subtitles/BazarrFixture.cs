using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using FluentAssertions;
using FluentValidation;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using Requestarr.Core.Audit;
using Requestarr.Core.Subtitles;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Subtitles
{
    // Bazarr over a stand-in for its API that queues searches and finishes them as the real one does.
    [TestFixture]
    public class BazarrFixture : CoreTest
    {
        private FakeBazarr _api;
        private Bazarr _bazarr;

        [SetUp]
        public void Setup()
        {
            _api = new FakeBazarr();
            _bazarr = new Bazarr(_api)
            {
                Definition = new SubtitleAppDefinition { Name = "Bazarr", Settings = new BazarrSettings { Url = "http://bazarr:6767", ApiKey = "key" } },
                Pause = _ =>
                {
                    _api.FinishOne();
                    return Task.CompletedTask;
                }
            };
        }

        private static SubtitleOrder Season(params SubtitleKind[] kinds) => new(ContentType.Tv, 1, "371980", "Severance", new[] { 11, 12 }, "en", kinds);

        [Test]
        public async Task each_kind_is_counted_once_every_search_is_over()
        {
            _api.Has.Add((11, SubtitleKind.Full));
            _api.Has.Add((12, SubtitleKind.Full));
            _api.Has.Add((12, SubtitleKind.Sdh));

            var outcome = await _bazarr.FetchAsync(Season(SubtitleKind.Full, SubtitleKind.Sdh, SubtitleKind.Forced));

            outcome.Results.Should().Equal(new SubtitleResult(SubtitleKind.Full, 2, 2), new SubtitleResult(SubtitleKind.Sdh, 1, 2), new SubtitleResult(SubtitleKind.Forced, 0, 2));
            outcome.Problem.Should().BeNull();
        }

        [Test]
        public async Task another_shows_id_or_no_profile_asks_nothing_and_says_why()
        {
            _api.Title = _api.Title with { ExternalId = "1" };
            (await _bazarr.FetchAsync(Season(SubtitleKind.Full))).Problem.Should().Be(SubtitleText.NotInApp("Severance", "Bazarr"));

            _api.Title = _api.Title with { ExternalId = "371980", HasProfile = false };
            var outcome = await _bazarr.FetchAsync(Season(SubtitleKind.Full));

            outcome.Problem.Should().Be(SubtitleText.NoProfile("Severance", "Bazarr"));
            outcome.Results.Should().Equal(new SubtitleResult(SubtitleKind.Full, 0, 2));
            _api.Searches.Should().BeEmpty();
        }

        [Test]
        public async Task a_failed_search_is_a_problem_for_the_admins()
        {
            _api.Fail = true;

            (await _bazarr.FetchAsync(Season(SubtitleKind.Full))).Problem.Should().Be(SubtitleText.SearchFailed("Severance", "Bazarr"));
        }

        [Test]
        public void the_test_puts_a_wrong_key_on_the_key_and_the_rest_on_the_address()
        {
            _bazarr.Test().IsValid.Should().BeTrue();

            _api.Failure = new SubtitleKeyException(null);
            _bazarr.Test().Errors.Single().PropertyName.Should().Be(nameof(BazarrSettings.ApiKey));

            _api.Failure = new SubtitleException("no answer");
            _bazarr.Test().Errors.Single().Should().Match<FluentValidation.Results.ValidationFailure>(f => f.PropertyName == nameof(BazarrSettings.Url) && f.ErrorMessage == "no answer");
        }

        [Test]
        public void the_language_choices_are_bazarrs_or_the_common_ones_when_it_cannot_be_asked()
        {
            _bazarr.RequestAction(BazarrActions.Languages, null).Should().BeEquivalentTo(new { options = new[] { new { value = "is", name = "Icelandic" } } });

            _api.Failure = new SubtitleException("no answer");
            _bazarr.RequestAction(BazarrActions.Languages, null).Should().BeEquivalentTo(new { options = SubtitleLanguages.Common.Select(l => new { value = l.Code, name = l.Name }) });
            _bazarr.RequestAction(BazarrActions.Types, null).Should().BeEquivalentTo(new { options = SubtitleTypes.Choices.Select(t => new { value = t.Key, name = t.Name }) });
        }

        [Test]
        public void new_settings_start_on_english_and_full_and_need_an_address_and_a_key()
        {
            var settings = new BazarrSettings();

            (settings.DefaultLanguage, settings.DefaultType).Should().Be(("en", "full"));
            settings.Validate().Errors.Select(e => e.PropertyName).Should().BeEquivalentTo(nameof(BazarrSettings.Url), nameof(BazarrSettings.ApiKey));
        }

        [Test]
        public void a_typed_language_matches_by_name_code_or_the_only_name_it_could_be()
        {
            var languages = new SubtitleLanguage[] { new("en", "English", "eng"), new("sr", "Serbian", "srp"), new("pt", "Portuguese", "por"), new("pb", "Portuguese (Brazil)", "pob") };

            SubtitleLanguages.Match(languages, " ENG ").Code.Should().Be("en");
            SubtitleLanguages.Match(languages, "serb").Code.Should().Be("sr");
            SubtitleLanguages.Match(languages, "portuguese").Code.Should().Be("pt", "an exact name wins");
            SubtitleLanguages.Match(languages, "portu").Should().BeNull("it could be either");
            SubtitleLanguages.Match(languages, "").Should().BeNull();
        }

        private class FakeBazarr : IBazarrApi
        {
            private readonly Queue<(BazarrJob Job, int Video, SubtitleKind Kind, string Language)> _queue = new();
            private readonly List<BazarrJob> _done = new() { new(7, "Searched EN for Severance - S01E01 - Before", true, false) };
            private readonly Dictionary<int, BazarrHistory> _history = new();
            private int _lastJob = 7;

            public BazarrTitle Title { get; set; } = new("Severance", "371980", true);

            // The videos and kinds it can find.
            public HashSet<(int Video, SubtitleKind Kind)> Has { get; } = new();

            public List<(int Video, SubtitleKind Kind)> Searches { get; } = new();

            public bool Fail { get; set; }

            public SubtitleException Failure { get; set; }

            public void FinishOne()
            {
                if (!_queue.TryDequeue(out var search))
                {
                    return;
                }

                // It gets its video's name only once it runs.
                _done.Add(search.Job with { Name = $"Searched {search.Language} for Severance - {search.Video}", Done = true, Failed = Fail });

                if (!Fail && Has.Contains((search.Video, search.Kind)))
                {
                    _history[search.Video] = new BazarrHistory((_history.GetValueOrDefault(search.Video)?.Total ?? 0) + 1, search.Language);
                }
            }

            public Task<string> VersionAsync(BazarrSettings settings) => Failure == null ? Task.FromResult("1.5.0") : throw Failure;

            public Task<IReadOnlyList<SubtitleLanguage>> LanguagesAsync(BazarrSettings settings) =>
                Failure == null ? Task.FromResult<IReadOnlyList<SubtitleLanguage>>(new SubtitleLanguage[] { new("is", "Icelandic", "ice") }) : throw Failure;

            public Task<BazarrTitle> TitleAsync(BazarrSettings settings, ContentType type, int id) => Task.FromResult(Title);

            public Task<BazarrHistory> HistoryAsync(BazarrSettings settings, BazarrVideo video) =>
                Task.FromResult(_history.GetValueOrDefault(video.EpisodeId ?? video.TitleId) ?? new BazarrHistory(0, null));

            public Task<IReadOnlyList<BazarrJob>> JobsAsync(BazarrSettings settings) =>
                Task.FromResult<IReadOnlyList<BazarrJob>>(_done.Concat(_queue.Select(q => q.Job)).ToList());

            public Task SearchAsync(BazarrSettings settings, BazarrVideo video, string language, SubtitleKind kind)
            {
                var id = video.EpisodeId ?? video.TitleId;
                Searches.Add((id, kind));
                _queue.Enqueue((new BazarrJob(++_lastJob, "Searching subtitles", false, false), id, kind, language));
                return Task.CompletedTask;
            }
        }
    }

    // What's sent to Bazarr and how its answers read.
    [TestFixture]
    public class BazarrApiFixture : CoreTest<BazarrApi>
    {
        private readonly BazarrSettings _settings = new() { Url = "http://bazarr:6767/base/", ApiKey = "key" };
        private readonly List<HttpRequest> _sent = new();

        private void Answers(string content, HttpStatusCode status = HttpStatusCode.OK)
        {
            _sent.Clear();
            Mocker.GetMock<IHttpClient>().Setup(c => c.ExecuteAsync(It.IsAny<HttpRequest>())).Returns((HttpRequest request) =>
            {
                _sent.Add(request);
                var response = new HttpResponse(request, new HttpHeader(), new CookieCollection(), content, statusCode: status);
                return response.HasHttpError ? throw new HttpException(request, response) : Task.FromResult(response);
            });
        }

        [Test]
        public async Task a_search_goes_out_as_bazarr_takes_it()
        {
            Answers(string.Empty, HttpStatusCode.NoContent);

            await Subject.SearchAsync(_settings, new BazarrVideo(1, 11), "ja", SubtitleKind.Sdh);
            await Subject.SearchAsync(_settings, new BazarrVideo(5, null), "en", SubtitleKind.Forced);

            _sent.Select(r => r.Method).Should().AllBeEquivalentTo(HttpMethod.Patch);
            _sent.Select(r => r.Url.FullUri).Should().Equal(
                "http://bazarr:6767/base/api/episodes/subtitles?seriesid=1&episodeid=11&language=ja&hi=true&forced=false",
                "http://bazarr:6767/base/api/movies/subtitles?radarrid=5&language=en&hi=false&forced=true");
            _sent[0].Headers["X-API-KEY"].Should().Be("key");
        }

        [Test]
        public async Task titles_history_and_jobs_read_as_bazarr_sends_them()
        {
            Answers("""{"data":[{"title":"Severance","tvdbId":371980,"profileId":null}]}""");
            (await Subject.TitleAsync(_settings, ContentType.Tv, 1)).Should().Be(new BazarrTitle("Severance", "371980", false));

            Answers("""{"data":[],"total":0}""");
            (await Subject.TitleAsync(_settings, ContentType.Movie, 1)).Should().BeNull();
            (await Subject.HistoryAsync(_settings, new BazarrVideo(1, 11))).Should().Be(new BazarrHistory(0, null));

            Answers("""{"data":[{"language":{"name":"Japanese","code2":"ja","hi":false}}],"total":6}""");
            (await Subject.HistoryAsync(_settings, new BazarrVideo(1, null))).Should().Be(new BazarrHistory(6, "ja"));

            Answers("""{"data":[{"job_id":3,"job_name":"Searching EN for X","status":"running"},{"job_id":2,"job_name":"Searched EN for X","status":"completed"},{"job_id":1,"job_name":"Searching EN for X","status":"failed"}]}""");
            (await Subject.JobsAsync(_settings)).Should().Equal(
                new BazarrJob(3, "Searching EN for X", false, false),
                new BazarrJob(2, "Searched EN for X", true, false),
                new BazarrJob(1, "Searching EN for X", true, true));
        }

        [Test]
        public async Task failures_say_what_went_wrong()
        {
            Answers("no", HttpStatusCode.Unauthorized);
            await Subject.Invoking(s => s.VersionAsync(_settings)).Should().ThrowAsync<SubtitleKeyException>();

            Answers("<html>");
            (await Subject.Invoking(s => s.VersionAsync(_settings)).Should().ThrowAsync<SubtitleException>()).WithMessage("*not as Bazarr does*");

            Answers("oops", HttpStatusCode.InternalServerError);
            (await Subject.Invoking(s => s.VersionAsync(_settings)).Should().ThrowAsync<SubtitleException>()).WithMessage("*error 500*");
        }
    }

    [TestFixture]
    public class SubtitleAppFactoryFixture : CoreTest<SubtitleAppFactory>
    {
        [Test]
        public void one_app_at_a_time_and_connecting_it_is_recorded()
        {
            var stored = new List<SubtitleAppDefinition>();
            Mocker.SetConstant<IEnumerable<ISubtitleApp>>(new ISubtitleApp[] { new Bazarr(Mocker.GetMock<IBazarrApi>().Object) });
            Mocker.GetMock<ISubtitleAppRepository>().Setup(r => r.All()).Returns(() => stored);
            Mocker.GetMock<ISubtitleAppRepository>().Setup(r => r.Insert(It.IsAny<SubtitleAppDefinition>())).Returns((SubtitleAppDefinition d) =>
            {
                stored.Add(d);
                return d;
            });

            SubtitleAppDefinition Form() => new() { Name = "Bazarr", Implementation = nameof(Bazarr), Settings = new BazarrSettings() };

            Subject.Create(Form());
            Mocker.GetMock<IAuditService>().Verify(a => a.Record(It.IsAny<Actor>(), "subtitleapp.connect", "subtitleapp", It.IsAny<string>(), "Bazarr"), Times.Once());

            Subject.Invoking(s => s.Create(Form())).Should().Throw<ValidationException>().Which.Errors.Single().ErrorMessage.Should().Be(SubtitleText.AlreadyConnected);
        }
    }
}
