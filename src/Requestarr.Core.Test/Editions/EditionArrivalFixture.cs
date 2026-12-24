using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;

namespace Requestarr.Core.Test.Editions
{
    // Extended episodes that take the standard ones' place: the standard files there already don't make the request
    // available, the extended ones do.
    [TestFixture]
    public class EditionArrivalFixture : FeedScenario
    {
        private const int Show = 55;
        private Request _request;

        [SetUp]
        public async Task AskForExtended()
        {
            await SetAccess(Alice, "tv", "auto");
            Sonarr.ProfileDetails.Add(FakeArr.VideoProfile(4, "HD-1080p", 1080, "web"));
            Sonarr.Catalog.Single(c => c.TvdbId == Severance).LibraryId = Show;
            Sonarr.ProfileOf[Show] = 4;
            Sonarr.Season(Show, 1, 2, 2);
            Sonarr.Season(Show, 2, 2, 2);
            Sonarr.FilesOf[Show] = Files("Severance.S01E01.1080p.WEB-DL-GRP", Now.AddDays(-1));

            var caller = new RequestCaller(UserFor(Alice), false, Actor.System, "alice");
            var result = await Requests.RequestAsync(caller, Core.Users.ContentType.Tv, Severance, new SeasonChoice(false, new[] { 1 }, false), "extended");
            result.Request.Should().NotBeNull(result.Message);
            _request = result.Request;
        }

        private static List<LibraryFile> Files(string release, DateTime added, int season = 1) =>
            new() { new LibraryFile(season, new JObject()) { Release = release, Added = added, SeasonNumber = season } };

        private async Task<RequestStatus> StatusNow()
        {
            await Availability.CheckAllAsync();

            return Reload(_request.Id).Status;
        }

        [Test]
        public async Task the_standard_episodes_there_before_dont_count()
        {
            (await StatusNow()).Should().Be(RequestStatus.Approved);
        }

        [Test]
        public async Task a_release_that_says_extended_makes_it_available()
        {
            Sonarr.FilesOf[Show] = Files("Severance.S01.EXTENDED.1080p.WEB-DL-GRP", Now.AddDays(-1));

            (await StatusNow()).Should().Be(RequestStatus.Available);
        }

        [Test]
        public async Task files_that_all_came_after_the_request_make_it_available()
        {
            Sonarr.FilesOf[Show] = Files("Severance.S01E01.1080p.WEB-DL-GRP", Now.AddHours(1));

            (await StatusNow()).Should().Be(RequestStatus.Available);
        }

        [Test]
        public async Task seasons_added_are_searched_again_and_each_waits_for_its_own_episodes()
        {
            Sonarr.SeasonSearches.Clear();
            await Requests.AddSeasonsAsync(_request.Id, UserFor(Alice), false, Actor.System, new SeasonChoice(false, new[] { 2 }, false));
            Sonarr.SeasonSearches.Single().Seasons.Should().Equal(2);
            Sonarr.SeasonAdds.Should().BeEmpty("the show has the season already, only not extended");

            Sonarr.FilesOf[Show] = Files("Severance.S01.EXTENDED.1080p.WEB-DL-GRP", Now.AddDays(-1))
                .Concat(Files("Severance.S02E01.1080p.WEB-DL-GRP", Now.AddDays(-1), season: 2)).ToList();

            (await StatusNow()).Should().Be(RequestStatus.Approved);
            Reload(_request.Id).AvailableSeasons.Should().Equal(1);
        }

        [Test]
        public async Task a_seasons_files_from_before_it_was_searched_for_dont_count()
        {
            _request.Replaced.Searched[1] = Now.AddHours(2);
            RequestStore.Update(_request);
            Sonarr.FilesOf[Show] = Files("Severance.S01E01.1080p.WEB-DL-GRP", Now.AddHours(1));

            (await StatusNow()).Should().Be(RequestStatus.Approved, "they came after the request was made, but before it was sent");
        }

        [Test]
        public async Task not_while_its_still_downloading()
        {
            Sonarr.FilesOf[Show] = Files("Severance.S01.EXTENDED.1080p.WEB-DL-GRP", Now.AddDays(-1));
            Sonarr.Downloading(Show, season: 1);

            (await StatusNow()).Should().Be(RequestStatus.Approved);
        }
    }
}
