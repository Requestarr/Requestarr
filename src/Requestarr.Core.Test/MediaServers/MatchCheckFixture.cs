using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.MediaServers
{
    // A requested title's match on the media server is looked at from the moment its file is new until it has settled, and
    // no longer than two days.
    [TestFixture]
    public class MatchCheckFixture : DbTest<MatchCheck, PendingMatch>
    {
        private const int Radarr = 1;
        private const int Movie = 7;

        private Mock<IMediaServer> _plex;
        private Mock<IBackendApi> _api;
        private MediaServerDefinition _definition;
        private DateTime _now;

        [SetUp]
        public void Setup()
        {
            _now = new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
            _plex = new Mock<IMediaServer>();
            _definition = new MediaServerDefinition { Id = 3, Name = "Plex", Enable = true };
            var instance = new BackendInstance { Id = Radarr, Name = "Radarr" };
            _api = new Mock<IBackendApi>();
            _api.Setup(a => a.GetItemAsync(It.IsAny<BackendSettings>(), Movie))
                .ReturnsAsync(new MediaLookupResult { Title = "Runner", Year = 2026, TmdbId = 1377237, ImdbId = "tt31349844", Path = "/data/movies/Runner (2026) {tmdb-1377237}/" });
            _api.Setup(a => a.GetFilesAsync(It.IsAny<BackendSettings>(), Movie)).ReturnsAsync(new List<LibraryFile>
            {
                new(1, new JObject()) { Path = "/data/movies/Runner (2026) {tmdb-1377237}/old.mkv" },
                new(2, new JObject()) { Path = "/data/movies/Runner (2026) {tmdb-1377237}/new.mkv" }
            });

            Mocker.SetConstant<IPendingMatchRepository>(Mocker.Resolve<PendingMatchRepository>());
            Mocker.GetMock<IBackendService>().Setup(b => b.Find(Radarr)).Returns(instance);
            Mocker.GetMock<IBackendService>().Setup(b => b.ApiFor(instance)).Returns(_api.Object);
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition> { _definition });
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.GetInstance(_definition)).Returns(_plex.Object);
            Mocker.GetMock<IRequestRepository>().Setup(r => r.WithStatus(RequestStatus.Approved)).Returns(new List<Request>());
            Mocker.GetMock<IRequestRepository>().Setup(r => r.WithStatus(RequestStatus.Available))
                .Returns(new List<Request> { new() { BackendId = Radarr, ExternalItemId = Movie, OwnerUserId = 1 } });
            Subject.Clock = () => _now;
        }

        [Test]
        public async Task the_newest_file_is_asked_about_by_its_own_ids_and_a_correction_is_in_the_audit_log()
        {
            Answers(MatchState.Corrected);
            Subject.Queue(ContentType.Movie, Radarr, Movie);

            await Subject.CheckAsync();

            _plex.Verify(
                p => p.CheckMatch(
                    It.Is<MediaServerTitle>(t => t.Title == "Runner" && t.Ids.SequenceEqual(new[] { "tmdb://1377237", "imdb://tt31349844" })),
                    "Runner (2026) {tmdb-1377237}/new.mkv"),
                Times.Once());
            Mocker.GetMock<IAuditService>().Verify(a => a.Record(It.IsAny<Actor>(), MatchCheck.CorrectedAction, "mediaserver", "3", It.IsAny<string>()), Times.Once());
            AllStoredModels.Should().ContainSingle("Plex can still change its mind");
        }

        [Test]
        public async Task a_right_match_is_looked_at_until_it_has_settled()
        {
            Answers(MatchState.Right);
            Subject.Queue(ContentType.Movie, Radarr, Movie);

            await Subject.CheckAsync();
            AllStoredModels.Should().ContainSingle();

            _now += MatchCheck.SettledAfter;
            await Subject.CheckAsync();
            AllStoredModels.Should().BeEmpty();
        }

        [Test]
        public async Task a_file_that_never_shows_up_is_given_up_on()
        {
            Answers(MatchState.NotThere);
            Subject.Queue(ContentType.Movie, Radarr, Movie);

            _now += MatchCheck.GiveUpAfter + TimeSpan.FromMinutes(1);
            await Subject.CheckAsync();

            AllStoredModels.Should().BeEmpty();
            _plex.Verify(p => p.CheckMatch(It.IsAny<MediaServerTitle>(), It.IsAny<string>()), Times.Never());
        }

        // The folder was changed in the app and the file not moved yet; the title after it is still looked at.
        [Test]
        public async Task a_file_outside_its_titles_folder_is_waited_for()
        {
            _api.Setup(a => a.GetFilesAsync(It.IsAny<BackendSettings>(), Movie)).ReturnsAsync(new List<LibraryFile> { new(3, new JObject()) { Path = "/old/a.mkv" } });
            Answers(MatchState.Right);
            Subject.Queue(ContentType.Movie, Radarr, Movie);

            await Subject.CheckAsync();

            AllStoredModels.Should().ContainSingle();
            _plex.Verify(p => p.CheckMatch(It.IsAny<MediaServerTitle>(), It.IsAny<string>()), Times.Never());
        }

        [Test]
        public async Task a_server_that_does_not_answer_is_asked_again()
        {
            _plex.Setup(p => p.CheckMatch(It.IsAny<MediaServerTitle>(), It.IsAny<string>())).Throws(new MediaServerException("away"));
            Subject.Queue(ContentType.Movie, Radarr, Movie);

            _now += MatchCheck.SettledAfter;
            await Subject.CheckAsync();

            AllStoredModels.Should().ContainSingle();
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void a_title_nobody_requested_or_no_server_is_never_looked_at()
        {
            Subject.Queue(ContentType.Movie, Radarr, Movie + 1);
            _definition.Enable = false;
            Subject.Queue(ContentType.Movie, Radarr, Movie);

            AllStoredModels.Should().BeEmpty();
        }

        private void Answers(MatchState state) => _plex.Setup(p => p.CheckMatch(It.IsAny<MediaServerTitle>(), It.IsAny<string>())).Returns(state);
    }
}
