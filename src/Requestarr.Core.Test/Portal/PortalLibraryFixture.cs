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
using Requestarr.Core.Portal;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.Portal
{
    // The page of a title in a library that nobody requested: what there is of it, and what the media server shows.
    [TestFixture]
    public class PortalLibraryFixture : FeedScenario
    {
        private const string Folder = $"{FakePlexServer.Tv}/Severance (2022)/Season 1";
        private const int NotThere = 999;

        private int _series;
        private FakePlexServer _plex;

        private PortalLibrary Subject => Mocker.Resolve<PortalLibrary>();

        private int SonarrId => Instance("Sonarr").Id;

        [SetUp]
        public void SeveranceInTheLibrary()
        {
            Mocker.SetConstant<IPortalQueries>(Mocker.Resolve<PortalQueries>());
            _series = Sonarr.AddToLibrary(Severance);
            Sonarr.Catalog.Single(c => c.TvdbId == Severance).Path = "/data/tv/Severance (2022)";
            Sonarr.Season(_series, 1, aired: 3, withFiles: 3);
            Sonarr.FilesOf[_series] = new[] { "WEBDL-1080p", "HDTV-720p", "WEBDL-1080p" }
                .Select((quality, i) => new LibraryFile(i + 1, new JObject { ["name"] = quality }) { Path = $"/data/tv/Severance (2022)/Season 1/e{i + 1}.mkv", SeasonNumber = 1, Size = 100 }).ToList();

            _plex = new FakePlexServer();
            _plex.Items.Add(new PlexItem("5", "Severance", 2022, new[] { $"tvdb://{Severance}" }));

            foreach (var file in new[] { "e1", "e2", "e3" }.Select(e => $"{Folder}/{e}.mkv"))
            {
                _plex.Disk[file] = true;
                _plex.Under[file] = "5";
            }

            var plex = new MediaServerDefinition { Id = 3, Name = "Plex", Implementation = "Plex", Enable = true, Settings = new PlexSettings { AuthToken = "token", Url = "http://plex" } };
            var factory = Mocker.GetMock<IMediaServerFactory>();
            factory.Setup(f => f.All()).Returns(new List<MediaServerDefinition> { plex });
            factory.Setup(f => f.GetInstance(plex)).Returns(new Plex(Mocker.GetMock<IPlexTv>().Object, _plex, TestLogger) { Definition = plex });
        }

        private async Task<MediaServerLook> LookAsync() => (await Subject.ServerLookAsync(SonarrId, _series)).Look;

        [Test]
        public async Task it_says_what_has_come_in()
        {
            var page = (await Subject.PageAsync(SonarrId, _series)).Value;

            page.Label.Should().Be("Severance (2022)");
            page.Instance.Should().Be(Instance("Sonarr").Name);
            page.Server.Should().Be("Plex");
            page.RequestId.Should().BeNull();
            page.Downloaded.Should().BeEquivalentTo(new PortalDownloaded("WEBDL-1080p", true, 300, new[] { 1 }, 0, 3));
        }

        [Test]
        public async Task nothing_yet_is_no_download_and_nothing_to_ask_the_server_about()
        {
            Sonarr.FilesOf.Clear();

            (await Subject.PageAsync(SonarrId, _series)).Value.Downloaded.Should().BeNull();
            (await LookAsync()).Should().BeNull();
        }

        [Test]
        public async Task a_title_requested_since_goes_to_its_request()
        {
            var request = RequestStore.Insert(new Request { Title = "Severance", Year = 2022, ContentType = ContentType.Tv, TvdbId = Severance, BackendId = SonarrId, ExternalItemId = _series, Status = RequestStatus.Approved });

            (await Subject.PageAsync(SonarrId, _series)).Value.RequestId.Should().Be(request.Id);
        }

        [Test]
        public async Task a_title_or_connection_that_is_gone_has_no_page_and_an_app_out_of_reach_says_so()
        {
            (await Subject.PageAsync(SonarrId, NotThere)).Should().BeEquivalentTo(new { Value = (PortalLibraryPage)null, Error = (string)null });
            (await Subject.PageAsync(NotThere, _series)).Value.Should().BeNull();

            Sonarr.Unreachable = true;

            (await Subject.PageAsync(SonarrId, _series)).Error.Should().NotBeNullOrEmpty();
            (await Subject.ServerLookAsync(SonarrId, _series)).Problem.Should().Contain(Instance("Sonarr").Name);
            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public async Task the_server_shows_it_right_in_part_or_not_at_all()
        {
            (await LookAsync()).Should().Be(new MediaServerLook(ShownState.Right));

            _plex.Under.Remove($"{Folder}/e2.mkv");
            var partly = await LookAsync();
            (partly.State, partly.Missing).Should().Be((ShownState.SomeMissing, 1));

            _plex.Under.Clear();
            (await LookAsync()).State.Should().Be(ShownState.Missing);
            _plex.Did.Should().BeEmpty("looking changes nothing");
        }

        [Test]
        public async Task the_server_shows_it_as_another_title()
        {
            _plex.Items[0] = new PlexItem("5", "Severance at Home", 2020, new[] { "tvdb://1" });

            (await LookAsync()).Should().BeEquivalentTo(new { State = ShownState.AsAnother, As = "Severance at Home (2020)" });
        }

        [Test]
        public async Task two_folders_of_the_same_name_cant_say()
        {
            _plex.TvFolders.Add("/plex/more");
            _plex.Disk["/plex/more/Severance (2022)/Season 1/e1.mkv"] = true;
            _plex.Disk["/plex/more/Severance (2022)/Season 1/e2.mkv"] = true;
            _plex.Disk["/plex/more/Severance (2022)/Season 1/e3.mkv"] = true;

            (await Subject.ServerLookAsync(SonarrId, _series)).Should().Be(new PortalServerLook(null, MediaServerText.LookTwoFolders));
        }

        [Test]
        public async Task a_server_out_of_reach_cant_say()
        {
            _plex.IsDown = true;

            (await Subject.ServerLookAsync(SonarrId, _series)).Should().Be(new PortalServerLook(null, MediaServerText.LookUnreachable));
            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public async Task an_open_removal_is_on_the_page_until_it_ends()
        {
            var removals = Mocker.Resolve<IRemovalProposalRepository>();
            var removal = removals.Insert(new RemovalProposal { Title = "Severance", ContentType = ContentType.Tv, BackendId = SonarrId, ExternalItemId = _series, Seasons = new List<int>(), Status = RemovalStatus.Voting });

            (await Subject.PageAsync(SonarrId, _series)).Value.OpenRemoval.Id.Should().Be(removal.Id);

            removal.Status = RemovalStatus.Kept;
            removals.Update(removal);
            (await Subject.PageAsync(SonarrId, _series)).Value.OpenRemoval.Should().BeNull();
        }

        [Test]
        public async Task fix_in_plex_is_asked_for_by_the_title_and_not_for_a_connection_that_is_gone()
        {
            var admin = Actor.Web("owner");
            var fixes = new Mock<IMediaServerFixes>();
            fixes.Setup(f => f.AskAsync(admin, ContentType.Tv, SonarrId, _series)).ReturnsAsync(ServiceResult.Ok("Fixing"));
            var fix = new PortalMediaServerFix(RequestStore, fixes.Object, Mocker.Resolve<IBackendService>());

            (await fix.StartAsync(NotThere, _series, admin)).Success.Should().BeFalse();
            (await fix.StartAsync(SonarrId, _series, admin)).Success.Should().BeTrue();
        }
    }
}
