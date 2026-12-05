using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Configuration.Events;
using NzbDrone.Core.ThingiProvider.Events;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Backends.MediaManagers;
using Requestarr.Core.Requests;
using Requestarr.Core.SeriesFixes;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.TitleSettings;
using Requestarr.Core.Users;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.SeriesFixes
{
    // A fix is built in its app (Sonarr for a show, Radarr for a movie) only when its title is requested or switched on:
    // its own tag and release profile, created once, reused after, brought back in line with the fix, and never anything
    // that isn't Requestarr's. Whether it's used is the admin's choice for the title, or else its connection's Apply series
    // fixes, or else (Global Default) the server's setting.
    [TestFixture]
    public class SeriesFixServiceFixture : CoreTest<SeriesFixService>
    {
        private const int Pokemon = 76703;
        private const int Movie = 603;
        private const int LibraryId = 99;

        private readonly BackendInstance _sonarr = new() { Id = 1, Name = "Sonarr", Implementation = BackendImplementations.Sonarr, Enable = true, Settings = new BackendSettings() };
        private readonly BackendInstance _radarr = new() { Id = 2, Name = "Radarr", Implementation = BackendImplementations.Radarr, Enable = true, Settings = new BackendSettings() };
        private readonly Dictionary<(ContentType, int), TitleSetting> _settings = new();
        private List<NamedItem> _tags;
        private List<ReleaseProfile> _profiles;
        private List<int> _itemTags;
        private List<TitleFix> _fixes;
        private bool _serverSetting;

        [SetUp]
        public void SetUp()
        {
            _serverSetting = true;
            _settings.Clear();
            _fixes = new List<TitleFix>
            {
                new(ContentType.Tv, Pokemon, "Pokémon (1997)", "pokemon", new List<string>(), new List<string> { "Horizons" }, "Pokémon (1997): no Horizons", "Keeps Horizons out."),
                new(ContentType.Movie, Movie, "The Matrix (1999)", "matrix", new List<string>(), new List<string> { "Resurrections" }, "The Matrix (1999): no sequel", "Keeps the sequel out.")
            };
            _tags = new List<NamedItem> { new(3, "pokemon") };
            _profiles = new List<ReleaseProfile> { new() { Id = 7, Name = "Owner's pokemon", Ignored = new List<string> { "Horizons" }, Tags = new List<int> { 3 } } };
            _itemTags = new List<int> { 3 };

            Mocker.GetMock<ISeriesFixCatalog>().Setup(c => c.For(It.IsAny<ContentType>(), It.IsAny<int?>()))
                .Returns((ContentType type, int? id) => _fixes.FirstOrDefault(f => f.ContentType == type && f.ExternalId == id));
            Mocker.GetMock<ISeriesFixCatalog>().Setup(c => c.All()).Returns(() => _fixes);
            Mocker.GetMock<IConfigService>().SetupGet(c => c.AutoApplySeriesFixes).Returns(() => _serverSetting);
            Mocker.GetMock<IBackendService>().Setup(b => b.All()).Returns(new List<BackendInstance> { _sonarr, _radarr });
            Mocker.GetMock<IBackendService>().Setup(b => b.Find(It.IsAny<int>())).Returns((int id) => new[] { _sonarr, _radarr }.FirstOrDefault(b => b.Id == id));
            _sonarr.Config.ApplySeriesFixes = SeriesFixDefaults.Global;
            Mocker.GetMock<IRequestRepository>().Setup(r => r.ForTitle(It.IsAny<ContentType>(), It.IsAny<int>())).Returns(new List<Request>());

            var settings = Mocker.GetMock<ITitleSettingRepository>();
            settings.Setup(r => r.For(It.IsAny<ContentType>(), It.IsAny<int>()))
                .Returns((ContentType type, int id) => _settings.GetValueOrDefault((type, id)) ?? new TitleSetting { ContentType = type, ExternalId = id });
            settings.Setup(r => r.Keep(It.IsAny<TitleSetting>())).Callback((TitleSetting s) => _settings[(s.ContentType, s.ExternalId)] = s);

            InApp(Mocker.GetMock<ISonarrApi>());
            InApp(Mocker.GetMock<IRadarrApi>());
        }

        // Both apps share one set of tags and profiles here: each test uses one of them.
        private void InApp<T>(Mock<T> app)
            where T : class, IReleaseProfileApi
        {
            app.Setup(s => s.GetTagsAsync(It.IsAny<BackendSettings>())).ReturnsAsync(() => _tags.ToList());
            app.Setup(s => s.CreateTagAsync(It.IsAny<BackendSettings>(), It.IsAny<string>())).ReturnsAsync((BackendSettings _, string label) =>
            {
                var tag = new NamedItem(10 + _tags.Count, label);
                _tags.Add(tag);
                return tag;
            });
            app.Setup(s => s.GetReleaseProfilesAsync(It.IsAny<BackendSettings>())).ReturnsAsync(() => _profiles.ToList());
            app.Setup(s => s.SaveReleaseProfileAsync(It.IsAny<BackendSettings>(), It.IsAny<ReleaseProfile>())).ReturnsAsync((BackendSettings _, ReleaseProfile p) =>
            {
                _profiles.RemoveAll(x => x.Id == p.Id && p.Id != 0);
                p.Id = p.Id == 0 ? 20 + _profiles.Count : p.Id;
                _profiles.Add(p);
                return p;
            });
            app.Setup(s => s.FindTaggedAsync(It.IsAny<BackendSettings>(), It.IsAny<int>())).ReturnsAsync(() => new ItemTags(LibraryId, _itemTags.ToList()));
            app.Setup(s => s.SetTagsAsync(It.IsAny<BackendSettings>(), LibraryId, It.IsAny<IReadOnlyCollection<int>>()))
                .Callback((BackendSettings _, int _, IReadOnlyCollection<int> tags) => _itemTags = tags.ToList())
                .Returns(Task.CompletedTask);
        }

        private int FixTag(string shortName) => _tags.Single(t => t.Name == SeriesFixNames.TagPrefix + shortName).Id;

        [Test]
        public async Task a_title_gets_its_own_tag_and_profile_once_and_the_owners_are_left_alone()
        {
            var first = await Subject.BuildAsync(_sonarr, ContentType.Tv, Pokemon);
            var second = await Subject.BuildAsync(_sonarr, ContentType.Tv, Pokemon);

            first.TagId.Should().Be(second.TagId);
            _tags.Select(t => t.Name).Should().Equal("pokemon", "requestarr-fix-pokemon");
            var ours = _profiles.Single(p => p.Name == "Requestarr fix: Pokémon (1997)");
            ours.Ignored.Should().Equal("Horizons");
            ours.Tags.Should().Equal(first.TagId);
            _profiles.Single(p => p.Id == 7).Tags.Should().Equal(3);
            Mocker.GetMock<ISonarrApi>().Verify(s => s.SaveReleaseProfileAsync(It.IsAny<BackendSettings>(), It.IsAny<ReleaseProfile>()), Times.Once());
        }

        [Test]
        public async Task a_changed_fix_brings_its_profile_back_in_line()
        {
            await Subject.BuildAsync(_sonarr, ContentType.Tv, Pokemon);
            _fixes[0] = _fixes[0] with { MustNotContain = new List<string> { "Horizons", "Journeys" } };

            await Subject.BuildAsync(_sonarr, ContentType.Tv, Pokemon);

            _profiles.Single(p => p.Name == "Requestarr fix: Pokémon (1997)").Ignored.Should().Equal("Horizons", "Journeys");
        }

        [Test]
        public async Task a_renamed_title_keeps_its_one_profile()
        {
            await Subject.BuildAsync(_sonarr, ContentType.Tv, Pokemon);
            _fixes[0] = _fixes[0] with { Title = "Pokémon" };

            await Subject.BuildAsync(_sonarr, ContentType.Tv, Pokemon);

            _profiles.Where(p => p.Name.StartsWith(SeriesFixNames.ProfilePrefix)).Select(p => p.Name).Should().Equal("Requestarr fix: Pokémon");
        }

        [Test]
        public async Task a_movie_fix_is_built_the_same_way_in_radarr()
        {
            var applied = await Subject.BuildAsync(_radarr, ContentType.Movie, Movie);

            applied.Fix.Title.Should().Be("The Matrix (1999)");
            _profiles.Single(p => p.Name == "Requestarr fix: The Matrix (1999)").Tags.Should().Equal(FixTag("matrix"));
            Mocker.GetMock<IRadarrApi>().Verify(s => s.SaveReleaseProfileAsync(It.IsAny<BackendSettings>(), It.IsAny<ReleaseProfile>()), Times.Once());
            Mocker.GetMock<ISonarrApi>().VerifyNoOtherCalls();
        }

        [Test]
        public async Task nothing_is_built_without_a_fix_in_the_wrong_app_or_when_it_is_off()
        {
            (await Subject.BuildAsync(_sonarr, ContentType.Tv, 12345)).Should().BeNull();
            (await Subject.BuildAsync(_radarr, ContentType.Tv, Pokemon)).Should().BeNull();
            _serverSetting = false;
            (await Subject.BuildAsync(_sonarr, ContentType.Tv, Pokemon)).Should().BeNull();
            _serverSetting = true;
            _settings[(ContentType.Tv, Pokemon)] = new TitleSetting { ContentType = ContentType.Tv, ExternalId = Pokemon, SeriesFix = false };
            (await Subject.BuildAsync(_sonarr, ContentType.Tv, Pokemon)).Should().BeNull();

            Mocker.GetMock<ISonarrApi>().Verify(s => s.CreateTagAsync(It.IsAny<BackendSettings>(), It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void the_titles_choice_wins_over_its_connection_and_the_connection_over_the_server_setting()
        {
            _serverSetting = false;
            Subject.StateFor(ContentType.Tv, Pokemon, _sonarr).Should().BeEquivalentTo(new { Choice = (bool?)null, ConnectionDefault = false, On = false });

            _sonarr.Config.ApplySeriesFixes = SeriesFixDefaults.On;
            Subject.StateFor(ContentType.Tv, Pokemon, _sonarr).Should().BeEquivalentTo(new { ConnectionDefault = true, On = true });

            _settings[(ContentType.Tv, Pokemon)] = new TitleSetting { ContentType = ContentType.Tv, ExternalId = Pokemon, SeriesFix = false };
            Subject.StateFor(ContentType.Tv, Pokemon, _sonarr).Should().BeEquivalentTo(new { Choice = (bool?)false, ConnectionDefault = true, On = false });
            Subject.For(ContentType.Tv, Pokemon, _sonarr).Should().BeNull();
        }

        [Test]
        public void a_connection_saved_off_takes_the_fix_off_its_titles_that_follow_it_and_their_cards_say_so()
        {
            var request = new Request { Id = 4, ContentType = ContentType.Tv, TvdbId = Pokemon, BackendId = _sonarr.Id, ExternalItemId = LibraryId, Status = RequestStatus.Available, AppliedFix = "Keeps Horizons out." };
            Mocker.GetMock<IRequestRepository>().Setup(r => r.ForTitle(ContentType.Tv, Pokemon)).Returns(new List<Request> { request });
            Subject.ApplyToLibraryAsync(_sonarr, ContentType.Tv, Pokemon, LibraryId, new List<int> { 3 }).GetAwaiter().GetResult();

            _sonarr.Config.ApplySeriesFixes = SeriesFixDefaults.Off;
            Subject.HandleAsync(new ProviderUpdatedEvent<IMediaManager>(_sonarr));

            _itemTags.Should().Equal(3);
            request.AppliedFix.Should().BeNull();
            Mocker.GetMock<IAuditService>().Verify(a => a.Record(Actor.System, "seriesfix.choice", "title", "tv:76703", "Pokémon (1997): no Horizons: brought into line with Sonarr's Apply series fixes (off in Sonarr)"), Times.Once());
            Mocker.GetMock<IRadarrApi>().Verify(s => s.SetTagsAsync(It.IsAny<BackendSettings>(), It.IsAny<int>(), It.IsAny<IReadOnlyCollection<int>>()), Times.Never());
        }

        [Test]
        public void a_connection_added_on_puts_the_fix_on_its_titles_already_there()
        {
            _serverSetting = false;
            _sonarr.Config.ApplySeriesFixes = SeriesFixDefaults.On;

            Subject.HandleAsync(new ProviderAddedEvent<IMediaManager>(_sonarr));

            _itemTags.Should().HaveCount(2).And.Contain(3);
            Mocker.GetMock<IAuditService>().Verify(a => a.Record(Actor.System, "seriesfix.choice", "title", "tv:76703", "Pokémon (1997): no Horizons: brought into line with Sonarr's Apply series fixes (on in Sonarr)"), Times.Once());
        }

        [Test]
        public async Task a_title_already_in_its_app_gets_the_tag_added_beside_its_own()
        {
            var applied = await Subject.ApplyToLibraryAsync(_sonarr, ContentType.Tv, Pokemon, LibraryId, new List<int> { 3 });

            _itemTags.Should().Equal(3, applied.TagId);
        }

        [Test]
        public async Task turning_a_titles_fix_off_takes_its_tag_off_now_and_its_connection_default_puts_it_back()
        {
            await Subject.ApplyToLibraryAsync(_sonarr, ContentType.Tv, Pokemon, LibraryId, new List<int> { 3 });
            var admin = new Actor("admin");

            (await Subject.ChooseAsync(ContentType.Tv, Pokemon, false, admin)).Success.Should().BeTrue();
            _itemTags.Should().Equal(3);
            _settings[(ContentType.Tv, Pokemon)].SeriesFix.Should().BeFalse();

            (await Subject.ChooseAsync(ContentType.Tv, Pokemon, null, admin)).Success.Should().BeTrue();
            _itemTags.Should().Equal(3, FixTag("pokemon"));
            _settings[(ContentType.Tv, Pokemon)].SeriesFix.Should().BeNull();
            Mocker.GetMock<IAuditService>().Verify(a => a.Record(admin, "seriesfix.choice", "title", "tv:76703", It.IsAny<string>()), Times.Exactly(2));
        }

        [Test]
        public async Task the_server_setting_turned_off_takes_the_fix_off_titles_that_follow_it_only()
        {
            await Subject.ApplyToLibraryAsync(_sonarr, ContentType.Tv, Pokemon, LibraryId, new List<int> { 3 });
            _settings[(ContentType.Movie, Movie)] = new TitleSetting { ContentType = ContentType.Movie, ExternalId = Movie, SeriesFix = true };

            _serverSetting = false;
            Subject.HandleAsync(new ConfigSavedEvent());

            _itemTags.Should().Equal(3);
            Mocker.GetMock<IRadarrApi>().Verify(s => s.SetTagsAsync(It.IsAny<BackendSettings>(), It.IsAny<int>(), It.IsAny<IReadOnlyCollection<int>>()), Times.Never());
        }

        [Test]
        public void a_save_with_the_setting_unchanged_still_brings_a_title_that_follows_it_in_line()
        {
            _settings[(ContentType.Movie, Movie)] = new TitleSetting { ContentType = ContentType.Movie, ExternalId = Movie, SeriesFix = false };

            Subject.HandleAsync(new ConfigSavedEvent());

            _itemTags.Should().Equal(3, FixTag("pokemon"));
        }

        [Test]
        public async Task an_app_that_cant_be_reached_doesnt_stop_the_others_and_the_choice_waits_for_a_retry()
        {
            var down = new BackendInstance { Id = 3, Name = "Sonarr (down)", Implementation = BackendImplementations.Sonarr, Enable = true, Settings = new BackendSettings() };
            Mocker.GetMock<IBackendService>().Setup(b => b.All()).Returns(new List<BackendInstance> { down, _sonarr, _radarr });
            Mocker.GetMock<ISonarrApi>().Setup(s => s.FindTaggedAsync(down.Config, Pokemon)).ThrowsAsync(new BackendException("refused"));

            var result = await Subject.ChooseAsync(ContentType.Tv, Pokemon, true, new Actor("admin"));

            result.Success.Should().BeFalse();
            result.Message.Should().StartWith("Sonarr (down) couldn't be reached");
            _itemTags.Should().Equal(3, FixTag("pokemon"));
            _settings.Should().NotContainKey((ContentType.Tv, Pokemon));
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public async Task an_added_fix_can_be_removed_and_a_shipped_one_cannot()
        {
            _fixes[0] = _fixes[0] with { AddedId = 5 };
            await Subject.ApplyToLibraryAsync(_sonarr, ContentType.Tv, Pokemon, LibraryId, new List<int> { 3 });

            (await Subject.RemoveAddedAsync(ContentType.Tv, Pokemon, Actor.Automation)).Success.Should().BeTrue();
            (await Subject.RemoveAddedAsync(ContentType.Movie, Movie, Actor.Automation)).Success.Should().BeFalse();

            _itemTags.Should().Equal(3);
            Mocker.GetMock<ISeriesFixRepository>().Verify(r => r.Delete(5), Times.Once());
        }
    }
}
