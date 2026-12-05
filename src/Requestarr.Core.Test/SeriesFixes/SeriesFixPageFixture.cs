using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using Requestarr.Core.Announcements;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Qa;
using Requestarr.Core.Requests;
using Requestarr.Core.SeriesFixes;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.SeriesFixes
{
    // Settings, Series Fixes: every fix with the requests using it, and a new fix submitted for review: prefilled from the
    // release profiles on the title's tags in its app (never Requestarr's anime language ones), shown exactly as it will
    // be filed, then filed as a GitHub issue labelled series-fix, or refused with the text to copy when there's no
    // token. GitHub here is a stand-in: nothing reaches a real repository.
    [TestFixture]
    public class SeriesFixPageFixture : CoreTest<SeriesFixPage>
    {
        private const int Pokemon = 76703;
        private const int LibraryId = 12;

        private readonly BackendInstance _sonarr = new() { Id = 1, Name = "Sonarr", Implementation = BackendImplementations.Sonarr, Enable = true, Settings = new BackendSettings() };
        private readonly BackendInstance _lidarr = new() { Id = 3, Name = "Lidarr", Implementation = BackendImplementations.Lidarr, Enable = true, Settings = new BackendSettings() };
        private string _token;

        [SetUp]
        public void SetUp()
        {
            _token = "a token";
            Mocker.GetMock<ISeriesFixCatalog>().Setup(c => c.All()).Returns(new List<TitleFix>());
            Mocker.GetMock<IBackendService>().Setup(b => b.All()).Returns(new List<BackendInstance> { _sonarr, _lidarr });
            Mocker.GetMock<IBugReportSettings>().SetupGet(s => s.Token).Returns(() => _token);
            Mocker.GetMock<IBugReportSettings>().SetupGet(s => s.Repository).Returns("Requestarr/Requestarr");
            Mocker.GetMock<IReleaseEnvironment>().Setup(e => e.Shown(It.IsAny<System.Version>())).Returns("0.7.0038");
            Mocker.GetMock<IReleaseEnvironment>().SetupGet(e => e.IconSet).Returns("production");
            Mocker.GetMock<ISonarrApi>().Setup(s => s.GetLibraryAsync(_sonarr.Config)).ReturnsAsync(new List<LibraryTitle>
            {
                new(LibraryId, "Pokémon", 1997, null, Pokemon, true, new List<int>(), new List<int>(), null),
                new(13, "Andor", 2022, null, 393189, true, new List<int>(), new List<int>(), null)
            });
            Mocker.GetMock<ISonarrApi>().Setup(s => s.FindTaggedAsync(_sonarr.Config, Pokemon)).ReturnsAsync(new ItemTags(LibraryId, new List<int> { 3, 5 }));
            Mocker.GetMock<ISonarrApi>().Setup(s => s.GetReleaseProfilesAsync(_sonarr.Config)).ReturnsAsync(new List<ReleaseProfile>
            {
                new() { Name = "Owner's pokemon", Enabled = true, Required = new List<string> { "1080p" }, Ignored = new List<string> { "Horizons", "Journeys" }, Tags = new List<int> { 3 } },
                new() { Name = "Requestarr fix: Pokémon (1997)", Enabled = true, Ignored = new List<string> { "horizons" }, Tags = new List<int> { 5 } },
                new() { Name = "Requestarr: anime dub", Enabled = true, Required = new List<string> { "Dual Audio" }, Tags = new List<int> { 3 } },
                new() { Name = "Turned off", Enabled = false, Ignored = new List<string> { "Cam" }, Tags = new List<int> { 3 } },
                new() { Name = null, Enabled = true, Required = new List<string> { "WEB" }, Tags = new List<int> { 5 } },
                new() { Name = "Another show's", Enabled = true, Ignored = new List<string> { "Extras" }, Tags = new List<int> { 9 } }
            });
        }

        private static SeriesFixSubmission Submission(string name = "Pokémon (1997): no Journeys") =>
            new(1, Pokemon, name, "Keeps Pokémon Journeys episodes out.", "Sonarr matches @Journeys releases to the original series.", new List<string>(), new List<string> { "Journeys" });

        [Test]
        public async Task the_terms_come_from_the_titles_profiles_named_or_not_but_never_the_anime_language_ones()
        {
            var terms = await Subject.PrefillAsync(1, Pokemon);

            terms.MustContain.Should().Equal("1080p", "WEB");
            terms.MustNotContain.Should().Equal("Horizons", "Journeys");
        }

        [Test]
        public async Task the_library_lists_sonarr_titles_by_their_tvdb_id_with_the_year()
        {
            var titles = await Subject.LibraryAsync(1);

            titles.Should().Equal(new SeriesFixTitle(393189, "Andor (2022)"), new SeriesFixTitle(Pokemon, "Pokémon (1997)"));
            (await Subject.LibraryAsync(3)).Should().BeEmpty("Lidarr has no series fixes");
        }

        [Test]
        public async Task the_issue_holds_the_app_title_id_terms_name_description_why_and_version_and_nothing_about_the_install()
        {
            _sonarr.Config.Url = "http://192.168.1.10:8989";
            _sonarr.Config.ApiKey = "secret-key";

            var (issue, problem) = await Subject.PreviewAsync(Submission());

            problem.Should().BeNull();
            issue.Title.Should().Be("Series fix: Pokémon (1997): no Journeys (TheTVDB 76703)");
            issue.Labels.Should().Equal("series-fix");
            issue.Body.Should().Contain("**Pokémon (1997): no Journeys**\n\nKeeps Pokémon Journeys episodes out.")
                .And.Contain("| App | Sonarr |")
                .And.Contain("| Title | Pokémon (1997) |")
                .And.Contain("| TheTVDB ID | 76703 |")
                .And.Contain("| Must contain | nothing |")
                .And.Contain("| Must not contain | Journeys |")
                .And.Contain("| Requestarr | 0.7.0038 |")
                .And.Contain("Sonarr matches @​Journeys")
                .And.NotContain("192.168").And.NotContain("secret-key").And.NotContain("admin");
        }

        [Test]
        public async Task a_submission_without_a_name_or_terms_is_refused_before_anything_is_filed()
        {
            (await Subject.PreviewAsync(Submission(name: " "))).Problem.Should().Be("Give the fix a name, a description and why it's needed.");
            (await Subject.PreviewAsync(Submission() with { MustNotContain = new List<string> { " " } })).Problem.Should().Be("Add what its releases must contain or must not contain.");
        }

        [Test]
        public async Task it_is_filed_as_an_issue_for_review_and_audited()
        {
            Mocker.GetMock<IGitHubIssues>()
                .Setup(g => g.CreateAsync("Requestarr/Requestarr", "a token", It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new IssueResult(new FiledIssue(42, "https://github.com/Requestarr/Requestarr/issues/42"), null));

            var result = await Subject.SubmitAsync(Submission(), new Actor("admin"));

            result.Should().Be(ServiceResult.Ok("Filed for review: https://github.com/Requestarr/Requestarr/issues/42"));
            Mocker.GetMock<IGitHubIssues>().Verify(g => g.CreateAsync(It.IsAny<string>(), It.IsAny<string>(), "Series fix: Pokémon (1997): no Journeys (TheTVDB 76703)", It.IsAny<string>(), It.Is<IReadOnlyList<string>>(l => l.Single() == "series-fix"), It.IsAny<CancellationToken>()), Times.Once());
            Mocker.GetMock<IAuditService>().Verify(a => a.Record(It.IsAny<Actor>(), "seriesfix.submitted", "title", "76703", It.IsAny<string>()), Times.Once());
        }

        [Test]
        public async Task without_a_token_it_says_so_and_files_nothing()
        {
            _token = null;

            var result = await Subject.SubmitAsync(Submission(), new Actor("admin"));

            result.Success.Should().BeFalse();
            result.Message.Should().Be(SeriesFixText.NoToken);
            Subject.Get().CanFile.Should().BeFalse();
            Mocker.GetMock<IGitHubIssues>().VerifyNoOtherCalls();
        }

        [Test]
        public void every_fix_is_listed_with_the_requests_using_it()
        {
            var fix = new TitleFix(ContentType.Tv, Pokemon, "Pokémon (1997)", "pokemon", new List<string>(), new List<string> { "Horizons" }, "Pokémon (1997): no Horizons", "Keeps Horizons out.");
            Mocker.GetMock<ISeriesFixCatalog>().Setup(c => c.All()).Returns(new[] { fix });
            Mocker.GetMock<IRequestRepository>().Setup(r => r.ForTitle(ContentType.Tv, Pokemon)).Returns(new List<Request>
            {
                new() { Id = 7, Title = "Pokémon", Year = 1997, Status = RequestStatus.Available, AppliedFix = "Keeps Horizons out." },
                new() { Id = 8, Title = "Pokémon", Year = 1997, Status = RequestStatus.Available },
                new() { Id = 9, Title = "Pokémon", Year = 1997, Status = RequestStatus.Denied, AppliedFix = "Keeps Horizons out." }
            });

            var page = Subject.Get();

            page.Fixes.Single().Should().BeEquivalentTo(new { Name = "Pokémon (1997): no Horizons", App = "Sonarr", IdName = "TheTVDB", ExternalId = Pokemon, Added = false });
            page.Fixes.Single().Uses.Should().Equal(new SeriesFixUse(7, "Pokémon (1997)"));
            page.Connections.Should().Equal(new SeriesFixConnection(1, "Sonarr", "Sonarr"));
            page.CanFile.Should().BeTrue();
        }
    }
}
