using System;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Availability
{
    // The library check in the availability poll, the same for every app: an Available title deleted from its instance by
    // hand, or moved by hand to another instance of the app, ends as removed, its people are told once, and a later request
    // for it is a new one. An instance that can't be reached, or answers with no titles at all, closes nothing; titles
    // still there, and ones with a removal under way, are left as they are.
    [TestFixture]
    public class DeletedTitleFixture : FeedScenario
    {
        private const int Season = 1;

        // Alice's show, every aired episode there, so the poll makes it Available; Bob follows it. Another show is in the
        // library too, so deleting hers leaves Sonarr with shows.
        private async Task<Request> AvailableShowFollowedByBob()
        {
            Sonarr.AddToLibrary(Severance);
            var request = await SentShow(Alice, DarkMatter2015, Season);
            var bobs = await Ask(Bob, "tv", $"tvdb:{DarkMatter2015}");
            await ClickOn(Bob, bobs, $"req-follow:tv:{DarkMatter2015}");
            Sonarr.Season(request.ExternalItemId.Value, Season, aired: 13, withFiles: 13);
            await Availability.CheckAllAsync();
            Reload(request.Id).Status.Should().Be(RequestStatus.Available);

            return Reload(request.Id);
        }

        // Alice's movie, imported, so the poll makes it Available; Bob follows it. Arrival stays in every Radarr's library.
        private async Task<Request> AvailableMovieFollowedByBob()
        {
            var request = await SentMovie();
            var bobs = await Ask(Bob, "movie", $"tmdb:{Dune}");
            await ClickOn(Bob, bobs, $"req-follow:movie:{Dune}");
            Radarr.Imported(request.ExternalItemId.Value);
            await Availability.CheckAllAsync();
            Reload(request.Id).Status.Should().Be(RequestStatus.Available);

            return Reload(request.Id);
        }

        private BackendSettings ConfigOf(int backendId) => Mocker.Resolve<IBackendService>().Find(backendId).Config;

        private Task DeleteByHand(FakeArr app, Request request) => app.DeleteItemAsync(ConfigOf(request.BackendId.Value), request.ExternalItemId.Value);

        // A new request for the title, approved when it waits for an admin.
        private async Task<Request> RequestedAgain(Request closed, ulong user, Func<Task> ask)
        {
            await ask();
            var again = RequestStore.All().Single(r => r.ContentType == closed.ContentType && r.TvdbId == closed.TvdbId && r.TmdbId == closed.TmdbId && r.Id != closed.Id);

            if (again.Status == RequestStatus.Pending)
            {
                await AdminButton($"req-approve:{again.Id}");
            }

            Reload(again.Id).OwnerUserId.Should().Be(UserFor(user).Id);
            return Reload(again.Id);
        }

        [Test]
        public async Task a_show_deleted_by_hand_ends_as_removed_and_its_people_are_told_once()
        {
            var request = await AvailableShowFollowedByBob();
            await DeleteByHand(Sonarr, request);

            await Availability.CheckAllAsync();

            Reload(request.Id).Status.Should().Be(RequestStatus.Removed);
            Latest(Alice).Content.Should().StartWith($"<@{Alice}>\n{DiscordText.FinalRemoved}").And.Contain(DiscordText.RequestRemovedStatus(request));
            Latest(Bob).Content.Should().StartWith($"<@{Bob}>\n{DiscordText.FinalRemoved}");
            State(CardOf(request.Id)).Should().Be(DiscordText.FinalRemoved);
            AuditTrail.Single(a => a.Action == RequestService.RemovedAction).Detail.Should().Contain("no longer in").And.Contain("outside Requestarr");

            var alices = ChannelFor(Alice).Messages.Count;
            var bobs = ChannelFor(Bob).Messages.Count;
            await Availability.CheckAllAsync();
            ChannelFor(Alice).Messages.Count.Should().Be(alices, "they're told once");
            ChannelFor(Bob).Messages.Count.Should().Be(bobs);
        }

        [Test]
        public async Task a_later_request_for_the_show_is_a_new_one_sent_to_sonarr()
        {
            var request = await AvailableShowFollowedByBob();
            await DeleteByHand(Sonarr, request);
            await Availability.CheckAllAsync();
            var adds = Sonarr.Adds.Count;

            var again = await RequestedAgain(request, Bob, () => AskSeasons(Bob, DarkMatter2015, Season));

            again.Status.Should().Be(RequestStatus.Approved);
            Sonarr.Adds.Should().HaveCount(adds + 1, "the show goes to Sonarr again");
        }

        [Test]
        public async Task a_movie_deleted_by_hand_ends_as_removed_and_a_later_request_is_sent_to_radarr()
        {
            var request = await AvailableMovieFollowedByBob();
            await DeleteByHand(Radarr, request);

            await Availability.CheckAllAsync();

            Reload(request.Id).Status.Should().Be(RequestStatus.Removed);
            Latest(Alice).Content.Should().StartWith($"<@{Alice}>\n{DiscordText.FinalRemoved}");
            Latest(Bob).Content.Should().StartWith($"<@{Bob}>\n{DiscordText.FinalRemoved}").And.Contain(DiscordText.RequestRemovedStatus(request));
            AuditTrail.Single(a => a.Action == RequestService.RemovedAction).Detail.Should().Contain("no longer in Radarr");

            var adds = Radarr.Adds.Count;
            var again = await RequestedAgain(request, Bob, async () => await ClickOn(Bob, await Ask(Bob, "movie", $"tmdb:{Dune}"), $"req-make:movie:{Dune}"));

            again.Status.Should().Be(RequestStatus.Approved);
            Radarr.Adds.Should().HaveCount(adds + 1, "the movie goes to Radarr again");
        }

        [Test]
        public async Task a_title_moved_by_hand_to_another_instance_closes_on_the_old_one()
        {
            var request = await AvailableMovieFollowedByBob();
            var other = Mocker.Resolve<IBackendService>().All().Single(b => b.Implementation == BackendImplementations.Radarr && b.Id != request.BackendId);
            await Radarr.AddMovieAsync(other.Config, await Radarr.LookupTmdbAsync(other.Config, Dune), 1, "/data/media");
            await DeleteByHand(Radarr, request);

            await Availability.CheckAllAsync();

            Reload(request.Id).Status.Should().Be(RequestStatus.Removed);
            Latest(Bob).Content.Should().StartWith($"<@{Bob}>\n{DiscordText.FinalRemoved}");
        }

        [Test]
        public async Task a_title_moved_by_hand_is_asked_for_where_requests_for_it_go_now()
        {
            var backends = Mocker.Resolve<IBackendService>();
            var main = backends.Default(ContentType.Movie);
            var uhd = backends.All().Single(b => b.Implementation == BackendImplementations.Radarr && b.Id != main.Id);
            var onUhd = await Radarr.AddMovieAsync(uhd.Config, await Radarr.LookupTmdbAsync(uhd.Config, Dune), 1, "/data/media");
            var request = RequestStore.Insert(new Request
            {
                OwnerUserId = UserFor(Alice).Id, ContentType = ContentType.Movie, Title = "Dune", Year = 2021, TmdbId = Dune, BackendId = uhd.Id,
                ExternalItemId = onUhd, Status = RequestStatus.Available, Requested = Now
            });
            await Radarr.AddMovieAsync(main.Config, await Radarr.LookupTmdbAsync(main.Config, Dune), 1, "/data/media");
            await Radarr.DeleteItemAsync(uhd.Config, onUhd);
            await Availability.CheckAllAsync();
            Reload(request.Id).Status.Should().Be(RequestStatus.Removed);
            var uhdAdds = Radarr.Adds.Count(a => a.Url == uhd.Config.Url);

            await ClickOn(Bob, await Ask(Bob, "movie", $"tmdb:{Dune}"), $"req-make:movie:{Dune}");

            Radarr.Adds.Count(a => a.Url == uhd.Config.Url).Should().Be(uhdAdds, "it isn't sent back to the instance it was moved off");
            RequestStore.All().Should().NotContain(r => r.Id != request.Id && r.BackendId == uhd.Id);
            Latest(Bob).Content.Should().Contain(DiscordText.AlreadyInLibrary, "the instance requests for it go to now has it");
        }

        [Test]
        public async Task nothing_closes_while_the_instance_cant_be_reached()
        {
            var show = await AvailableShowFollowedByBob();
            var movie = await SentMovie(Alice, DuneTwo);
            Radarr.Imported(movie.ExternalItemId.Value);
            await Availability.CheckAllAsync();
            await DeleteByHand(Sonarr, show);
            await DeleteByHand(Radarr, movie);
            Sonarr.Unreachable = true;
            Radarr.Unreachable = true;

            await Availability.CheckAllAsync();
            Reload(show.Id).Status.Should().Be(RequestStatus.Available);
            Reload(movie.Id).Status.Should().Be(RequestStatus.Available);

            Sonarr.Unreachable = false;
            Radarr.Unreachable = false;
            await Availability.CheckAllAsync();
            Reload(show.Id).Status.Should().Be(RequestStatus.Removed, "the next poll that reaches it closes it");
            Reload(movie.Id).Status.Should().Be(RequestStatus.Removed);
        }

        [Test]
        public async Task an_instance_answering_with_no_titles_at_all_closes_nothing()
        {
            var request = await AvailableShowFollowedByBob();
            await DeleteByHand(Sonarr, request);
            await Sonarr.DeleteItemAsync(ConfigOf(request.BackendId.Value), Sonarr.AddToLibrary(Severance));

            await Availability.CheckAllAsync();

            Reload(request.Id).Status.Should().Be(RequestStatus.Available, "an empty answer may be an app set up again, not every title deleted");
        }

        [Test]
        public async Task a_title_with_a_removal_under_way_is_left_to_it()
        {
            var request = await AvailableShowFollowedByBob();
            Mocker.Resolve<IRemovalProposalRepository>().Insert(new RemovalProposal
            {
                RequestId = request.Id, ContentType = ContentType.Tv, Title = request.Title, BackendId = request.BackendId, ExternalItemId = request.ExternalItemId,
                Status = RemovalStatus.DeleteByHand
            });
            await DeleteByHand(Sonarr, request);

            await Availability.CheckAllAsync();

            Reload(request.Id).Status.Should().Be(RequestStatus.Available, "the admin deleting it by hand is that removal's own step");
            AuditTrail.Should().NotContain(a => a.Action == RequestService.RemovedAction);
        }

        [Test]
        public async Task titles_still_there_are_left_as_they_are()
        {
            var show = await AvailableShowFollowedByBob();
            var movie = await SentMovie(Alice, DuneTwo);
            Radarr.Imported(movie.ExternalItemId.Value);

            await Availability.CheckAllAsync();

            Reload(show.Id).Status.Should().Be(RequestStatus.Available);
            Reload(movie.Id).Status.Should().Be(RequestStatus.Available);
            AuditTrail.Should().NotContain(a => a.Action == RequestService.RemovedAction);
        }
    }
}
