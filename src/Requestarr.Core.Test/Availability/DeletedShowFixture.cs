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
    // The library check in the availability poll: an Available show deleted from its Sonarr by hand ends as removed, its
    // people are told once, and a later request for it is a new one sent to Sonarr. A Sonarr that can't be reached closes
    // nothing; shows still there, and movies, are left as they are.
    [TestFixture]
    public class DeletedShowFixture : FeedScenario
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

        private Task DeleteByHand(Request request) =>
            Sonarr.DeleteItemAsync(Mocker.Resolve<IBackendService>().Find(request.BackendId.Value).Config, request.ExternalItemId.Value);

        [Test]
        public async Task a_show_deleted_by_hand_ends_as_removed_and_its_people_are_told_once()
        {
            var request = await AvailableShowFollowedByBob();
            await DeleteByHand(request);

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
        public async Task a_later_request_for_it_is_a_new_one_sent_to_sonarr()
        {
            var request = await AvailableShowFollowedByBob();
            await DeleteByHand(request);
            await Availability.CheckAllAsync();
            var adds = Sonarr.Adds.Count;

            await AskSeasons(Bob, DarkMatter2015, Season);
            var again = RequestStore.All().Single(r => r.TvdbId == DarkMatter2015 && r.Id != request.Id);

            if (again.Status == RequestStatus.Pending)
            {
                await AdminButton($"req-approve:{again.Id}");
            }

            Reload(again.Id).Status.Should().Be(RequestStatus.Approved);
            Reload(again.Id).OwnerUserId.Should().Be(UserFor(Bob).Id);
            Sonarr.Adds.Should().HaveCount(adds + 1, "the show goes to Sonarr again");
        }

        [Test]
        public async Task nothing_closes_while_sonarr_cant_be_reached()
        {
            var request = await AvailableShowFollowedByBob();
            await DeleteByHand(request);
            Sonarr.Unreachable = true;

            await Availability.CheckAllAsync();
            Reload(request.Id).Status.Should().Be(RequestStatus.Available);

            Sonarr.Unreachable = false;
            await Availability.CheckAllAsync();
            Reload(request.Id).Status.Should().Be(RequestStatus.Removed, "the next poll that reaches Sonarr closes it");
        }

        [Test]
        public async Task a_sonarr_answering_with_no_shows_at_all_closes_nothing()
        {
            var request = await AvailableShowFollowedByBob();
            await DeleteByHand(request);
            await Sonarr.DeleteItemAsync(Mocker.Resolve<IBackendService>().Find(request.BackendId.Value).Config, Sonarr.AddToLibrary(Severance));

            await Availability.CheckAllAsync();

            Reload(request.Id).Status.Should().Be(RequestStatus.Available, "an empty answer may be a Sonarr set up again, not every show deleted");
        }

        [Test]
        public async Task a_show_with_a_removal_under_way_is_left_to_it()
        {
            var request = await AvailableShowFollowedByBob();
            Mocker.Resolve<IRemovalProposalRepository>().Insert(new RemovalProposal
            {
                RequestId = request.Id, ContentType = ContentType.Tv, Title = request.Title, BackendId = request.BackendId, ExternalItemId = request.ExternalItemId,
                Status = RemovalStatus.DeleteByHand
            });
            await DeleteByHand(request);

            await Availability.CheckAllAsync();

            Reload(request.Id).Status.Should().Be(RequestStatus.Available, "the admin deleting it by hand is that removal's own step");
            AuditTrail.Should().NotContain(a => a.Action == RequestService.RemovedAction);
        }

        [Test]
        public async Task shows_still_there_and_movies_are_left_as_they_are()
        {
            var show = await AvailableShowFollowedByBob();
            var movie = await SentMovie();
            Radarr.Imported(movie.ExternalItemId.Value);
            await Availability.CheckAllAsync();
            await Radarr.DeleteItemAsync(Mocker.Resolve<IBackendService>().Find(movie.BackendId.Value).Config, movie.ExternalItemId.Value);

            await Availability.CheckAllAsync();

            Reload(show.Id).Status.Should().Be(RequestStatus.Available);
            Reload(movie.Id).Status.Should().Be(RequestStatus.Available, "only shows are checked");
            AuditTrail.Should().NotContain(a => a.Action == RequestService.RemovedAction);
        }
    }
}
