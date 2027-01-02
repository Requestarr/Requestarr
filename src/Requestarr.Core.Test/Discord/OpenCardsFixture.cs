using System;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Discord.Waiting;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.Subtitles;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Upgrades;
using Requestarr.Core.Users;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.Discord
{
    // While a member has a search or card open in their channel, what Requestarr would post below it waits; what's open has
    // a pink edge, and a gray one once it's been left.
    [TestFixture]
    public class OpenCardsFixture : OpenCardScenario
    {
        private FakeDiscordGuild.FakeChannel Channel => ChannelFor(Alice);

        private string[] PostedAfter(ulong message) => Channel.Messages.Skip(Channel.MessageIds.IndexOf(message) + 1).Select(m => m.Content).ToArray();

        private uint? EdgeOf(ulong message) => EdgeOf(Message(Alice, message));

        private static uint? EdgeOf(InteractionReply message) => message.IsCards ? message.Cards.Single().Color : message.Embeds.Single().Color;

        [Test]
        public async Task an_available_message_waits_until_the_search_is_finished()
        {
            var request = await SentMovie(Alice, DuneTwo);
            var search = await Ask(Alice, "movie", "dune");

            await Arrived(request);

            PostedAfter(search).Should().BeEmpty("nothing is posted below an open search");
            Reload(request.Id).Status.Should().Be(RequestStatus.Available);

            var details = (await ChooseOn(Alice, search, "req-pick:movie:dune", Dune.ToString())).Responder.MessageId.Value;
            PostedAfter(details).Should().BeEmpty("the title's card is open too");

            await ClickOn(Alice, details, $"req-make:movie:{Dune}");

            var posted = PostedAfter(details).Should().ContainSingle().Subject;
            posted.Should().StartWith($"<@{Alice}>", "the ping comes with it").And.Contain("Available");
        }

        [Test]
        public async Task a_search_left_alone_turns_gray_lets_the_message_through_and_still_works()
        {
            var request = await SentMovie(Alice, DuneTwo);
            var search = await Ask(Alice, "movie", "dune");
            EdgeOf(search).Should().Be(OpenCardLook.Color);
            await Arrived(request);

            await LeftFor(TimeSpan.FromMinutes(4));
            PostedAfter(search).Should().BeEmpty();
            EdgeOf(search).Should().Be(OpenCardLook.Color);

            await LeftFor(TimeSpan.FromMinutes(1));
            PostedAfter(search).Should().ContainSingle().Which.Should().Contain("Available");
            EdgeOf(search).Should().Be(OpenCardLook.LeftColor);

            var details = (await ChooseOn(Alice, search, "req-pick:movie:dune", Dune.ToString())).Responder.MessageId.Value;
            EdgeOf(details).Should().Be(OpenCardLook.Color, "a press makes it pink again");
            Channel.MessageIds.Should().NotContain(search, "the title's card took its place");
        }

        [Test]
        public async Task a_press_starts_the_five_minutes_over()
        {
            var request = await SentMovie(Alice, DuneTwo);
            var card = await Ask(Alice, "movie", $"tmdb:{Dune}");
            await Arrived(request);

            await LeftFor(TimeSpan.FromMinutes(4));
            await ClickOn(Alice, card, "req-res:movie:dune");
            await LeftFor(TimeSpan.FromMinutes(4));

            PostedAfter(card).Should().BeEmpty();
        }

        [Test]
        public async Task two_updates_about_one_request_are_one_message_as_it_stands_by_then()
        {
            await PendingMovie(Alice, DuneTwo);
            var request = RequestStore.All().Single();
            var search = await Ask(Alice, "movie", "dune");

            await AdminButton($"req-approve:{request.Id}");
            request = Reload(request.Id);
            await Arrived(request);
            await LeftFor(TimeSpan.FromMinutes(5));

            PostedAfter(search).Should().ContainSingle().Which.Should().Contain("Available");
            Channel.Messages.Count(m => m.Content?.Contains($"#{request.Id}") == true).Should().Be(1, "the request's own message is the one that moved");
        }

        [Test]
        public async Task updates_are_posted_in_the_order_they_happened()
        {
            var first = await SentMovie(Alice, DuneTwo);
            Radarr.Catalog.Add(new MediaLookupResult { Title = "Another", TmdbId = ThirtySix, Year = 2020 });
            var second = await SentMovie(Alice, ThirtySix);
            var search = await Ask(Alice, "movie", "dune");

            await Arrived(second);
            Now += TimeSpan.FromSeconds(1);
            await Arrived(first);
            await LeftFor(TimeSpan.FromMinutes(5));

            var posted = PostedAfter(search);
            posted.Should().HaveCount(2);
            posted[0].Should().Contain($"#{second.Id}");
            posted[1].Should().Contain($"#{first.Id}");
        }

        [Test]
        public async Task a_restart_while_one_waits_posts_it_once()
        {
            var request = await SentMovie(Alice, DuneTwo);
            var search = await Ask(Alice, "movie", "dune");
            await Arrived(request);

            Restart();
            await OpenCards.CheckAsync();
            PostedAfter(search).Should().BeEmpty("the search is still open");

            await LeftFor(TimeSpan.FromMinutes(5));
            await OpenCards.CheckAsync();
            PostedAfter(search).Should().ContainSingle().Which.Should().Contain("Available");
            EdgeOf(search).Should().Be(OpenCardLook.LeftColor);

            // What was sent before the restart still finds its message: a later change edits it in place.
            var message = ulong.Parse(Reload(request.Id).MessageId);
            (await Discord.EditMessageAsync(Channel.Id, message, new InteractionReply { Content = "changed" })).Should().BeTrue();
            PostedAfter(search).Should().Equal("changed");
        }

        [Test]
        public async Task nothing_waits_for_someone_elses_search_or_in_other_channels()
        {
            var request = await SentMovie(Bob, DuneTwo);
            await Ask(Alice, "movie", "dune");

            await Arrived(request);

            Latest(Bob).Content.Should().Contain("Available");
            (await Discord.SendMessageAsync(AdminChannel, new InteractionReply { Content = "for admins" })).Should().Be(Admins.MessageIds[^1]);
        }

        [Test]
        public async Task while_discord_is_away_it_goes_on_waiting()
        {
            var request = await SentMovie(Alice, DuneTwo);
            var search = await Ask(Alice, "movie", "dune");
            await Arrived(request);

            Discord.IsConnected = false;
            await LeftFor(TimeSpan.FromMinutes(5));
            PostedAfter(search).Should().BeEmpty();

            Discord.IsConnected = true;
            await OpenCards.CheckAsync();
            PostedAfter(search).Should().ContainSingle();
        }

        [Test]
        public async Task one_discord_fails_to_post_is_tried_again_and_nothing_overtakes_it()
        {
            var first = await SentMovie(Alice, DuneTwo);
            Radarr.Catalog.Add(new MediaLookupResult { Title = "Another", TmdbId = ThirtySix, Year = 2020 });
            var second = await SentMovie(Alice, ThirtySix);
            var search = await Ask(Alice, "movie", "dune");
            await Arrived(first);

            Discord.FailSends = true;
            await LeftFor(TimeSpan.FromMinutes(5));
            PostedAfter(search).Should().BeEmpty();

            Discord.FailSends = false;
            Now += TimeSpan.FromSeconds(1);
            await Arrived(second);
            PostedAfter(search).Should().BeEmpty("the first one is still to come");

            await LeftFor(TimeSpan.FromMinutes(1));
            var posted = PostedAfter(search);
            posted.Should().HaveCount(2);
            posted[0].Should().Contain($"#{first.Id}");
            posted[1].Should().Contain($"#{second.Id}");
        }

        [Test]
        public async Task one_discord_never_takes_is_given_up_after_a_day()
        {
            var request = await SentMovie(Alice, DuneTwo);
            await Ask(Alice, "movie", "dune");
            await Arrived(request);

            Discord.FailSends = true;
            await LeftFor(TimeSpan.FromDays(1));
            Discord.FailSends = false;

            var sent = await Discord.SendMessageAsync(Channel.Id, new InteractionReply { Content = "next" });
            Channel.MessageIds[^1].Should().Be(sent, "nothing is held behind it any more");
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public async Task an_open_season_picker_whose_message_changes_loses_its_pink_edge_and_lets_updates_through()
        {
            await SentMovie(Alice, DuneTwo);
            var request = RequestStore.All().Single();
            var message = ulong.Parse(request.MessageId);
            var picture = new InteractionEmbed { Title = "A show", Color = OpenCardLook.Color };
            await Discord.EditNowAsync(Channel.Id, message, new InteractionReply { Embeds = { picture } });
            OpenCards.Show(new OpenCard { ChannelId = Channel.Id.ToString(), MessageId = message.ToString(), LastPress = Now, Shown = OpenCardLook.Store(new InteractionReply { IsOpen = true, Embeds = { picture } }) }, null);
            await Discord.SendMessageAsync(Channel.Id, new InteractionReply { Content = "news" });
            PostedAfter(message).Should().BeEmpty();

            await Mocker.Resolve<IRequestService>().RefreshOwnerMessageAsync(request);

            EdgeOf(message).Should().NotBe(OpenCardLook.Color).And.NotBe(OpenCardLook.LeftColor);
            Message(Alice, message).Embeds.Single().Title.Should().Be("A show");
            PostedAfter(message).Should().Equal("news");
        }

        [Test]
        public async Task an_available_title_from_the_results_needs_nothing()
        {
            var request = await SentMovie(Alice, Dune);
            await Arrived(request);
            var search = await Ask(Alice, "movie", "dune");

            var details = (await ChooseOn(Alice, search, "req-pick:movie:dune", Dune.ToString())).Responder.MessageId.Value;

            Message(Alice, details).Buttons.Should().ContainSingle(b => b.Label == DiscordText.BackToResults);
            EdgeOf(details).Should().Be(RequestCards.DetailColor);
            OpenCards.MustWait(Channel.Id).Should().BeFalse();
        }

        [Test]
        public async Task a_finished_request_has_its_states_color_and_back_to_the_results_is_pink()
        {
            var search = await Ask(Alice, "movie", "dune");
            var results = Message(Alice, search).Cards.Single();
            results.Text.Should().Contain(DiscordText.SearchResults(ContentType.Movie, "dune", 2));
            results.Menu.Options.Should().HaveCount(2, "the menu is inside the box");

            var details = (await ChooseOn(Alice, search, results.Menu.CustomId, Dune.ToString())).Responder.MessageId.Value;
            await ClickOn(Alice, details, Message(Alice, details).Buttons.Single(b => b.Label == DiscordText.BackToResults).CustomId);
            EdgeOf(details).Should().Be(OpenCardLook.Color);

            var again = (await ChooseOn(Alice, details, results.Menu.CustomId, Dune.ToString())).Responder.MessageId.Value;
            EdgeOf(again).Should().Be(OpenCardLook.Color);

            await ClickOn(Alice, again, $"req-make:movie:{Dune}");
            EdgeOf(again).Should().NotBe(OpenCardLook.Color).And.NotBe(OpenCardLook.LeftColor);
            OpenCards.MustWait(Channel.Id).Should().BeFalse();
        }

        [Test]
        public async Task a_title_with_nothing_to_press_is_not_open()
        {
            await PendingMovie(Alice, Dune);

            var card = await Ask(Alice, "movie", $"tmdb:{Dune}");

            EdgeOf(card).Should().Be(RequestCards.DetailColor);
            OpenCards.MustWait(Channel.Id).Should().BeFalse();
        }

        [TestCase(ReplaceRoutes.Command)]
        [TestCase(UpgradeRoutes.Command)]
        [TestCase(RepairRoutes.Command)]
        [TestCase(SubtitleRoutes.Command)]
        public async Task each_commands_card_is_open_until_it_is_cancelled(string command)
        {
            var request = await SentMovie(Alice, DuneTwo);
            var library = DuneInTheLibrary();
            var run = await Harness.SendAsync(UserCommand(command, Alice).WithOption("title", $"{Instance("Radarr").Id}:{library}"));
            var card = run.Responder.MessageId.Value;
            var shown = Discord.PrivateMessages[card];

            EdgeOf(shown).Should().Be(OpenCardLook.Color);
            shown.Cards.Single().Buttons.Should().NotBeEmpty();
            var before = Channel.MessageIds[^1];
            await Arrived(request);
            Channel.MessageIds[^1].Should().Be(before, "nothing new is posted");

            await LeftFor(TimeSpan.FromMinutes(5));
            EdgeOf(Discord.PrivateMessages[card]).Should().Be(OpenCardLook.LeftColor);
            Channel.MessageIds[^1].Should().NotBe(before);
            Latest(Alice).Content.Should().Contain("Available");

            var cancel = shown.Cards.Single().Buttons.Single(b => b.CustomId.EndsWith("cancel")).CustomId;
            await ClickOn(Alice, card, cancel);
            Discord.PrivateMessages.Should().NotContainKey(card);
            OpenCards.IsCard(card).Should().BeFalse();
        }

        [Test]
        public async Task a_note_beside_a_gray_card_makes_it_pink_again()
        {
            var run = await Harness.SendAsync(UserCommand(ReplaceRoutes.Command, Alice).WithOption("title", $"{Instance("Radarr").Id}:{DuneInTheLibrary()}"));
            var card = run.Responder.MessageId.Value;
            await LeftFor(TimeSpan.FromMinutes(5));

            var go = Discord.PrivateMessages[card].Cards.Single().Buttons[0].CustomId;
            var press = await ClickOn(Alice, card, go);

            press.LastReply.Content.Should().Be(DiscordText.ReplacePickFirst);
            EdgeOf(Discord.PrivateMessages[card]).Should().Be(OpenCardLook.Color);
            OpenCards.MustWait(Channel.Id).Should().BeTrue();
        }

        [Test]
        public async Task the_remove_card_is_open_until_the_vote_starts()
        {
            var request = await DownloadedMovie();
            var ownMessage = ulong.Parse(Reload(request.Id).MessageId);

            var run = await ClickOn(Alice, ownMessage, $"{RemovalRoutes.User}:{request.Id}");
            var card = run.Responder.MessageId.Value;
            EdgeOf(Discord.PrivateMessages[card]).Should().Be(OpenCardLook.Color);

            await ClickOn(Alice, card, Discord.PrivateMessages[card].Cards.Single().Buttons[0].CustomId);
            OpenCards.MustWait(Channel.Id).Should().BeFalse();
        }

        [Test]
        public async Task pressing_remove_twice_leaves_one_card_open()
        {
            var request = await DownloadedMovie();
            var ownMessage = ulong.Parse(Reload(request.Id).MessageId);
            var remove = $"{RemovalRoutes.User}:{request.Id}";

            var first = (await ClickOn(Alice, ownMessage, remove)).Responder.MessageId.Value;
            var second = (await ClickOn(Alice, ownMessage, remove)).Responder.MessageId.Value;

            OpenCards.IsCard(first).Should().BeFalse("it's gone from Discord");
            OpenCards.IsCard(second).Should().BeTrue();
        }

        [Test]
        public async Task a_question_about_a_removal_that_waited_keeps_its_full_time()
        {
            var request = await DownloadedMovie();
            await Ask(Alice, "movie", "dune");
            await AdminStart(request);
            var asked = Proposal();
            asked.Status.Should().Be(RemovalStatus.AwaitingRequester);

            await LeftFor(TimeSpan.FromMinutes(5));
            await Task.WhenAll(Told);

            Proposal().AnswerBy.Should().Be(asked.AnswerBy.Value + TimeSpan.FromMinutes(5));
        }

        [Test]
        public async Task a_vote_that_waited_keeps_its_full_time()
        {
            var request = await DownloadedMovie();
            var search = await Ask(Bob, "movie", "dune");
            await UserStartVote(Alice, request.Id);
            Proposal().Status.Should().Be(RemovalStatus.Voting);
            ChannelFor(Bob).MessageIds[^1].Should().Be(search, "the vote waits");

            await LeftFor(TimeSpan.FromMinutes(5));
            await Task.WhenAll(Told);

            var closes = Now + Mocker.Resolve<IRemovalSettings>().VoteWindow;
            Proposal().WindowClosesAt.Should().Be(closes);
            Latest(Bob).Content.Should().Contain(DiscordText.RemovalPrompt(Proposal(), closes, false), "it says the new time");
        }
    }
}
