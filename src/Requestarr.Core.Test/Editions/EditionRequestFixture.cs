using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Editions;
using Requestarr.Core.Provisioning;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.Editions
{
    // Versions of movies and shows, from the card to the app: found by a release search once the card is up, offered only
    // when there's a choice, and special cuts kept apart from the standard copy.
    [TestFixture]
    public class EditionRequestFixture : RequestScenario
    {
        private const string StandardRadarr = "http://radarr-test:7878";
        private const string SpecialRadarr = "http://radarr-special:7878";
        private const string StandardSonarr = "http://sonarr-test:8989";
        private const string SpecialSonarr = "http://sonarr-special:8989";
        private const string StandardDune = "Dune.2021.1080p.BluRay.x264-GRP";
        private const string DirectorsDune = "Dune.2021.Directors.Cut.1080p.BluRay.x264-GRP";
        private const string StandardSeverance = "Severance.S01.1080p.WEB-DL-GRP";
        private const string ExtendedSeverance = "Severance.S01.EXTENDED.1080p.WEB-DL-GRP";

        [SetUp]
        public async Task Connect()
        {
            // The card is a message in the server, so what comes later finds it.
            Harness.Guild = Discord;
            ConnectedMediaServers.Editions = true;
            Connect(specialRadarr: true, specialSonarr: false);
            await SetAccess(Alice, "movie", "auto");
            await SetAccess(Alice, "tv", "auto");
            Radarr.Releases[(Dune, null)] = new List<string> { StandardDune, DirectorsDune };
            Sonarr.Releases[(Severance, 1)] = new List<string> { StandardSeverance, ExtendedSeverance };
        }

        private void Connect(bool specialRadarr, bool specialSonarr, string extendedEpisodes = null, string defaultVersion = null)
        {
            BackendInstanceProvisioning Entry(string name, string url, string purpose) =>
                new() { Name = name, Url = url, ApiKey = "k", DefaultAccess = "approval", QualityProfile = "HD-1080p", RootFolder = "/data/media", Purpose = purpose };

            var radarr = Entry("Radarr", StandardRadarr, "everything");
            var sonarr = Entry("Sonarr", StandardSonarr, "everything");
            radarr.DefaultVersion = defaultVersion;
            sonarr.ExtendedEpisodes = extendedEpisodes;

            Mocker.Resolve<IBackendService>().SyncFromProvisioning(new BackendsProvisioning
            {
                Radarr = specialRadarr ? new() { radarr, Entry("Radarr Special", SpecialRadarr, "specialEditions") } : new() { radarr },
                Sonarr = specialSonarr ? new() { sonarr, Entry("Sonarr Special", SpecialSonarr, "specialEditions") } : new() { sonarr }
            });
        }

        // Every press is on the same message, as on a real card.
        private const ulong CardMessage = 4242;

        private FakeInteraction On(FakeInteraction interaction) =>
            interaction.By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)).OnMessage(CardMessage);

        private Task<InteractionRun> Open(string type, int id) => Harness.SendAsync(On(FakeInteraction.SelectMenu($"{RequestRoutes.Pick}:{type}", id.ToString())));

        private Task<InteractionRun> Pick(InteractionReply card, string version) => Harness.SendAsync(On(FakeInteraction.SelectMenu(card.SelectMenu.CustomId, version)));

        private Task<InteractionRun> Press(InteractionReply card, string route) =>
            Harness.SendAsync(On(FakeInteraction.Button(card.Buttons.Single(b => b.CustomId.StartsWith(route)).CustomId)));

        [Test]
        public async Task the_card_shows_at_once_and_its_versions_follow_the_search()
        {
            var run = await Open("movie", Dune);
            var edits = run.Responder.Responses.Where(r => r.Kind == ResponseKind.Edit).Select(r => r.Reply).ToList();

            edits.Should().HaveCount(2);
            edits[0].SelectMenu.Should().BeNull("the search is still running");
            edits[1].SelectMenu.Placeholder.Should().Be("Version");
            edits[1].SelectMenu.Options.Select(o => o.Label).Should().Equal("Server default (Standard (theatrical))", "Standard (theatrical)", "Director's Cut");
            edits[1].SelectMenu.Options.Should().OnlyContain(o => !o.Default);
        }

        [Test]
        public async Task the_title_is_only_in_the_app_while_its_releases_are_searched()
        {
            await Open("movie", Dune);

            Radarr.ReleaseSearches.Single().Url.Should().Be(SpecialRadarr);
            Radarr.Searched.Should().BeEmpty();
            Radarr.SearchedRemoved.Should().ContainSingle();
            Radarr.Adds.Should().BeEmpty();

            await Open("movie", Dune);
            Radarr.ReleaseSearches.Should().ContainSingle("the answer holds for a while");
        }

        [Test]
        public async Task one_version_only_shows_no_menu()
        {
            Radarr.Releases[(Dune, null)] = new List<string> { StandardDune };

            (await Open("movie", Dune)).LastReply.SelectMenu.Should().BeNull();
        }

        [TestCase(false, true)]
        [TestCase(true, false)]
        public async Task without_plex_editions_or_a_special_editions_radarr_nothing_is_searched_or_offered(bool editions, bool special)
        {
            ConnectedMediaServers.Editions = editions;
            Connect(special, specialSonarr: false);

            (await Open("movie", Dune)).LastReply.SelectMenu.Should().BeNull();
            Radarr.ReleaseSearches.Should().BeEmpty();
        }

        [Test]
        public async Task a_failed_search_leaves_the_card_as_it_was()
        {
            Radarr.Profiles.Clear();

            var run = await Open("movie", Dune);

            run.LastReply.SelectMenu.Should().BeNull();
            run.LastReply.Buttons.Should().Contain(b => b.CustomId.StartsWith(RequestRoutes.Make));
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public async Task a_directors_cut_goes_to_the_special_editions_radarr_for_that_cut_only()
        {
            var card = (await Open("movie", Dune)).LastReply;
            var picked = (await Pick(card, "directors")).LastReply;
            picked.SelectMenu.Options.Single(o => o.Default).Value.Should().Be("directors");

            await Press(picked, RequestRoutes.Make);

            var add = Radarr.Adds.Single();
            add.Url.Should().Be(SpecialRadarr);
            var tag = Radarr.Tags.Single(t => t.Name == "requestarr-edition-directors").Id;
            add.Tags.Should().Equal(tag);
            var only = Radarr.ReleaseProfiles.Single();
            only.Required.Should().Equal(@"/\bdirector.?s\b/i");
            only.Tags.Should().Equal(tag);
            Radarr.NamedWith[SpecialRadarr].Should().Be("{edition-{Edition Tags}}");
            Radarr.NamedWith.Should().NotContainKey(StandardRadarr);
            LastRequest.Edition.Should().Be("directors");
            LastMessageIn(Alice).Should().NotBeNull();
        }

        [Test]
        public async Task the_standard_copy_stays_where_it_is_and_can_be_asked_for_as_well()
        {
            var card = (await Open("movie", Dune)).LastReply;
            await Press(card, RequestRoutes.Make);
            Radarr.Adds.Single().Url.Should().Be(StandardRadarr);

            var again = (await Open("movie", Dune)).LastReply;
            var picked = (await Pick(again, "directors")).LastReply;
            await Press(picked, RequestRoutes.Make);

            Radarr.Adds.Select(a => a.Url).Should().Equal(StandardRadarr, SpecialRadarr);
            Radarr.Deletes.Should().BeEmpty();
            RequestStore.All().Select(r => r.Edition).Should().BeEquivalentTo(new[] { null, "directors" });
        }

        [Test]
        public async Task the_card_offers_only_the_cut_the_special_editions_radarr_already_has()
        {
            Radarr.Releases[(Dune, null)].Add("Dune.2021.Extended.Cut.1080p.BluRay.x264-GRP");
            var card = (await Open("movie", Dune)).LastReply;
            card.SelectMenu.Options.Select(o => o.Value).Should().Contain(new[] { "directors", "extended" });
            var picked = (await Pick(card, "directors")).LastReply;
            await Press(picked, RequestRoutes.Make);

            (await Open("movie", Dune)).LastReply.SelectMenu.Options.Select(o => o.Value).Should().Equal("default", "standard", "directors");
        }

        [Test]
        public async Task a_card_that_moved_on_isnt_changed_by_its_search()
        {
            Radarr.SearchGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var opening = Open("movie", Dune);
            await Wait(() => Radarr.ReleaseSearches.Count > 0);
            Radarr.Searched.Should().ContainSingle();

            var shown = RequestStore.All().Count();
            await Harness.SendAsync(On(FakeInteraction.Button($"{RequestRoutes.Make}:movie:{Dune}")));
            RequestStore.All().Should().HaveCount(shown + 1);
            Radarr.Searched.Should().BeEmpty("the request took the title's place");

            Radarr.SearchGate.SetResult();
            var run = await opening;

            run.Responder.Responses.Count(r => r.Kind == ResponseKind.Edit).Should().Be(1, "the message shows the request now");
        }

        [Test]
        public async Task a_connections_own_default_is_preferred_without_a_pick()
        {
            Connect(specialRadarr: true, specialSonarr: false, defaultVersion: "extended");
            Radarr.ProfileDetails.Add(FakeArr.VideoProfile(4, "HD-1080p", 1080, "bluray"));

            await RequestMovie(Alice, Dune);

            var add = Radarr.Adds.Single();
            add.Url.Should().Be(StandardRadarr);
            Radarr.Profiles.Single(p => p.Id == add.QualityProfileId).Name.Should().Be("Requestarr: Extended, HD-1080p");
            Radarr.CustomFormats.Should().ContainKey("Requestarr: Extended");
            LastRequest.Edition.Should().BeNull();
        }

        [Test]
        public async Task extended_episodes_replace_the_standard_ones_in_the_same_show()
        {
            Connect(specialRadarr: false, specialSonarr: false, extendedEpisodes: "replace");
            Sonarr.ProfileDetails.Add(FakeArr.VideoProfile(4, "HD-1080p", 1080, "web"));
            const int show = 55;
            Sonarr.Catalog.Single(c => c.TvdbId == Severance).LibraryId = show;
            Sonarr.ProfileOf[show] = 4;
            Sonarr.Season(show, 1, 9, 9);
            Sonarr.Season(show, 2, 10, 10);

            var card = (await Open("tv", Severance)).LastReply;
            card.SelectMenu.Options.Select(o => o.Label).Should().Equal("Server default (Standard)", "Standard", "Extended");
            var picked = (await Pick(card, "extended")).LastReply;
            await Press(picked, RequestRoutes.TvAll);

            Sonarr.Adds.Should().BeEmpty("the show is there already");
            Sonarr.ProfileChanges.Single().ItemId.Should().Be(show);
            Sonarr.SeasonSearches.Single().Seasons.Should().Equal(1, 2);
            LastRequest.Status.Should().Be(RequestStatus.Approved, "the standard episodes aren't what was asked for");
            LastRequest.ExternalItemId.Should().Be(show);
        }

        [Test]
        public async Task the_picked_version_stays_with_the_card_through_choosing_seasons()
        {
            Connect(specialRadarr: false, specialSonarr: true, extendedEpisodes: "separate");
            var card = (await Open("tv", Severance)).LastReply;
            var picked = (await Pick(card, "extended")).LastReply;

            var seasons = (await Press(picked, RequestRoutes.TvChoose)).LastReply;
            seasons.Content.Should().Contain("Version: **Extended**");
            var chosen = (await Harness.SendAsync(On(FakeInteraction.SelectMenu(seasons.SelectMenu.CustomId, "s1")))).LastReply;
            var review = (await Press(chosen, RequestRoutes.TvReview)).LastReply;
            review.Content.Should().Contain("Version: **Extended**");
            await Press(review, RequestRoutes.TvConfirm);

            var add = Sonarr.Adds.Single();
            add.Url.Should().Be(SpecialSonarr);
            add.Seasons.Should().Equal(1);
            add.FolderEnding.Should().Be("{edition-Extended}");
            LastRequest.Edition.Should().Be("extended");
        }

        [Test]
        public async Task an_admin_sees_the_version_asked_for()
        {
            await SetAccess(Alice, "movie", "approval");
            var card = (await Open("movie", Dune)).LastReply;
            var picked = (await Pick(card, "directors")).LastReply;
            await Press(picked, RequestRoutes.Make);

            LastAdminMessage.Embeds.SelectMany(e => new[] { e.Description }.Concat(e.Fields.Select(f => f.Value)))
                .Append(LastAdminMessage.Content).Where(t => t != null).Should().Contain(t => t.Contains("Version: **Director's Cut**"));
            LastRequest.Status.Should().Be(RequestStatus.Pending);
            LastRequest.BackendId.Should().Be(Instance("Radarr Special").Id);
        }

        [Test]
        public async Task a_version_that_cant_be_had_any_more_says_so()
        {
            var card = (await Open("movie", Dune)).LastReply;
            Connect(specialRadarr: false, specialSonarr: false);

            (await Pick(card, "directors")).LastReply.Content.Should().Contain(DiscordText.VersionGone);
        }

        [Test]
        public async Task a_title_the_app_wont_let_go_isnt_taken_for_the_librarys_and_goes_later()
        {
            Radarr.KeepsSearched = true;
            var card = (await Open("movie", Dune)).LastReply;
            await Press(card, RequestRoutes.Make);

            LastRequest.Status.Should().Be(RequestStatus.Failed, "what's there is only the search's");
            Radarr.Adds.Should().BeEmpty();

            Radarr.KeepsSearched = false;
            ((EditionSearch)Mocker.Resolve<IEditionSearch>()).Execute(new VersionSearchTidyCommand());
            Radarr.Searched.Should().BeEmpty();

            ExceptionVerification.ExpectedWarns(1);
            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public async Task an_older_card_cant_join_a_member_to_another_cut()
        {
            Radarr.Releases[(Dune, null)].Add("Dune.2021.Extended.Cut.1080p.BluRay.x264-GRP");
            var card = (await Open("movie", Dune)).LastReply;
            await Press((await Pick(card, "directors")).LastReply, RequestRoutes.Make);

            (await Pick(card, "extended")).LastReply.Content.Should().Contain(DiscordText.VersionGone);
        }

        [Test]
        public async Task a_special_cuts_connection_never_becomes_the_titles_home()
        {
            var card = (await Open("movie", Dune)).LastReply;
            await Press((await Pick(card, "directors")).LastReply, RequestRoutes.Make);
            LastRequest.KeptApart.Should().BeTrue();

            Instance("Radarr Special").Config.Purpose = InstancePurpose.Everything;
            await RequestMovie(Alice, Dune);

            Radarr.Adds.Last().Url.Should().Be(StandardRadarr);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task cancelling_puts_a_show_back_as_it_was(bool failedHalfway)
        {
            Connect(specialRadarr: false, specialSonarr: false, extendedEpisodes: "replace");
            Sonarr.ProfileDetails.Add(FakeArr.VideoProfile(4, "HD-1080p", 1080, "web"));
            const int show = 55;
            const int ownProfile = 4;
            Sonarr.Catalog.Single(c => c.TvdbId == Severance).LibraryId = show;
            Sonarr.ProfileOf[show] = ownProfile;
            Sonarr.UnmonitoredSeasons.Add(2);
            Sonarr.Season(show, 1, 9, 9);
            Sonarr.Season(show, 2, 10, 10);
            Sonarr.RefusesSeasonSearch = failedHalfway;
            var card = (await Open("tv", Severance)).LastReply;
            await Press((await Pick(card, "extended")).LastReply, RequestRoutes.TvAll);

            var cancelled = await Requests.AdminCancelAsync(LastRequest.Id, "changed my mind", Actor.System, "admin");

            cancelled.Message.Should().Contain("What the library had stays as it was");
            var restored = Sonarr.Restored.Single();
            (restored.SeriesId, restored.Before.QualityProfileId).Should().Be((show, ownProfile));
            restored.Unmonitored.Should().Equal(2);
            Sonarr.Monitored.Should().NotContainKey(show, "it was monitored before the request");
            ExceptionVerification.ExpectedErrors(failedHalfway ? 1 : 0);
        }

        [Test]
        public async Task a_show_somebody_added_meanwhile_has_its_episodes_replaced()
        {
            Connect(specialRadarr: false, specialSonarr: false, extendedEpisodes: "replace");
            Sonarr.ProfileDetails.Add(FakeArr.VideoProfile(4, "HD-1080p", 1080, "web"));
            const int show = 55;
            Sonarr.ProfileOf[show] = 4;
            var card = (await Open("tv", Severance)).LastReply;
            var picked = (await Pick(card, "extended")).LastReply;
            Sonarr.AlreadyAdded = true;
            Sonarr.ShowsUp = () => Sonarr.Catalog.Single(c => c.TvdbId == Severance).LibraryId = show;

            await Press(picked, RequestRoutes.TvAll);

            LastRequest.Status.Should().Be(RequestStatus.Approved, "it isn't there in the version asked for");
            Sonarr.SeasonSearches.Single().SeriesId.Should().Be(show);
        }

        private static async Task Wait(Func<bool> until)
        {
            const int tries = 200;

            for (var i = 0; i < tries && !until(); i++)
            {
                await Task.Delay(10);
            }

            until().Should().BeTrue();
        }
    }
}
