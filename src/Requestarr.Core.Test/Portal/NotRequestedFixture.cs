using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.Library;
using Requestarr.Core.Music;
using Requestarr.Core.Portal;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Portal
{
    // Requests, then Not requested: what's in the libraries that no active request covers.
    [TestFixture]
    public class NotRequestedFixture : MusicScenario
    {
        private static readonly DateTime Added = new(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);

        private readonly Dictionary<int, List<LibraryTitle>> _libraries = new();

        private PortalNotRequested Subject { get; set; }

        private int MoviesId => Instance("Radarr").Id;

        [SetUp]
        public void ThreeLibraries()
        {
            _libraries.Clear();
            _libraries[MoviesId] = new List<LibraryTitle> { Title(1, "Dune", 2021, 5_000) with { TmdbId = 438631 }, Title(2, "Arrival", 2016, null) with { TmdbId = 329865 } };
            _libraries[Instance("Radarr 4K").Id] = new List<LibraryTitle> { Title(1, "Dune", 2021, 9_000) with { TmdbId = 438631 } };
            _libraries[Instance("Sonarr").Id] = new List<LibraryTitle> { Title(7, "Severance", 2022, 0) with { TvdbId = Severance } };
            _libraries[Instance("Lidarr").Id] = new List<LibraryTitle> { Title(3, "Radiohead", null, 700) with { MusicBrainzId = ArtistId.ToUpperInvariant() } };

            var titles = Mocker.GetMock<ILibraryTitles>();
            titles.Setup(t => t.KnownAsync(It.IsAny<IReadOnlyCollection<BackendInstance>>()))
                .ReturnsAsync((IReadOnlyCollection<BackendInstance> asked) => asked.Select(i => new KnownLibrary(i, _libraries.GetValueOrDefault(i.Id) ?? new List<LibraryTitle>(), _libraries.ContainsKey(i.Id))).ToList());
            Subject = new PortalNotRequested(Mocker.Resolve<IBackendService>(), titles.Object, RequestStore, Mocker.Resolve<IMusicKeyService>());
        }

        private static LibraryTitle Title(int id, string title, int? year, long? size) =>
            new(id, title, year, null, null, size != null, Array.Empty<int>(), Array.Empty<int>(), null) { Added = Added, Size = size ?? 0 };

        private Request Requested(string instance, ContentType type, RequestStatus status = RequestStatus.Available) =>
            RequestStore.Insert(new Request { Title = "Requested", ContentType = type, BackendId = Instance(instance).Id, Status = status, TmdbId = 438631, TvdbId = Severance, ArtistKey = Mocker.Resolve<IMusicKeyService>().KeyFor(ArtistId) });

        private async Task<List<string>> LeftAsync(ContentType? type = null) => (await Subject.TitlesAsync(type)).Titles.Select(t => $"{t.Instance}: {t.Title}").ToList();

        [Test]
        public async Task every_title_is_listed_with_where_it_is_and_what_has_come_in()
        {
            var titles = (await Subject.TitlesAsync(null)).Titles;

            titles.Should().HaveCount(5);
            titles.Single(t => t.Instance == "Radarr" && t.ItemId == 1).Should().Be(new PortalNotRequestedTitle(MoviesId, 1, "Radarr", ContentType.Movie, "Dune (2021)", 5_000, Added));
            titles.Single(t => t.Title == "Arrival (2016)").Downloaded.Should().BeNull("nothing has come in");
            titles.Single(t => t.Title == "Severance (2022)").Downloaded.Should().Be(0, "something has, and the app hasn't said how much");
            (await LeftAsync(ContentType.Music)).Should().Equal("Lidarr: Radiohead");
        }

        [Test]
        public async Task a_title_someone_requested_leaves_the_list_and_only_on_its_own_app()
        {
            Requested("Radarr", ContentType.Movie);
            Requested("Sonarr", ContentType.Tv, RequestStatus.Pending);
            Requested("Lidarr", ContentType.Music, RequestStatus.Approved);

            (await LeftAsync()).Should().BeEquivalentTo("Radarr: Arrival (2016)", "Radarr 4K: Dune (2021)");
        }

        [Test]
        public async Task a_request_that_ended_covers_nothing()
        {
            Requested("Radarr", ContentType.Movie, RequestStatus.Denied);

            (await LeftAsync(ContentType.Movie)).Should().Contain("Radarr: Dune (2021)");
        }

        [Test]
        public async Task a_library_never_read_is_named_so_the_list_isnt_taken_for_complete()
        {
            _libraries.Remove(MoviesId);

            (await Subject.TitlesAsync(null)).StillReading.Should().Equal("Radarr");
            (await Subject.TitlesAsync(ContentType.Tv)).StillReading.Should().BeEmpty();
        }

        [Test]
        public async Task thousands_of_titles_are_there_at_once_in_the_order_asked_for()
        {
            _libraries[MoviesId] = Enumerable.Range(1, 20_000).Select(i => Title(i, $"Movie {i:D5}", 2000, i) with { TmdbId = i }).ToList();
            RequestStore.InsertMany(Enumerable.Range(1, 500).Select(i => new Request { Title = "Requested", ContentType = ContentType.Movie, BackendId = MoviesId, Status = RequestStatus.Available, TmdbId = i }).ToList());
            await Subject.TitlesAsync(ContentType.Movie);

            var watch = Stopwatch.StartNew();
            var page = PortalPaging.Of((await Subject.TitlesAsync(ContentType.Movie)).Titles, new PortalPageRequest(1, 25, "downloaded", true), PortalSorts.NotRequested);

            page.TotalRecords.Should().Be(19_501);
            page.Records[0].Title.Should().Be("Movie 20000 (2000)");
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
        }
    }
}
