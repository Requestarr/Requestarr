using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Events;
using Requestarr.Core.Admin;
using Requestarr.Core.Anime;
using Requestarr.Core.Audit;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Handlers;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;

namespace Requestarr.Core.Test.Anime
{
    // Switching an anime show's language means a new download, so members only ask: the ask waits in the admin queue
    // until an admin approves (the Sonarr tag changes, everyone on the show is told) or denies (whoever asked is told).
    // Admins can switch a show themselves.
    [TestFixture]
    public class LanguageSwitchFixture : AnimeScenario
    {
        private ulong FeedChannel => ulong.Parse(Config.FeedChannelId);

        private IAuditRepository Audit => Mocker.Resolve<IAuditRepository>();

        private LanguageSwitchService Switches => (LanguageSwitchService)Mocker.Resolve<ILanguageSwitchService>();

        [Test]
        public async Task an_ask_waits_for_an_admin_and_changes_nothing_yet()
        {
            var tags = await SetUp();
            await RequestAnime(Alice);
            var id = Sonarr.SeriesTags.Keys.Single();

            var run = await AskLanguage(Bob, "s");

            run.LastReply.Content.Should().Be(DiscordText.LanguageAsked("One Piece (1999)", AnimeLanguage.Sub));
            Sonarr.SeriesTags[id].Should().Equal(tags.Dub);
            RequestFor().Language.Should().Be(AnimeLanguage.Dub);

            var ask = PendingAsk();
            ask.UserId.Should().Be(UserFor(Bob).Id);
            ask.RequestId.Should().Be(RequestFor().Id);
            Mocker.Resolve<IAdminQueue>().Items().Select(i => i.Key).Should().Contain($"l{ask.Id}");
            AdminCard(ask).Buttons.Select(b => b.CustomId).Should().Equal($"req-lang-approve:{ask.Id}", $"req-lang-deny:{ask.Id}");
            Audit.All().Should().Contain(a => a.Action == LanguageSwitchService.AskAction);
        }

        [Test]
        public async Task while_an_ask_waits_the_card_says_so_and_asking_again_adds_nothing()
        {
            await SetUp();
            await RequestAnime(Alice);
            await AskLanguage(Bob, "s");

            var again = await AskLanguage(Alice, "s");

            again.LastReply.Content.Should().Be(DiscordText.LanguageAskAlreadyWaiting("One Piece (1999)", AnimeLanguage.Sub));
            LanguageAsks.All().Should().ContainSingle();
            var card = (await Harness.SendAsync(Search(Alice, "tv", $"tvdb:{OnePiece}"))).LastReply;
            card.Content.Should().Contain(DiscordText.LanguageAskWaiting(AnimeLanguage.Sub, "bob"));
            card.Buttons.Should().NotContain(b => b.CustomId.StartsWith(RequestRoutes.TvLanguage));
        }

        [Test]
        public async Task asking_for_the_language_it_already_has_is_refused()
        {
            await SetUp();
            await RequestAnime(Alice);

            var run = await AskLanguage(Bob, "d");

            run.LastReply.Content.Should().Be(DiscordText.LanguageAlreadySet("One Piece (1999)", AnimeLanguage.Dub));
            LanguageAsks.All().Should().BeEmpty();
        }

        [Test]
        public async Task approving_switches_the_sonarr_tag_keeps_the_owners_tags_and_tells_everyone()
        {
            var tags = await SetUp();
            var id = Sonarr.AddToLibrary(OnePiece, "anime", 41, tags.Dub);
            await AskLanguage(Bob, "s");
            var ask = PendingAsk();

            var approved = await DecideAsk(RequestRoutes.ApproveLanguage, ask.Id);

            approved.LastReply.Content.Should().Contain("is now **Sub**");
            Sonarr.SeriesTags[id].Should().BeEquivalentTo(new[] { 41, tags.Sub });
            Latest(Bob).Content.Should().StartWith($"<@{Bob}>").And.Contain(DiscordText.AnimeSwitchedNotice("One Piece (1999)", AnimeLanguage.Sub));
            LanguageAsks.Get(ask.Id).Status.Should().Be(LanguageSwitchStatus.Approved);
            AdminCard(ask).Content.Should().StartWith("✅ **Switched**");
            AdminCard(ask).Buttons.Should().BeEmpty();
            Mocker.Resolve<IAdminQueue>().Items().Should().NotContain(i => i.Key == $"l{ask.Id}");
            Audit.All().Should().Contain(a => a.Action == LanguageSwitchService.SwitchAction);
        }

        [Test]
        public async Task approving_reposts_the_request_messages_of_everyone_on_it()
        {
            await SetUp();
            await AddUser(Moderator);
            await SetAccess(Moderator, "tv", "auto");
            var alices = await RequestAnime(Alice);
            var bobs = await Ask(Bob, "tv", $"tvdb:{OnePiece}");
            await ClickOn(Bob, bobs, $"req-follow:tv:{OnePiece}");
            await AskLanguage(Moderator, "s");

            await DecideAsk(RequestRoutes.ApproveLanguage, PendingAsk().Id);

            RequestFor().Language.Should().Be(AnimeLanguage.Sub);
            ChannelFor(Alice).MessageIds.Should().NotContain(alices);
            Latest(Alice).Content.Should().StartWith($"<@{Alice}>").And.Contain(DiscordText.LanguageLine(AnimeLanguage.Sub)).And.Contain(DiscordText.AnimeSwitchedNote(AnimeLanguage.Sub));
            Latest(Bob).Content.Should().StartWith($"<@{Bob}>").And.Contain(DiscordText.AnimeSwitchedNote(AnimeLanguage.Sub));
            Latest(Moderator).Content.Should().Contain(DiscordText.AnimeSwitchedNotice("One Piece (1999)", AnimeLanguage.Sub), "whoever asked hears it too");
        }

        // A switch right after the request that added the show: Requestarr's lookup doesn't show it in the library yet,
        // so the series is found in Sonarr by its TVDB ID and its tag still changes.
        [Test]
        public async Task approving_right_after_the_show_was_added_still_writes_the_tag()
        {
            var tags = await SetUp();
            await RequestAnime(Alice);
            var id = Sonarr.SeriesTags.Keys.Single();
            Sonarr.LookupMissesLibrary = true;
            await AskLanguage(Bob, "s");

            await DecideAsk(RequestRoutes.ApproveLanguage, PendingAsk().Id);

            Sonarr.SeriesTags[id].Should().Equal(tags.Sub);
            RequestFor().Language.Should().Be(AnimeLanguage.Sub);
        }

        [Test]
        public async Task denying_changes_nothing_and_tells_whoever_asked()
        {
            var tags = await SetUp();
            await RequestAnime(Alice);
            var id = Sonarr.SeriesTags.Keys.Single();
            await AskLanguage(Bob, "s");
            var ask = PendingAsk();

            var denied = await DecideAsk(RequestRoutes.DenyLanguage, ask.Id);

            denied.LastReply.Content.Should().Be(DiscordText.LanguageAskDenied(LanguageAsks.Get(ask.Id), "bob"));
            Sonarr.SeriesTags[id].Should().Equal(tags.Dub);
            RequestFor().Language.Should().Be(AnimeLanguage.Dub);
            Latest(Bob).Content.Should().Be($"<@{Bob}> {DiscordText.LanguageAskDeniedNotice("One Piece (1999)", AnimeLanguage.Sub)}");
            AdminCard(ask).Content.Should().StartWith("⛔ **Not switched**");
            Audit.All().Should().Contain(a => a.Action == LanguageSwitchService.DenyAction);
        }

        [Test]
        public async Task a_late_click_on_a_decided_ask_changes_nothing()
        {
            var tags = await SetUp();
            await RequestAnime(Alice);
            await AskLanguage(Bob, "s");
            var ask = PendingAsk();
            await DecideAsk(RequestRoutes.DenyLanguage, ask.Id);

            var late = await DecideAsk(RequestRoutes.ApproveLanguage, ask.Id);

            late.LastReply.Content.Should().Be(DiscordText.LanguageAskAlreadyDecided(LanguageAsks.Get(ask.Id)));
            Sonarr.SeriesTags.Values.Single().Should().Equal(tags.Dub);
        }

        // Gone from Sonarr since the ask, with no open request: nothing is switched, nobody is told, and it keeps waiting.
        [Test]
        public async Task approving_an_ask_for_a_show_that_is_gone_switches_nothing()
        {
            var tags = await SetUp();
            Sonarr.AddToLibrary(OnePiece, "anime", tags.Dub);
            await AskLanguage(Bob, "s");
            var ask = PendingAsk();
            Sonarr.Catalog.Single(c => c.TvdbId == OnePiece).LibraryId = null;

            var approved = await DecideAsk(RequestRoutes.ApproveLanguage, ask.Id);

            approved.LastReply.Content.Should().Be(DiscordText.NothingToSwitch("One Piece (1999)", "Sonarr"));
            LanguageAsks.Get(ask.Id).Status.Should().Be(LanguageSwitchStatus.Pending);
            Audit.All().Should().NotContain(a => a.Action == LanguageSwitchService.SwitchAction);
        }

        // The event aggregator tells the service when a request changes; here it's told as the aggregator would.
        [Test]
        public async Task a_waiting_ask_closes_when_its_request_is_cancelled_and_whoever_asked_is_told()
        {
            await SetAccess(Alice, "tv", "approval");
            await SetUp();
            var alices = await RequestAnime(Alice);
            await AskLanguage(Bob, "s");
            var ask = PendingAsk();

            await ClickOn(Alice, alices, $"{RequestRoutes.Cancel}:{RequestFor().Id}");
            Switches.HandleAsync(new ModelEvent<Request>(RequestFor(), ModelAction.Updated));

            LanguageAsks.Get(ask.Id).Status.Should().Be(LanguageSwitchStatus.Closed);
            Mocker.Resolve<IAdminQueue>().Items().Should().NotContain(i => i.Key == $"l{ask.Id}");
            Latest(Bob).Content.Should().Be($"<@{Bob}> {DiscordText.LanguageAskClosedNotice("One Piece (1999)", AnimeLanguage.Sub)}");
            AdminCard(ask).Content.Should().StartWith("⏹️ **Closed**");
            AdminCard(ask).Buttons.Should().BeEmpty();
            Audit.All().Should().Contain(a => a.Action == LanguageSwitchService.CloseAction);
        }

        [Test]
        public async Task a_change_to_a_request_still_open_leaves_its_ask_waiting()
        {
            await SetUp();
            await RequestAnime(Alice);
            await AskLanguage(Bob, "s");

            Switches.HandleAsync(new ModelEvent<Request>(RequestFor(), ModelAction.Updated));

            PendingAsk().Status.Should().Be(LanguageSwitchStatus.Pending);
        }

        [Test]
        public async Task the_admin_queue_walk_approves_an_ask()
        {
            var tags = await SetUp();
            await RequestAnime(Alice);
            await AskLanguage(Bob, "s");
            var ask = PendingAsk();

            var walk = await AdminButton(PanelRoutes.AdminQueue);
            walk.LastReply.Content.Should().Contain(DiscordText.LanguageAskWaitingSince(ask, "bob", "Sonarr"));
            await AdminButton(walk.LastReply.Buttons.Single(b => b.CustomId.StartsWith($"{WalkRoutes.Do}:lang-a:")).CustomId);

            Sonarr.SeriesTags.Values.Single().Should().Equal(tags.Sub);
            LanguageAsks.Get(ask.Id).Status.Should().Be(LanguageSwitchStatus.Approved);
        }

        [Test]
        public async Task an_admin_switches_a_show_from_its_feed_card()
        {
            var tags = await SetUp();
            await RequestAnime(Alice);
            var request = RequestFor();
            var feedCard = Discord.Channels[FeedChannel].Messages[^1];
            feedCard.Buttons.Select(b => (b.Label, b.CustomId)).Should().Contain(("Switch to Sub", $"req-lang-switch:{request.Id}:s"));

            var run = await Harness.SendAsync(FakeInteraction.Button($"req-lang-switch:{request.Id}:s").By(FakeDiscordGuild.Owner, "owner").InGuild(FakeDiscordGuild.Guild).InChannel(FeedChannel));

            run.LastReply.Content.Should().Contain("is now **Sub**");
            Sonarr.SeriesTags.Values.Single().Should().Equal(tags.Sub);
            RequestFor().Language.Should().Be(AnimeLanguage.Sub);
            Latest(Alice).Content.Should().Contain(DiscordText.AnimeSwitchedNote(AnimeLanguage.Sub));
            Discord.Channels[FeedChannel].Messages[^1].Buttons.Select(b => b.CustomId).Should().Contain($"req-lang-switch:{request.Id}:d");

            var again = await Harness.SendAsync(FakeInteraction.Button($"req-lang-switch:{request.Id}:s").By(FakeDiscordGuild.Owner, "owner").InGuild(FakeDiscordGuild.Guild).InChannel(FeedChannel));
            again.LastReply.Content.Should().Be(DiscordText.LanguageAlreadySet(request.Label, AnimeLanguage.Sub), "a second click changes nothing");
        }

        [Test]
        public async Task an_admins_switch_settles_an_ask_for_the_same_language()
        {
            await SetUp();
            await RequestAnime(Alice);
            await AskLanguage(Bob, "s");
            var ask = PendingAsk();

            await Harness.SendAsync(FakeInteraction.Button($"req-lang-switch:{RequestFor().Id}:s").By(FakeDiscordGuild.Owner, "owner").InGuild(FakeDiscordGuild.Guild).InChannel(FeedChannel));

            LanguageAsks.Get(ask.Id).Status.Should().Be(LanguageSwitchStatus.Approved);
            Latest(Bob).Content.Should().Contain(DiscordText.AnimeSwitchedNotice("One Piece (1999)", AnimeLanguage.Sub));
        }

        [Test]
        public async Task members_cant_press_the_admins_buttons()
        {
            await SetUp();
            await RequestAnime(Alice);
            await AskLanguage(Bob, "s");

            var run = await Harness.SendAsync(FakeInteraction.Button($"req-lang-approve:{PendingAsk().Id}").By(Bob).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Bob)));

            run.LastReply.Content.Should().Be(DiscordText.AdminOnly);
            PendingAsk().Status.Should().Be(LanguageSwitchStatus.Pending);
        }

        private InteractionReply AdminCard(LanguageSwitch ask)
        {
            var channel = Discord.Channels[AdminChannel];
            return channel.Messages[channel.MessageIds.IndexOf(ulong.Parse(LanguageAsks.Get(ask.Id).CardMessageId))];
        }
    }
}
