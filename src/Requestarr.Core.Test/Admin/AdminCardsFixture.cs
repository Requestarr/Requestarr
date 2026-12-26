using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Admin;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;

namespace Requestarr.Core.Test.Admin
{
    // A request's card for admins (from /admin request, and in the admin channel while it's in trouble): compact, with only
    // the buttons valid now, in step with the approval card.
    [TestFixture]
    public class AdminCardsFixture : FeedScenario
    {
        [Test]
        public async Task a_new_request_has_a_compact_card_with_the_pending_buttons()
        {
            await PendingMovie(Alice, Dune);

            var card = CardOf(1);
            card.Content.Should().BeNullOrEmpty();
            card.Embeds.Single().Title.Should().Be("Dune (2021)");
            card.Embeds.Single().ThumbnailUrl.Should().Be("https://image.example/dune.jpg");
            card.Embeds.Single().ImageUrl.Should().Be(DiscordText.FeedCardWidthUrl, "a transparent spacer makes every card the same width; the poster stays a small thumbnail");
            Requestarr.Core.Discord.DiscordAssets.Bytes(Requestarr.Core.Discord.DiscordAssets.FeedCardWidth).Should().NotBeNull("the spacer is built in and sent with the card");
            card.Embeds.Single().Description.Split('\n').Should().Equal(DiscordText.FinalPending, "🎬 Movie · alice · Radarr");
            ButtonIds(card).Should().Equal("req-approve:1", "req-deny:1", "req-available:1", "req-admin-cancel:1");
        }

        [Test]
        public async Task a_tv_card_shows_the_seasons_and_add_seasons()
        {
            await AskSeasons(Alice, DarkMatter2015, 1, 2);

            var card = CardOf(1);
            card.Embeds.Single().Description.Should().Contain("📺 TV · alice · Sonarr").And.Contain("Seasons 1–2 only");
            ButtonIds(card).Should().Contain("req-add:1");
        }

        [Test]
        public async Task approving_from_a_card_changes_it_in_place_and_keeps_the_approval_card_in_step()
        {
            await PendingMovie(Alice, Dune);
            var approvalCard = ulong.Parse(Reload(1).AdminMessageId);

            var run = await CardClick(1, "req-approve:1");

            run.LastReply.Ephemeral.Should().BeTrue();
            run.LastReply.Content.Should().StartWith("Approved request #1");
            Reload(1).Status.Should().Be(RequestStatus.Approved);
            State(CardOf(1)).Should().Be("✅ **Sent**, searching");
            ButtonIds(CardOf(1)).Should().Equal("req-admin-cancel:1");
            Discord.Channels[AdminChannel].Messages[Discord.Channels[AdminChannel].MessageIds.IndexOf(approvalCard)].Content.Should().StartWith("**Request #1: approved**");
            Latest(Alice).Content.Should().StartWith($"<@{Alice}>\n{DiscordText.FinalApproved}");
        }

        [Test]
        public async Task denying_from_a_card_asks_for_a_reason_and_leaves_it_without_buttons()
        {
            await PendingMovie(Alice, Dune);

            var modal = await CardClick(1, "req-deny:1");
            modal.Responder.LastModal.CustomId.Should().Be("req-deny-reason:1");

            await Harness.SendAsync(FakeInteraction.ModalSubmit("req-deny-reason:1").WithField(RequestRoutes.ReasonField, "not this one").By(FakeDiscordGuild.Owner, "owner").InGuild(FakeDiscordGuild.Guild).InChannel(AdminChannel));

            State(CardOf(1)).Should().Be($"{DiscordText.FinalDenied}: not this one");
            CardOf(1).Buttons.Should().BeEmpty();
            Discord.Channels[AdminChannel].Messages.Any(m => m.Content?.StartsWith("**Request #1: denied**") == true).Should().BeTrue();
        }

        [Test]
        public async Task already_available_closes_it_as_good_news()
        {
            await PendingMovie(Alice, Dune);

            await CardClick(1, "req-available:1");

            State(CardOf(1)).Should().Be(DiscordText.FinalAvailable);
            Latest(Alice).Content.Should().Contain(DiscordText.FinalAvailable);
        }

        [Test]
        public async Task cancelling_a_pending_request_from_its_card()
        {
            await PendingMovie(Alice, Dune);

            var run = await CardCancel(1);

            Reload(1).Status.Should().Be(RequestStatus.Cancelled);
            run.LastReply.Content.Should().Be(DiscordText.AdminCancelled(Reload(1)));
            State(CardOf(1)).Should().Be(DiscordText.FinalCancelled);
            Latest(Alice).Content.Should().StartWith($"<@{Alice}>\n{DiscordText.FinalCancelled}");
        }

        [Test]
        public async Task cancelling_a_sent_request_stops_the_search_and_says_exactly_what_happened()
        {
            var request = await SentMovie();

            var run = await CardCancel(request.Id, "changed my mind");

            Reload(request.Id).Status.Should().Be(RequestStatus.Cancelled);
            Reload(request.Id).DecisionReason.Should().Be("changed my mind");
            Radarr.Monitored[101].Should().BeFalse("it is unmonitored in Radarr, not deleted");
            run.LastReply.Content.Should().Contain("stays in Radarr").And.Contain("no longer monitored").And.Contain("Nothing was deleted");
            AuditTrail.Last(a => a.Action == "request.cancel").Detail.Should().StartWith("unmonitored on Radarr");
        }

        [Test]
        public async Task a_cancel_radarr_cannot_act_on_changes_nothing()
        {
            var request = await SentMovie();
            Radarr.FailMonitor = true;

            var run = await CardCancel(request.Id);

            Reload(request.Id).Status.Should().Be(RequestStatus.Approved);
            run.LastReply.Content.Should().Be(DiscordText.CancelNotStopped(Reload(request.Id)));
            Requestarr.Test.Common.ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public async Task once_downloading_there_is_no_cancel_and_a_late_cancel_is_refused()
        {
            var request = await SentMovie();
            Radarr.Downloading(101);
            await Availability.CheckAllAsync();

            ButtonIds(CardOf(request.Id)).Should().NotContain($"req-admin-cancel:{request.Id}");

            var run = await CardClick(request.Id, $"req-admin-cancel:{request.Id}");

            run.LastReply.Content.Should().Be(DiscordText.CannotCancelDownloading(request.Id));
            Reload(request.Id).Status.Should().Be(RequestStatus.Approved);
        }

        [Test]
        public async Task a_late_approve_is_refused_and_the_card_refreshed()
        {
            await PendingMovie(Alice, Dune);
            await CardClick(1, "req-approve:1");

            var late = await Harness.SendAsync(FakeInteraction.Button("req-approve:1").By(FakeDiscordGuild.Owner, "owner").InGuild(FakeDiscordGuild.Guild).InChannel(AdminChannel));

            late.LastReply.Content.Should().Be(DiscordText.NotPending(1, RequestStatus.Approved));
            Radarr.Adds.Should().ContainSingle();
            ButtonIds(CardOf(1)).Should().NotContain("req-approve:1");
        }

        [Test]
        public async Task people_who_are_not_admins_cannot_use_its_buttons()
        {
            await PendingMovie(Alice, Dune);

            var run = await CardClick(1, "req-approve:1", by: Bob);

            run.LastReply.Content.Should().Be(DiscordText.AdminOnly);
            Reload(1).Status.Should().Be(RequestStatus.Pending);
        }

        [Test]
        public async Task the_moderator_role_can_use_them()
        {
            await PendingMovie(Alice, Dune);

            await Harness.SendAsync(FakeInteraction.Button("req-approve:1").By(Moderator, "mod").WithRoles(AdminRole).InGuild(FakeDiscordGuild.Guild).InChannel(AdminChannel));

            Reload(1).Status.Should().Be(RequestStatus.Approved);
        }

        [Test]
        public async Task the_card_says_who_follows()
        {
            await PendingMovie(Alice, Dune);

            var card = await Ask(Bob, "movie", $"tmdb:{Dune}");
            await ClickOn(Bob, card, $"req-follow:movie:{Dune}");

            CardOf(1).Embeds.Single().Description.Should().Contain("Following: bob");
        }

        [Test]
        public async Task a_request_that_runs_into_trouble_gets_one_card_that_keeps_up_until_its_over()
        {
            var request = await SentMovie();
            CardsFor(request.Id).Should().Be(0, "nothing about it needs an admin");

            Radarr.QueueIssue(request.ExternalItemId.Value, "downloading", "warning", "downloading", "stalled with no connections");
            await Availability.CheckAllAsync();
            await Availability.CheckAllAsync();

            CardsFor(request.Id).Should().Be(1);
            var card = ulong.Parse(Reload(request.Id).TroubleMessageId);
            State(Posted(card)).Should().StartWith(DiscordText.FinalStalled);
            Posted(card).Buttons.Should().NotBeEmpty();

            Radarr.Imported(request.ExternalItemId.Value);
            await Availability.CheckAllAsync();

            CardsFor(request.Id).Should().Be(1, "the same card, changed where it is");
            State(Posted(card)).Should().Be(DiscordText.FinalReady);
            Posted(card).Buttons.Should().BeEmpty();
            Reload(request.Id).TroubleMessageId.Should().BeNull("trouble later gets a card of its own");
        }

        [Test]
        public async Task trouble_from_while_discord_was_away_gets_its_card_on_the_next_start()
        {
            var request = await SentMovie();
            request.Progress = DownloadProgress.Failed;
            RequestStore.Update(request);

            await Mocker.Resolve<IAdminCards>().CatchUpAsync();
            await Mocker.Resolve<IAdminCards>().CatchUpAsync();

            CardsFor(request.Id).Should().Be(1);
        }

        private InteractionReply Posted(ulong message) => Admins.Messages[Admins.MessageIds.IndexOf(message)];

        [Test]
        public async Task account_events_go_to_the_admin_channel_and_never_the_feed()
        {
            var feedBefore = Feed.Messages.Count;

            await AddUser(Moderator);
            await SetAccess(Alice, "tv", "auto");
            await Harness.SendAsync(AdminCommand("user suspend", Bob));
            await Harness.SendAsync(AdminCommand("user unsuspend", Bob));
            await Harness.SendAsync(PlexForm(Alice, "alice-plex"));
            await Users.HandleMemberLeftAsync(Alice);

            Feed.Messages.Count.Should().Be(feedBefore);
            Discord.Channels[AdminChannel].Messages.Last().Content.Should().Be(DiscordText.MemberLeftAdminNotice("alice"));
        }
    }
}
