using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Requests
{
    // The feed every member reads: one card a title once it's approved, what it is and how far along, never whose. Follow on
    // it is the same follow as anywhere else.
    [TestFixture]
    public class RequestFeedFixture : FeedScenario
    {
        [Test]
        public async Task a_title_has_its_card_once_its_approved_and_the_card_names_nobody()
        {
            await PendingMovie(Alice, Dune);
            Feed.Messages.Should().BeEmpty("it isn't approved yet");

            await AdminButton("req-approve:1");

            var card = Feed.Messages.Single();
            card.Quiet.Should().BeTrue("nobody is notified or mentioned");
            card.Content.Should().BeNullOrEmpty();
            var embed = card.Embeds.Single();
            (embed.Title, embed.Description, embed.Footer).Should().Be(("Dune (2021)", "Movie · Searching", (string)null));
            embed.ThumbnailUrl.Should().Be("https://image.example/dune.jpg");
            card.Buttons.Select(b => (b.Label, b.CustomId)).Should().Equal(("Follow", "feed-follow:1"));
        }

        [Test]
        public async Task denied_and_cancelled_requests_never_appear()
        {
            await PendingMovie(Alice, Dune);
            await PendingMovie(Bob, DuneTwo);

            await AdminModal("req-deny-reason:1", RequestRoutes.ReasonField, "no");
            await CardCancel(2);

            Feed.Messages.Should().BeEmpty();
        }

        [Test]
        public async Task the_card_follows_the_download_where_it_is_and_keeps_follow_when_the_movie_is_there()
        {
            var request = await SentMovie();
            var message = Feed.MessageIds.Single();

            Radarr.Downloading(request.ExternalItemId.Value);
            await Availability.CheckAllAsync();
            FeedCardOf(request.Id).Embeds.Single().Description.Should().Be("Movie · Downloading");

            Radarr.Imported(request.ExternalItemId.Value);
            await Availability.CheckAllAsync();

            Feed.MessageIds.Should().Equal(message);
            FeedCardOf(request.Id).Embeds.Single().Description.Should().Be("Movie · Ready to watch");
            ButtonIds(FeedCardOf(request.Id)).Should().Equal($"feed-follow:{request.Id}");
        }

        [Test]
        public async Task a_show_counts_its_episodes_and_keeps_follow_when_its_complete()
        {
            var request = await SentShow(Alice, Severance, 1);
            var series = request.ExternalItemId.Value;
            Sonarr.Season(series, 1, aired: 9, withFiles: 4);
            Sonarr.Downloading(series, 1);
            await Availability.CheckAllAsync();

            FeedCardOf(request.Id).Embeds.Single().Title.Should().Be($"{request.Label} · Season 1");
            FeedCardOf(request.Id).Embeds.Single().Description.Should().Be("TV · Downloading, 4 of 9 episodes");

            Sonarr.Season(series, 1, aired: 9, withFiles: 5);
            await Availability.CheckAllAsync();
            FeedCardOf(request.Id).Embeds.Single().Description.Should().Be("TV · Downloading, 5 of 9 episodes", "one more came, though the state is the same");

            Sonarr.Season(series, 1, aired: 9, withFiles: 9);
            await Availability.CheckAllAsync();
            FeedCardOf(request.Id).Embeds.Single().Description.Should().Be("TV · Ready to watch");
            ButtonIds(FeedCardOf(request.Id)).Should().Equal($"feed-follow:{request.Id}");
        }

        [Test]
        public async Task a_title_removed_later_takes_its_card_with_it()
        {
            var request = await SentMovie();
            request.Status = RequestStatus.Removed;
            RequestStore.Update(request);

            await Mocker.Resolve<IRequestFeed>().UpdateAsync(request);

            Feed.Messages.Should().BeEmpty();
            Reload(request.Id).FeedMessageId.Should().BeNull();
        }

        [Test]
        public async Task requests_from_before_the_feed_and_imported_ones_stay_out()
        {
            var before = await SentMovie();
            before.Decided = Config.MemberFeedStarted.Value.AddMinutes(-1);
            var imported = await SentMovie(Bob, DuneTwo);
            imported.Imported = true;
            RequestStore.Update(before);
            RequestStore.Update(imported);

            await Mocker.Resolve<IRequestFeed>().UpdateAsync(before);
            await Mocker.Resolve<IRequestFeed>().UpdateAsync(imported);

            Feed.Messages.Should().BeEmpty();
        }

        [Test]
        public async Task a_member_follows_hears_the_news_in_their_channel_and_stops_with_a_second_press()
        {
            var request = await SentMovie();

            var on = await Follow(Bob, request.Id);

            on.LastReply.Ephemeral.Should().BeTrue();
            on.LastReply.Content.Should().Be("You're following Dune (2021). Updates come to your channel. Press again to stop.");
            FeedCardOf(request.Id).Embeds.Single().Description.Should().NotContain("bob", "the feed never says who follows either");

            Radarr.Downloading(request.ExternalItemId.Value);
            await Availability.CheckAllAsync();
            Latest(Bob).Content.Should().Contain(DiscordText.FinalDownloading);
            Radarr.Imported(request.ExternalItemId.Value);
            await Availability.CheckAllAsync();
            Latest(Bob).Content.Should().Contain("ready to watch");
            ChannelFor(Bob).Messages.SelectMany(Texts).Should().NotContain(t => t.Contains("alice"), "the feed doesn't say whose request it is, so what follows doesn't either");
        }

        private static string[] Texts(InteractionReply reply) =>
            reply.Embeds.SelectMany(e => new[] { e.Title, e.Description, e.Footer }).Append(reply.Content).Where(t => t != null).ToArray();

        [Test]
        public async Task pressing_again_stops_it()
        {
            var request = await SentMovie();
            await Follow(Bob, request.Id);
            var before = ChannelFor(Bob).Messages.Count;

            (await Follow(Bob, request.Id)).LastReply.Content.Should().Be("You stopped following Dune (2021).");

            Radarr.Downloading(request.ExternalItemId.Value);
            await Availability.CheckAllAsync();
            ChannelFor(Bob).Messages.Count.Should().Be(before);
        }

        [Test]
        public async Task someone_following_already_stays_a_follower_until_the_second_press()
        {
            var request = await SentMovie();
            Mocker.Resolve<IRequestSubscriberRepository>().Insert(new RequestSubscriber { RequestId = request.Id, UserId = UserFor(Bob).Id });

            (await Follow(Bob, request.Id)).LastReply.Content.Should().Be(DiscordText.FeedFollowing("Dune (2021)"));
            Mocker.Resolve<IRequestSubscriberRepository>().ForRequest(request.Id).Should().ContainSingle();

            (await Follow(Bob, request.Id)).LastReply.Content.Should().Be(DiscordText.FeedNotFollowing("Dune (2021)"));
            Mocker.Resolve<IRequestSubscriberRepository>().ForRequest(request.Id).Should().BeEmpty();
        }

        [Test]
        public async Task the_add_seasons_screen_doesnt_name_the_requester_to_someone_who_followed_from_the_feed()
        {
            var request = await SentShow(Alice, Severance, 1);
            Sonarr.Season(request.ExternalItemId.Value, 1, aired: 9, withFiles: 4);
            await Availability.CheckAllAsync();
            await Follow(Bob, request.Id);
            Mocker.Resolve<Requestarr.Core.Removals.IRemovalProposalRepository>().Insert(new Requestarr.Core.Removals.RemovalProposal { RequestId = request.Id, Title = request.Title, Status = Requestarr.Core.Removals.RemovalStatus.AwaitingRequester });

            var reply = await Mocker.Resolve<IRequestService>().StatusReplyForAsync(Reload(request.Id), UserFor(Bob));

            Texts(reply).Should().NotContain(t => t.Contains("alice"));
            reply.Buttons.Should().NotContain(b => b.Label == DiscordText.RemoveRequestLabel);
        }

        [Test]
        public async Task a_card_discord_kept_goes_at_the_next_start()
        {
            var request = await SentMovie();
            var message = Reload(request.Id).FeedMessageId;
            Discord.CannotDelete = true;
            request.Status = RequestStatus.Removed;
            RequestStore.Update(request);
            await Mocker.Resolve<IRequestFeed>().UpdateAsync(request);
            Reload(request.Id).FeedMessageId.Should().Be(message);

            Discord.CannotDelete = false;
            Mocker.Resolve<RequestFeed>().HandleAsync(new Requestarr.Core.Announcements.DiscordReadyEvent());

            Feed.Messages.Should().BeEmpty();
            Reload(request.Id).FeedMessageId.Should().BeNull();
        }

        [Test]
        public async Task a_check_that_read_the_request_before_its_card_was_posted_doesnt_lose_the_card()
        {
            var request = await SentMovie();
            var message = Reload(request.Id).FeedMessageId;
            var early = Reload(request.Id);
            early.FeedMessageId = null;

            RequestStore.Update(early);

            Reload(request.Id).FeedMessageId.Should().Be(message);
        }

        [Test]
        public async Task whoever_asked_for_it_is_told_so()
        {
            var request = await SentMovie();

            (await Follow(Alice, request.Id)).LastReply.Content.Should().Be("You already asked for Dune (2021). Updates come to your channel.");

            Mocker.Resolve<IRequestSubscriberRepository>().ForRequest(request.Id).Should().BeEmpty();
        }

        [Test]
        public async Task the_same_access_checks_as_any_follow_apply()
        {
            var request = await SentMovie();

            await SetAccess(Bob, "movie", "off");
            (await Follow(Bob, request.Id)).LastReply.Content.Should().Be(DiscordText.AccessOff(ContentType.Movie));

            (await Follow(Moderator, request.Id)).LastReply.Content.Should().Be(DiscordText.NotAUser, "they were never onboarded");

            await Harness.SendAsync(AdminCommand("user suspend", Bob));
            (await Follow(Bob, request.Id)).LastReply.Content.Should().Be(DiscordText.Suspended);

            Mocker.Resolve<IRequestSubscriberRepository>().ForRequest(request.Id).Should().BeEmpty();
        }

        [Test]
        public async Task cards_from_before_an_update_are_drawn_again_where_they_are_once()
        {
            var request = await SentMovie();
            var message = Feed.MessageIds.Single();
            Feed.Messages[0] = new InteractionReply { Embeds = Feed.Messages[0].Embeds };
            await Mocker.Resolve<IRequestFeed>().CatchUpAsync();
            FeedCardOf(request.Id).Buttons.Should().BeEmpty("only cards an update left behind are drawn again");

            request = Reload(request.Id);
            request.FeedCardDue = true;
            RequestStore.SetFields(request, r => r.FeedCardDue);
            await Mocker.Resolve<IRequestFeed>().CatchUpAsync();

            ButtonIds(FeedCardOf(request.Id)).Should().Equal($"feed-follow:{request.Id}");
            Feed.MessageIds.Should().Equal(new[] { message }, "edited, with no new post");
            Reload(request.Id).FeedCardDue.Should().BeFalse();
        }

        [Test]
        public async Task a_card_someone_deleted_isnt_posted_again_by_an_update()
        {
            var request = await SentMovie();
            await Discord.DeleteMessageAsync(FeedChannel, Feed.MessageIds.Single());
            request = Reload(request.Id);
            request.FeedCardDue = true;
            RequestStore.SetFields(request, r => r.FeedCardDue);

            await Mocker.Resolve<IRequestFeed>().CatchUpAsync();

            Feed.Messages.Should().BeEmpty();
            Reload(request.Id).FeedCardDue.Should().BeFalse();
        }
    }
}
