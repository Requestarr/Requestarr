using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Backends;
using Requestarr.Core.Library;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Library
{
    // The titles /replace, /upgrade and /subtitles list: kept, answered at once whatever the apps are doing, and in order.
    [TestFixture]
    public class LibraryTitlesFixture : DbTest<SavedLibraryRepository, SavedLibrary>
    {
        private static readonly BackendInstance Shows = App(1, BackendImplementations.Sonarr);
        private static readonly BackendInstance Movies = App(2, BackendImplementations.Radarr);

        private readonly Dictionary<int, Func<Task<List<LibraryTitle>>>> _apps = new();
        private readonly List<BackendInstance> _instances = new();
        private DateTime _now;
        private LibraryTitles _titles;

        private ILibraryPicker Picker => new LibraryPicker(Mocker.GetMock<IBackendService>().Object, Mocker.GetMock<IUserMediaAccessRepository>().Object, _titles);

        [SetUp]
        public void AShowAndMoviesOfOneName()
        {
            _now = DateTime.UtcNow;
            _instances.Clear();
            _instances.AddRange(new[] { Shows, Movies });
            Has(Shows, Title(1, "Harry Potter", 2026));
            Has(Movies, Title(1, "Harry Potter and the Sorcerer's Stone", 2001), Title(2, "The Making of Harry Potter", 2012), Title(3, "Dune", 2021));

            var backends = Mocker.GetMock<IBackendService>();
            backends.Setup(b => b.All()).Returns(() => _instances.ToList());
            backends.Setup(b => b.EverConnected(It.IsAny<ContentType>())).Returns(true);
            backends.Setup(b => b.ApiFor(It.IsAny<BackendInstance>())).Returns((BackendInstance i) =>
            {
                var api = new Mock<IBackendApi>();
                api.Setup(a => a.GetLibraryAsync(It.IsAny<BackendSettings>())).Returns(() => _apps[i.Id]());
                return api.Object;
            });
            Start();
        }

        private static BackendInstance App(int id, string implementation) =>
            new() { Id = id, Name = implementation, Implementation = implementation, Enable = true, FirstConnected = DateTime.UtcNow, Settings = new BackendSettings() };

        private static LibraryTitle Title(int id, string title, int year) =>
            new(id, title, year, null, null, true, Array.Empty<int>(), Array.Empty<int>(), "http://poster");

        private void Has(BackendInstance app, params LibraryTitle[] titles) => _apps[app.Id] = () => Task.FromResult(titles.ToList());

        private void Hangs(BackendInstance app) => _apps[app.Id] = () => new TaskCompletionSource<List<LibraryTitle>>().Task;

        private void IsDown(BackendInstance app) => _apps[app.Id] = () => throw new BackendException("Down");

        // Requestarr started (again).
        private void Start() => _titles = new LibraryTitles(Mocker.GetMock<IBackendService>().Object, Subject, Mocker.GetMock<IEventAggregator>().Object, TestLogger)
        {
            Clock = () => _now,
            FirstWait = TimeSpan.FromMilliseconds(300),
            LatestWait = TimeSpan.FromMilliseconds(300)
        };

        private async Task<List<string>> List(string typed) => (await Picker.TitleChoicesAsync(new RequestarrUser(), true, typed, true)).Select(c => c.Name).ToList();

        private async Task<List<string>> Sent(string typed) => (await Picker.TitlesSentAsync(new RequestarrUser(), true, typed, true)).Select(c => c.Name).ToList();

        [Test]
        public async Task what_was_typed_comes_first_then_what_starts_with_it_then_the_rest()
        {
            (await List("harry potter")).Should().Equal("Harry Potter (2026) · show", "Harry Potter and the Sorcerer's Stone (2001) · movie", "The Making of Harry Potter (2012) · movie");
            (await List("Harry Potter (2026) · show")).Should().Equal("Harry Potter (2026) · show");
            (await List("sorcerer’s")).Should().ContainSingle("a phone types a curly apostrophe");
        }

        [Test]
        public async Task a_show_is_never_pushed_out_by_its_movies()
        {
            Has(Shows, Title(1, "Zoo of Harry Potter", 2026));
            Has(Movies, Enumerable.Range(1, 40).Select(n => Title(n, $"Harry Potter {n}", 2001)).ToArray());

            var listed = await List("harry potter");

            listed.Should().HaveCount(25);
            listed[^1].Should().Be("Zoo of Harry Potter (2026) · show");
        }

        [Test]
        public async Task a_slow_or_unreachable_app_shows_what_it_had()
        {
            await List("harry");
            Hangs(Shows);
            IsDown(Movies);
            _now += LibraryTitles.FreshFor;

            (await List("harry potter")).Should().HaveCount(3);
            (await Sent("harry potter")).Should().HaveCount(3);
        }

        [Test]
        public async Task one_slow_app_doesnt_hide_the_others_before_its_first_answer()
        {
            Hangs(Shows);

            (await List("harry potter")).Should().HaveCount(2);
        }

        [Test]
        public async Task the_list_is_there_right_after_a_start_with_every_app_down()
        {
            await List("harry");
            Subject.All().Should().HaveCount(2).And.OnlyContain(l => !l.Titles.Contains("poster"));
            IsDown(Shows);
            IsDown(Movies);
            Start();

            (await List("harry potter")).Should().HaveCount(3);
        }

        [Test]
        public async Task a_title_that_came_or_went_is_right_for_a_title_sent_as_typed()
        {
            await List("dune");
            Has(Movies, Title(4, "Dune: Part Two", 2024));
            (await Sent("dune")).Should().Equal("Dune (2021) · movie");
            _now += LibraryTitles.FreshFor;

            (await Sent("dune")).Should().Equal("Dune: Part Two (2024) · movie");
        }

        [Test]
        public async Task what_an_app_reports_is_read_soon()
        {
            await List("dune");
            Has(Movies, Title(4, "Dune: Part Two", 2024));
            _titles.SoonAfter = TimeSpan.Zero;
            _titles.Handle(new AppNewsEvent(Movies));

            // Open pages are told just after the titles are kept, so both are waited for.
            Func<Task> listed = async () =>
            {
                (await List("dune")).Should().Equal("Dune: Part Two (2024) · movie");
                Mocker.GetMock<IEventAggregator>().Verify(e => e.PublishEvent(new LibraryChangedEvent()), Times.Exactly(3), "open pages ask again after each app's first reading and the change");
            };
            await listed.Should().NotThrowAfterAsync(TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(20));
        }

        [Test]
        public async Task a_connection_never_read_says_so_until_it_is()
        {
            Hangs(Movies);

            var known = await _titles.KnownAsync(new[] { Movies, Shows });

            known.Select(l => l.IsRead).Should().Equal(false, true);
        }

        [Test]
        public async Task a_removed_connections_titles_go()
        {
            await List("harry");
            _instances.Remove(Movies);

            _titles.HandleAsync(new ApplicationStartedEvent());

            Subject.All().Select(l => l.BackendId).Should().Equal(Shows.Id);
            (await List("harry")).Should().ContainSingle();
        }
    }
}
