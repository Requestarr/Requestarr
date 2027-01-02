using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using FluentValidation;
using Moq;
using NUnit.Framework;
using Requestarr.Core.Audit;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.MediaServers
{
    [TestFixture]
    public class PlexFixture : CoreTest<Plex>
    {
        private const string ServerId = "abc123";
        private const string Address = "http://plex:32400";

        private PlexSettings _settings;

        [SetUp]
        public void Setup()
        {
            _settings = new PlexSettings { AuthToken = "token", ServerId = ServerId };
            Subject.Definition = new MediaServerDefinition { Name = "Plex", Implementation = "Plex", Settings = _settings };

            Mocker.GetMock<IPlexTv>().Setup(t => t.Servers("token"))
                .Returns(new[] { new PlexServerChoice(ServerId, "Home", Address) });
            Mocker.GetMock<IPlexServerApi>().Setup(s => s.Identity(Address)).Returns(ServerId);
        }

        // Default: the connection's setting. Remembered: what someone back from a suspension had.
        [TestCase(false, null, false)]
        [TestCase(true, null, true)]
        [TestCase(true, false, false)]
        [TestCase(false, true, true)]
        public void someone_new_can_download_only_when_the_connection_or_what_they_had_says_so(bool allowed, bool? remembered, bool expected)
        {
            _settings.AllowDownloads = allowed;
            Mocker.GetMock<IPlexTv>().Setup(t => t.SectionIds("token", ServerId)).Returns(new Dictionary<string, int> { ["1"] = 101 });

            Subject.Share("alice", null, new[] { "1" }, remembered);

            Mocker.GetMock<IPlexTv>().Verify(t => t.Invite("token", ServerId, "alice", It.IsAny<IReadOnlyCollection<int>>(), expected), Times.Once());
        }

        [Test]
        public void downloads_are_off_for_new_people_until_the_admin_allows_them() => new PlexSettings().AllowDownloads.Should().BeFalse();

        [Test]
        public void test_passes_when_the_server_picked_answers_at_its_address_and_takes_the_sign_in()
        {
            Subject.Test().IsValid.Should().BeTrue();

            Mocker.GetMock<IPlexServerApi>().Verify(s => s.Sections(Address, "token"), Times.Once());
        }

        [Test]
        public void the_setup_steps_name_the_libraries_given_as_plex_names_them_now()
        {
            _settings.Libraries = new List<PlexLibrary> { new() { Key = "1", Title = "Old name", Type = ContentType.Movie }, new() { Key = "3", Title = "Music", Type = ContentType.Music } };
            Mocker.GetMock<IPlexServerApi>().Setup(s => s.Sections(Address, "token"))
                .Returns(new[] { new PlexSection("1", "Films", "movie"), new PlexSection("2", "TV Shows", "show"), new PlexSection("3", "Music", "artist"), new PlexSection("4", "Photos", "photo") });

            var one = Subject.Setup(new[] { "1" });
            one.Steps.Should().Contain("puts our movies up front").And.Contain("Find Films, open the three dots");
            one.Links.Select(l => l.Url).Should().Equal("https://app.plex.tv/desktop/#!/settings/online-media-sources", "https://app.plex.tv/desktop/");

            Subject.Setup(new[] { "1", "2", "3" }).Steps.Should().Contain("puts our movies, TV and music up front").And.Contain("Find Films, TV Shows and Music, open");
            Subject.Setup(new[] { "4" }).Steps.Should().Contain("puts our libraries up front").And.Contain("Find Photos,");
            Subject.Setup(System.Array.Empty<string>()).Steps.Should().Contain("Find our libraries,");

            Mocker.GetMock<IPlexServerApi>().Setup(s => s.Sections(Address, "token")).Throws(new MediaServerException("away"));
            Subject.Setup(new[] { "1", "3" }).Steps.Should().Contain("Find Old name and Music,");
        }

        [TestCase(true, true, true)]
        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        public void versions_show_with_editions_on_and_plex_pass_on_the_account(bool editions, bool plexPass, bool expected)
        {
            _settings.Editions = editions;
            Mocker.GetMock<IPlexTv>().Setup(t => t.HasPlexPass("token")).Returns(plexPass);

            Subject.Test().IsValid.Should().BeTrue();

            _settings.PlexPass.Should().Be(plexPass, "a save keeps what the test read");
            Subject.ShowsEditions.Should().Be(expected);
            Subject.RequestAction(MediaServerActions.PlexPass, new Dictionary<string, string>())
                .Should().BeEquivalentTo(new { options = new[] { new { hasPlexPass = plexPass } } });
        }

        [TestCase(true, false, true)]
        [TestCase(true, true, false)]
        public void a_plex_pass_that_lapsed_is_noticed(bool had, bool has, bool expected)
        {
            _settings.PlexPass = had;
            Mocker.GetMock<IPlexTv>().Setup(t => t.HasPlexPass("token")).Returns(has);

            Subject.CheckEditions().Should().Be(expected);
            _settings.PlexPass.Should().Be(has);
        }

        [Test]
        public void test_passes_with_plex_away_and_keeps_what_it_last_said_about_plex_pass()
        {
            _settings.PlexPass = true;
            Mocker.GetMock<IPlexTv>().Setup(t => t.HasPlexPass("token")).Throws(new MediaServerException("away"));

            Subject.Test().IsValid.Should().BeTrue();

            _settings.PlexPass.Should().BeTrue();
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void the_owner_is_the_account_signed_in_when_the_server_is_theirs()
        {
            Mocker.GetMock<IPlexTv>().Setup(t => t.Account("token")).Returns(new PlexAccount("7", "boss", "boss@example.com"));

            Subject.Owner().Should().Be(MediaServerShare.OwnedBy("7", "boss", "boss@example.com"));
        }

        // An older server gives the email, a newer one the username.
        [TestCase("boss", "boss", "")]
        [TestCase("boss@example.com", "", "boss@example.com")]
        public void the_server_says_who_owns_it_when_the_account_signed_in_doesnt(string said, string username, string email)
        {
            _settings.Url = Address;
            _settings.ServerId = "someone-elses";
            Mocker.GetMock<IPlexServerApi>().Setup(s => s.Owner(Address, "token")).Returns(said);

            Subject.Owner().Should().Be(MediaServerShare.OwnedBy(null, username, email));
            Mocker.GetMock<IPlexTv>().Verify(t => t.Account(It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void a_server_that_names_nobody_has_no_known_owner()
        {
            _settings.Url = Address;
            _settings.ServerId = "someone-elses";

            Subject.Owner().Should().BeNull();
        }

        [Test]
        public void test_asks_for_the_sign_in_first()
        {
            _settings.AuthToken = null;

            var result = Subject.Test();

            result.Errors.Single().PropertyName.Should().Be(nameof(PlexSettings.SignIn));
            result.Errors.Single().ErrorMessage.Should().Be(PlexText.SignInFirst);
        }

        [Test]
        public void test_asks_for_a_server_once_signed_in()
        {
            _settings.ServerId = null;

            Subject.Test().Errors.Single().PropertyName.Should().Be(nameof(PlexSettings.ServerId));
        }

        [Test]
        public void test_fails_when_another_server_answers_at_the_address()
        {
            _settings.Url = "http://other:32400";
            Mocker.GetMock<IPlexServerApi>().Setup(s => s.Identity("http://other:32400")).Returns("someone-else");

            var result = Subject.Test();

            result.Errors.Single().PropertyName.Should().Be(nameof(PlexSettings.Url));
            result.Errors.Single().ErrorMessage.Should().Be(MediaServerText.DifferentServer(PlexText.Name, "http://other:32400"));
        }

        [Test]
        public void test_says_why_the_server_could_not_be_reached()
        {
            Mocker.GetMock<IPlexServerApi>().Setup(s => s.Identity(Address))
                .Throws(new MediaServerException("Plex at http://plex:32400 didn't answer."));

            Subject.Test().Errors.Single().ErrorMessage.Should().Be("Plex at http://plex:32400 didn't answer.");
        }

        [Test]
        public void signing_in_starts_a_plex_pin_and_hands_its_page_to_the_browser()
        {
            var pin = new PlexPin(7, "code");
            Mocker.GetMock<IPlexTv>().Setup(t => t.CreatePin()).Returns(pin);
            Mocker.GetMock<IPlexTv>().Setup(t => t.SignInUrl(pin, "http://requestarr/oauth.html")).Returns("https://sign-in");

            var started = Subject.RequestAction(MediaServerActions.StartSignIn, new Dictionary<string, string> { ["callbackUrl"] = "http://requestarr/oauth.html" });

            started.Should().BeEquivalentTo(new { oauthUrl = "https://sign-in", pinId = 7 });
        }

        [Test]
        public void finishing_the_sign_in_fills_in_the_token()
        {
            Mocker.GetMock<IPlexTv>().Setup(t => t.TokenFor(7)).Returns("new-token");

            var finished = Subject.RequestAction(MediaServerActions.FinishSignIn, new Dictionary<string, string> { ["pinId"] = "7" });

            finished.Should().BeEquivalentTo(new { authToken = "new-token" });
        }

        [Test]
        public void a_sign_in_not_finished_in_plex_says_so_under_the_sign_in()
        {
            var act = () => Subject.RequestAction(MediaServerActions.FinishSignIn, new Dictionary<string, string> { ["pinId"] = "7" });

            act.Should().Throw<ValidationException>()
                .Which.Errors.Single().Should().Match<FluentValidation.Results.ValidationFailure>(f =>
                    f.PropertyName == nameof(PlexSettings.SignIn) && f.ErrorMessage == PlexText.SignInNotFinished);
        }

        [Test]
        public void the_server_list_is_the_accounts_servers()
        {
            var options = Subject.RequestAction(MediaServerActions.Servers, new Dictionary<string, string>());

            options.Should().BeEquivalentTo(new { options = new[] { new { value = ServerId, name = "Home", hint = Address } } });
        }

        [Test]
        public void plex_cannot_be_saved_without_a_sign_in_and_a_server()
        {
            var failures = new PlexSettings { Url = "http://plex:32400" }.Validate().Errors.ToList();

            failures.Select(f => f.PropertyName).Should().BeEquivalentTo(nameof(PlexSettings.SignIn), nameof(PlexSettings.ServerId));
        }

        [Test]
        public void an_answer_plex_tv_never_sends_says_so()
        {
            Mocker.GetMock<IPlexTv>().Setup(t => t.Servers("token")).Throws(new MediaServerException(PlexText.AccountsAnsweredOddly));

            Subject.Test().Errors.Single().ErrorMessage.Should().Be(PlexText.AccountsAnsweredOddly);
        }

        [Test]
        public void the_libraries_are_the_servers_with_what_the_admin_said_each_holds_or_a_first_guess()
        {
            _settings.Libraries = new List<PlexLibrary> { new() { Key = "2", Title = "TV Shows", Type = null } };
            Mocker.GetMock<IPlexServerApi>().Setup(s => s.Sections(Address, "token")).Returns(new[]
            {
                new PlexSection("1", "Movies", "movie"),
                new PlexSection("2", "TV Shows", "show"),
                new PlexSection("3", "Anime", "show"),
                new PlexSection("4", "Music", "artist"),
                new PlexSection("5", "Photos", "photo")
            });

            var libraries = Subject.RequestAction(MediaServerActions.Libraries, new Dictionary<string, string>());

            libraries.Should().BeEquivalentTo(new
            {
                options = new[]
                {
                    new PlexLibrary { Key = "1", Title = "Movies", Type = ContentType.Movie },
                    new PlexLibrary { Key = "2", Title = "TV Shows", Type = null },
                    new PlexLibrary { Key = "3", Title = "Anime", Type = ContentType.Tv },
                    new PlexLibrary { Key = "4", Title = "Music", Type = ContentType.Music },
                    new PlexLibrary { Key = "5", Title = "Photos", Type = null }
                }
            });
        }

        [Test]
        public void sharing_sends_plex_tv_its_own_numbers_for_the_libraries()
        {
            Mocker.GetMock<IPlexTv>().Setup(t => t.SectionIds("token", ServerId)).Returns(new Dictionary<string, int> { ["1"] = 101, ["2"] = 102 });
            Mocker.GetMock<IPlexTv>().Setup(t => t.Invite("token", ServerId, "alice", It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<bool>())).Returns("share-1");

            Subject.Share("alice", null, new[] { "1", "2" }, null).Should().Be("share-1");

            Mocker.GetMock<IPlexTv>().Verify(t => t.Invite("token", ServerId, "alice", It.Is<IReadOnlyCollection<int>>(ids => ids.SequenceEqual(new[] { 101, 102 })), false), Times.Once());
        }

        [Test]
        public void libraries_plex_tv_doesnt_list_now_fail_and_never_end_the_share_or_share_an_empty_list()
        {
            Mocker.GetMock<IPlexTv>().Setup(t => t.SectionIds("token", ServerId)).Returns(new Dictionary<string, int> { ["9"] = 109 });

            Subject.Invoking(p => p.Share("alice", "share-1", new[] { "1" }, null)).Should().Throw<MediaServerException>().WithMessage(PlexText.NoneOfTheLibraries);

            Mocker.GetMock<IPlexTv>().Verify(t => t.Unshare(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
            Mocker.GetMock<IPlexTv>().Verify(t => t.Invite(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<bool>()), Times.Never());
            Mocker.GetMock<IPlexTv>().Verify(t => t.UpdateShare(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyCollection<int>>()), Times.Never());
        }

        [Test]
        public void a_shares_libraries_are_listed_by_the_servers_own_keys()
        {
            Mocker.GetMock<IPlexTv>().Setup(t => t.SectionIds("token", ServerId)).Returns(new Dictionary<string, int> { ["1"] = 101, ["5"] = 105 });
            Mocker.GetMock<IPlexTv>().Setup(t => t.Shares("token", ServerId)).Returns(new List<MediaServerShare> { new("41", "alice", "", new[] { "105", "101", "999" }) });

            Subject.Shares().Single().Libraries.Should().Equal("5", "1");
        }

        [Test]
        public void a_share_taken_over_changes_its_libraries_and_is_never_ended()
        {
            Mocker.GetMock<IPlexTv>().Setup(t => t.SectionIds("token", ServerId)).Returns(new Dictionary<string, int> { ["1"] = 101 });
            Mocker.GetMock<IPlexTv>().Setup(t => t.UpdateShare("token", ServerId, "share-1", It.IsAny<IReadOnlyCollection<int>>())).Returns(true);

            Subject.Adopt("share-1", new[] { "1" }).Should().Be("share-1");
            Subject.Adopt("share-1", new[] { "9" }).Should().Be("share-1", "none of these is on the server: the share stays as it is");

            Mocker.GetMock<IPlexTv>().Verify(t => t.UpdateShare("token", ServerId, "share-1", It.Is<IReadOnlyCollection<int>>(ids => ids.SequenceEqual(new[] { 101 }))), Times.Once());
            Mocker.GetMock<IPlexTv>().Verify(t => t.Unshare(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
            Mocker.GetMock<IPlexTv>().Verify(t => t.Invite(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void a_refresh_reaches_the_title_with_the_same_id_in_the_libraries_of_its_kind()
        {
            var dune = new MediaServerTitle(ContentType.Movie, "Dune", 2021, new[] { "tmdb://438631" });
            Mocker.GetMock<IPlexServerApi>().Setup(s => s.Sections(Address, "token")).Returns(new[] { new PlexSection("1", "Movies", "movie"), new PlexSection("2", "TV Shows", "show") });
            Mocker.GetMock<IPlexServerApi>().Setup(s => s.Find(Address, "token", "1", "Dune")).Returns(new[]
            {
                new PlexItem("70", "Dune", 1984, new[] { "tmdb://841" }),
                new PlexItem("71", "Dune", 2021, new[] { "imdb://tt1160419", "tmdb://438631" })
            });

            Subject.Refresh(dune).Should().BeTrue();
            Mocker.GetMock<IPlexServerApi>().Verify(s => s.Refresh(Address, "token", "71"), Times.Once());
            Mocker.GetMock<IPlexServerApi>().Verify(s => s.Refresh(Address, "token", "70"), Times.Never());

            Mocker.GetMock<IPlexServerApi>().Setup(s => s.Find(Address, "token", "1", null)).Returns(Array.Empty<PlexItem>());
            Subject.Refresh(dune with { Ids = new[] { "tmdb://1" } }).Should().BeFalse("no title on the server has that ID");

            Mocker.GetMock<IPlexServerApi>().Setup(s => s.Find(Address, "token", "1", null)).Returns(new[] { new PlexItem("72", "Der Wüstenplanet", 2021, new[] { "tmdb://1" }) });
            Subject.Refresh(dune with { Ids = new[] { "tmdb://1" } }).Should().BeTrue("a title Plex names differently is found by its ID");
            Mocker.GetMock<IPlexServerApi>().Verify(s => s.Refresh(Address, "token", "72"), Times.Once());
        }

        [Test]
        public void the_address_is_the_one_typed_or_the_one_plex_gives()
        {
            Subject.AddressOf(_settings).Should().Be(Address);

            _settings.Url = " http://typed:32400 ";
            Subject.AddressOf(_settings).Should().Be("http://typed:32400");
        }
    }

    [TestFixture]
    public class MediaServerFactoryFixture : CoreTest<MediaServerFactory>
    {
        private List<MediaServerDefinition> _stored;
        private Plex _plex;

        [SetUp]
        public void Setup()
        {
            _stored = new List<MediaServerDefinition>();
            _plex = new Plex(Mocker.GetMock<IPlexTv>().Object, Mocker.GetMock<IPlexServerApi>().Object, TestLogger);

            Mocker.SetConstant<IEnumerable<IMediaServer>>(new IMediaServer[] { _plex });
            Mocker.GetMock<IServiceProvider>().Setup(c => c.GetService(typeof(Plex))).Returns(_plex);
            Mocker.GetMock<IMediaServerRepository>().Setup(r => r.All()).Returns(() => _stored);
            Mocker.GetMock<IMediaServerRepository>().Setup(r => r.Insert(It.IsAny<MediaServerDefinition>()))
                .Returns((MediaServerDefinition d) =>
                {
                    d.Id = _stored.Count + 1;
                    _stored.Add(d);
                    return d;
                });
            Mocker.GetMock<IPlexTv>().Setup(t => t.Servers("token"))
                .Returns(new[] { new PlexServerChoice("abc", "Home", "http://plex:32400") });
        }

        private static MediaServerDefinition Form() => new()
        {
            Name = "Plex",
            Implementation = nameof(Plex),
            Settings = new PlexSettings { AuthToken = "token", ServerId = "abc" }
        };

        [Test]
        public void connecting_plex_records_who_did_it_and_keeps_no_address_the_admin_left_empty()
        {
            var saved = Subject.Create(Form());

            ((PlexSettings)saved.Settings).Url.Should().BeNull();
            Mocker.GetMock<IAuditService>().Verify(a => a.Record(It.IsAny<Actor>(), "mediaserver.connect", "mediaserver", "1", "Plex"), Times.Once());
        }

        [TestCase("Plex")]
        [TestCase("plex")]
        public void a_second_plex_is_refused(string implementation)
        {
            Subject.Create(Form());
            var second = Form();
            second.Implementation = implementation;

            var act = () => Subject.Create(second);

            act.Should().Throw<ValidationException>().WithMessage($"*{MediaServerText.AlreadyConnected("Plex")}*");
        }

        [Test]
        public void media_server_buttons_show_only_for_a_connected_server_that_is_turned_on()
        {
            var connections = new MediaServerConnections(Subject);
            connections.Connected().Should().BeEmpty();

            Subject.Create(Form());
            connections.IsConnected(MediaServerProvider.Plex).Should().BeTrue();

            _stored.Single().Enable = false;
            connections.Connected().Should().BeEmpty();
        }

        [Test]
        public void versions_show_only_for_a_connected_server_that_lists_editions()
        {
            var connections = new MediaServerConnections(Subject);
            Subject.Create(Form());
            connections.ShowEditions().Should().BeFalse();

            var settings = (PlexSettings)_stored.Single().Settings;
            settings.Editions = true;
            settings.PlexPass = true;
            connections.ShowEditions().Should().BeTrue();

            _stored.Single().Enable = false;
            connections.ShowEditions().Should().BeFalse();
        }
    }
}
