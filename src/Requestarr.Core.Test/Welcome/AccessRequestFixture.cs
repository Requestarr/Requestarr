using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Access;
using Requestarr.Core.Admin;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Welcome
{
    // The welcome message says what Requestarr is and has Request access. A request goes to the admin as a card and an
    // /admin requests item; the admin approves with real access levels (the person is added exactly as from the panel)
    // or denies with a reason, and the person hears privately. One open request; after a denial, a cooldown.
    [TestFixture]
    public class AccessRequestFixture : WelcomeScenario
    {
        private InteractionReply WelcomeMessage => PanelIn(Discord.Channels[WelcomeChannel]);

        private InteractionReply[] RequestCards => AdminRoom.Messages.Where(m => m.Content != null && m.Content.StartsWith("🙋")).ToArray();

        private void Disconnect(string instance)
        {
            var backends = Mocker.Resolve<IBackendRepository>();
            var connected = backends.FindByName(instance);
            connected.Enable = false;
            backends.Update(connected);
        }

        [Test]
        public void the_welcome_message_has_the_owners_words_and_one_button()
        {
            WelcomeMessage.Cards.Single().Text.Should().Be(
                "# Welcome to Requestarr\n" +
                "Ask for a movie or a show, and it's added to the library.\n\n" +
                "**Get started in 3 steps**\n" +
                "1. Press **Request access**, choose the media types you want access to, and press **Send**.\n" +
                "2. An admin reviews your request. When it's approved, you get a private message with a link to your own private channel.\n" +
                "3. Open your channel. A welcome message there shows you how to make requests and use the help guide.\n\n" +
                "**Already have access?**\n" +
                "Your channel is under **Requestarr Users**.");
            WelcomeMessage.Cards.Single().Color.Should().Be(DiscordText.WelcomeColor);
            WelcomeMessage.Cards.Single().Buttons.Select(b => (b.Label, b.CustomId)).Should().Equal((DiscordText.RequestAccessLabel, WelcomeRoutes.Request));
            PanelIn(Discord.Channels[BlockedChannel]).Cards.Single().Text.Should().Be(DiscordText.BlockedMessage).And.StartWith("## ");
            PanelIn(Discord.Channels[BlockedChannel]).Cards.Single().Color.Should().Be(DiscordText.BlockedColor);
            Discord.Channels[WelcomeChannel].Messages.Should().ContainSingle("the one message the bot keeps current");
        }

        [TestCase("Ask for a movie, a show or music, and it's added to the library.", ContentType.Movie, ContentType.Tv, ContentType.Music)]
        [TestCase("Ask for a movie or music, and it's added to the library.", ContentType.Movie, ContentType.Music)]
        [TestCase("Ask for music, and it's added to the library.", ContentType.Music)]
        [TestCase("Ask for a movie or a show, and it's added to the library.")]
        public void the_first_line_names_only_whats_offered(string line, params ContentType[] offered)
        {
            WelcomeText.Channel(offered).Split('\n')[1].Should().Be(line);
        }

        [Test]
        public void with_one_kind_there_is_nothing_to_choose()
        {
            WelcomeText.Channel(new[] { ContentType.Tv }).Should().Contain("\n1. Press **Request access**, then **Send**.\n2. An admin");
        }

        [Test]
        public async Task send_untouched_asks_for_everything_offered()
        {
            var form = (await Press(Carol)).LastReply;

            form.Ephemeral.Should().BeTrue();
            form.Content.Should().Be("**What do you want to be able to ask for?**\nEverything is picked. Remove what you don't want, or just press **Send**. You'll choose titles after you're let in.");
            form.SelectMenu.Options.Select(o => (o.Label, o.Default)).Should().Equal(("Movies", true), ("TV", true));
            form.Buttons.Select(b => b.Label).Should().Equal("Send", "Add a note");

            var sent = (await PressOn(Carol, form, WelcomeRoutes.Send)).LastReply;

            sent.Content.Should().Be("**Sent. Now an admin takes a look**\nYou asked for movies and TV shows. There's nothing else to do. When you're let in, you'll get a private message with a link to your channel.");
            sent.Buttons.Select(b => (b.Label, b.CustomId)).Should().Equal(("Change what I asked for", $"{WelcomeRoutes.Change}:{LastRequest.Id}"));
            LastRequest.ContentTypes.Should().Equal(ContentType.Movie, ContentType.Tv);
            LastRequest.Note.Should().BeNull();
        }

        [Test]
        public async Task with_one_kind_connected_there_is_no_menu()
        {
            Disconnect("Sonarr");
            var form = (await Press(Carol)).LastReply;

            form.Content.Should().Be("You're asking to request movies. You'll choose titles after you're let in.");
            form.SelectMenu.Should().BeNull();

            await PressOn(Carol, form, WelcomeRoutes.Send);
            LastRequest.ContentTypes.Should().Equal(ContentType.Movie);
        }

        [Test]
        public async Task with_nothing_connected_the_form_still_sends()
        {
            Disconnect("Sonarr");
            Disconnect("Radarr");
            Disconnect("Radarr 4K");
            var form = (await Press(Carol)).LastReply;
            form.SelectMenu.Should().BeNull();

            (await PressOn(Carol, form, WelcomeRoutes.Send)).LastReply.Content.Should().Be("**Sent. Now an admin takes a look**\nThere's nothing else to do. When you're let in, you'll get a private message with a link to your channel.");
            LastRequest.ContentTypes.Should().BeEmpty();
        }

        [Test]
        public async Task a_waiting_request_is_changed_in_place_on_the_same_card()
        {
            var sent = (await AskForAccess(Carol, "Friend of Alice")).LastReply;
            var asked = LastRequest;
            Now = Now.AddHours(2);

            var form = (await PressOn(Carol, sent, WelcomeRoutes.Change)).LastReply;
            form.Content.Should().EndWith("Your note: “Friend of Alice”");
            form.SelectMenu.Options.Select(o => o.Default).Should().Equal(true, true);
            (await PressOn(Carol, form, WelcomeRoutes.Note)).Responder.LastModal.Fields.Single().Value.Should().Be("Friend of Alice");

            var picked = await Pick(Carol, form, "tv");
            picked.Content.Should().Contain("Pick what you want, then press **Send**.");
            var changed = (await PressOn(Carol, picked, WelcomeRoutes.Send)).LastReply;

            changed.Content.Should().Contain("You asked for TV shows.");
            (LastRequest.Id, LastRequest.Requested, LastRequest.Note).Should().Be((asked.Id, asked.Requested, "Friend of Alice"), "the same request, as old as it was");
            LastRequest.ContentTypes.Should().Equal(ContentType.Tv);
            RequestCards.Should().ContainSingle("no second card and no new ping").Which.Content.Should().Contain("Would like: TV\n").And.Contain("Friend of Alice");
            LastRequest.CardMessageId.Should().Be(asked.CardMessageId);
            RequestCards.Single().Buttons.Should().HaveCount(2, "it still waits");

            await SendWithNote(Carol, form, string.Empty);
            LastRequest.Note.Should().BeNull("the note can be taken out again");
            AuditTrail.Count(a => a.Action == "access.change").Should().Be(2);
        }

        [Test]
        public async Task pressing_request_access_again_offers_the_same_change()
        {
            await AskForAccess(Carol, null, "movie");

            var again = (await Press(Carol)).LastReply;

            (await PressOn(Carol, again, WelcomeRoutes.Change)).LastReply.SelectMenu.Options.Single(o => o.Default).Value.Should().Be("movie");
        }

        [Test]
        public async Task a_request_answered_while_the_form_is_open_isnt_changed()
        {
            var sent = (await AskForAccess(Carol, null, "movie")).LastReply;
            var form = (await PressOn(Carol, sent, WelcomeRoutes.Change)).LastReply;
            await Approve(LastRequest.Id, ("movie", "auto"));

            var told = DiscordText.WelcomeAlreadyIn(UserFor(Carol).PrivateChannelId);
            (await PressOn(Carol, form, WelcomeRoutes.Send)).LastReply.Content.Should().Be(told);
            (await SendWithNote(Carol, form, "too late")).LastReply.Content.Should().Be(told);
            (await PressOn(Carol, sent, WelcomeRoutes.Change)).LastReply.Content.Should().Be(told);
            LastRequest.Note.Should().BeNull();
        }

        [Test]
        public async Task a_request_declined_while_the_form_is_open_says_so()
        {
            var sent = (await AskForAccess(Carol, null, "movie")).LastReply;
            var form = (await PressOn(Carol, sent, WelcomeRoutes.Change)).LastReply;
            await Deny(LastRequest.Id, "Family only");

            (await PressOn(Carol, form, WelcomeRoutes.Send)).LastReply.Content.Should().StartWith("Your Requestarr access request was declined: Family only. You can ask again");
            LastRequest.Status.Should().Be(AccessRequestState.Denied);
        }

        [Test]
        public async Task someone_an_admin_added_meanwhile_changes_nothing_and_hears_theyre_in()
        {
            var sent = (await AskForAccess(Carol, null, "movie")).LastReply;
            var form = (await PressOn(Carol, sent, WelcomeRoutes.Change)).LastReply;
            await Mocker.Resolve<IUserManagementService>().AddAsync(Carol, new Dictionary<ContentType, AccessState>(), Actor.System);

            var told = DiscordText.WelcomeAlreadyIn(UserFor(Carol).PrivateChannelId);
            (await SendWithNote(Carol, form, "too late")).LastReply.Content.Should().Be(told);
            (await PressOn(Carol, sent, WelcomeRoutes.Change)).LastReply.Content.Should().Be(told);
            LastRequest.Note.Should().BeNull();
        }

        [Test]
        public async Task someone_let_in_and_removed_since_is_sent_back_to_the_button()
        {
            var sent = (await AskForAccess(Carol, null, "movie")).LastReply;
            await Approve(LastRequest.Id, ("movie", "auto"));
            await Mocker.Resolve<IUserManagementService>().RemoveAsync(Carol, Actor.System);

            (await PressOn(Carol, sent, WelcomeRoutes.Change)).LastReply.Content.Should().Be(DiscordText.WelcomeFormChanged);
        }

        [Test]
        public async Task a_request_for_none_of_the_kinds_isnt_changed_to_all_of_them()
        {
            var sent = (await AskForAccess(Carol, null, "movie")).LastReply;
            var waiting = LastRequest;
            waiting.ContentTypes = new List<ContentType>();
            Mocker.Resolve<IAccessRequestRepository>().Update(waiting);

            var form = (await PressOn(Carol, sent, WelcomeRoutes.Change)).LastReply;

            form.SelectMenu.Options.Should().NotContain(o => o.Default);
            form.Content.Should().Contain("Pick what you want");
        }

        [Test]
        public void the_first_line_follows_the_connections()
        {
            Disconnect("Sonarr");

            Mocker.Resolve<PanelService>().HandleAsync(new BackendsCheckedEvent());

            WelcomeMessage.Cards.Single().Text.Should().Contain("Ask for a movie, and");
        }

        [Test]
        public async Task nobody_changes_someone_elses_request()
        {
            var sent = (await AskForAccess(Carol, null, "movie")).LastReply;

            (await PressOn(Bob, sent, WelcomeRoutes.Change)).LastReply.Content.Should().Be(DiscordText.WelcomeFormChanged);
            (await Access.ChangeAsync(LastRequest.Id, Bob, new[] { ContentType.Tv }, "mine")).Message.Should().Be(DiscordText.WelcomeFormChanged);
            LastRequest.ContentTypes.Should().Equal(ContentType.Movie);
        }

        [Test]
        public async Task changes_have_a_limit_of_their_own_and_never_count_toward_the_pause()
        {
            await AskForAccess(Carol, null, "movie");
            var id = LastRequest.Id;

            for (var i = 1; i <= AccessRequestService.MostChanges; i++)
            {
                await Access.ChangeAsync(id, Carol, new[] { ContentType.Movie }, $"note {i}");
            }

            Now = Now.AddMinutes(4);
            var refused = await Access.ChangeAsync(id, Carol, new[] { ContentType.Tv }, null);
            refused.Message.Should().Be("That change wasn't saved: you've made a few in a row. Please wait 6 minutes before trying again.");
            LastRequest.Note.Should().Be("note 5");
            Mocker.Resolve<IWelcomeGuardRepository>().All().Should().BeEmpty();

            Now = Now.AddMinutes(6);
            await Access.ChangeAsync(id, Carol, new[] { ContentType.Tv }, null);
            LastRequest.ContentTypes.Should().Equal(ContentType.Tv);
        }

        [Test]
        public async Task pressing_send_twice_asks_once()
        {
            var form = (await Press(Carol)).LastReply;

            await Task.WhenAll(PressOn(Carol, form, WelcomeRoutes.Send), PressOn(Carol, form, WelcomeRoutes.Send));

            Mocker.Resolve<IAccessRequestRepository>().All().Should().ContainSingle();
            RequestCards.Should().ContainSingle();
        }

        // Forms from before December 2026: the media server came third in their buttons.
        [Test]
        public async Task a_form_opened_before_the_update_sends_or_says_to_press_the_button_again()
        {
            (await Press(Carol, "welcome-next:movie:plex")).LastReply.Content.Should().Be("This form is out of date. Press **Request access** again.");
            var modal = (await Press(Carol, "welcome-next:movie:")).Responder.LastModal;
            modal.Fields.Select(f => f.CustomId).Should().Equal(WelcomeRoutes.NoteField);

            await Harness.SendAsync(FakeInteraction.ModalSubmit("welcome-form:movie::f").WithField(WelcomeRoutes.NoteField, "hello").By(Carol, "carol").InGuild(FakeDiscordGuild.Guild).InChannel(WelcomeChannel));

            LastRequest.ContentTypes.Should().Equal(ContentType.Movie);
            LastRequest.Note.Should().Be("hello");
        }

        [Test]
        public async Task the_form_offers_only_connected_types_then_sends_a_card_and_a_queue_item()
        {
            var click = await Press(Carol);
            click.LastReply.Ephemeral.Should().BeTrue();
            click.LastReply.SelectMenu.Options.Select(o => o.Label).Should().Equal("Movies", "TV");

            var sent = await AskForAccess(Carol, "Friend of Alice", "movie", "tv");

            sent.LastReply.Content.Should().Be(DiscordText.WelcomeSent(new[] { ContentType.Movie, ContentType.Tv }));
            var request = LastRequest;
            (request.DiscordUserId, request.ContentTypes, request.Note, request.Status).Should().Be((Carol.ToString(), request.ContentTypes, "Friend of Alice", AccessRequestState.Pending));
            request.ContentTypes.Should().Equal(ContentType.Movie, ContentType.Tv);

            var card = RequestCards.Single();
            card.Content.Should().Contain("**carol**").And.Contain($"<@{Carol}>").And.Contain("Would like: Movies, TV").And.Contain("Friend of Alice");
            card.Buttons.Select(b => b.CustomId).Should().Equal($"{AccessRoutes.Approve}:{request.Id}", $"{AccessRoutes.Deny}:{request.Id}");
            Mocker.Resolve<IAdminQueue>().Items().Select(i => i.Key).Should().Contain($"a{request.Id}");
            Discord.Channels[WelcomeChannel].Messages.Should().ContainSingle("nothing is posted in the welcome channel");
        }

        [Test]
        public async Task the_admin_approves_with_real_access_levels_and_the_person_is_added_and_told_privately()
        {
            await AskForAccess(Carol, null, "movie");
            var request = LastRequest;

            var run = await Approve(request.Id, ("movie", "auto"), ("tv", "approval"));

            var user = UserFor(Carol);
            user.Should().NotBeNull();
            user.PrivateChannelId.Should().NotBeNull("the channel is created exactly as adding from the panel does");
            var access = Mocker.Resolve<IUserMediaAccessRepository>().GetForUser(user.Id).ToDictionary(a => a.ContentType, a => a.State);
            (access[ContentType.Movie], access[ContentType.Tv], access[ContentType.Music]).Should().Be((AccessState.AutoApprove, AccessState.NeedsApproval, AccessState.Off));
            run.LastReply.Content.Should().Contain("Approved by owner").And.Contain($"<#{user.PrivateChannelId}>");
            LastDirectMessage(Carol).Content.Should().Be($"You're in! Open <#{user.PrivateChannelId}> and type **/request** to ask for your first title.");
            LastRequest.Status.Should().Be(AccessRequestState.Approved);
            RequestCards.Single().Buttons.Should().BeEmpty("the card shows the outcome instead");
            Mocker.Resolve<IAdminQueue>().Items().Should().NotContain(i => i.Key == $"a{request.Id}");
        }

        // Admins ask the same way and get their own request channel straight away: what they picked on automatic
        // approval, nothing else, and no card in the admin channel waiting on themselves.
        [Test]
        public async Task an_admin_asking_gets_their_own_channel_straight_away()
        {
            var run = await AskForAccess(FakeDiscordGuild.Owner, null, "movie");

            var user = UserFor(FakeDiscordGuild.Owner);
            user.PrivateChannelId.Should().NotBeNull("admins make their requests in their own channel, like everyone");
            run.LastReply.Content.Should().Be(DiscordText.AdminChannelReady(user.PrivateChannelId));
            var access = Mocker.Resolve<IUserMediaAccessRepository>().GetForUser(user.Id).ToDictionary(a => a.ContentType, a => a.State);
            (access[ContentType.Movie], access[ContentType.Tv]).Should().Be((AccessState.AutoApprove, AccessState.Off));
            LastRequest.Status.Should().Be(AccessRequestState.Approved);
            RequestCards.Should().BeEmpty("nothing for an admin to decide");
            Mocker.Resolve<IAdminQueue>().Items().Should().BeEmpty();
            LastDirectMessage(FakeDiscordGuild.Owner).Should().BeNull("they were told right there");
        }

        [Test]
        public async Task an_admin_requesting_in_the_admin_channel_is_pointed_to_their_own_channel()
        {
            var before = await Harness.SendAsync(AsAdmin(FakeInteraction.SlashCommand("request").WithOption("type", "movie").WithOption("query", "dune")));
            before.LastReply.Content.Should().Be(DiscordText.AdminRequestsInOwnChannel(null));
            before.LastReply.Ephemeral.Should().BeTrue();

            await AskForAccess(FakeDiscordGuild.Owner, null, "movie");
            var after = await Harness.SendAsync(AsAdmin(FakeInteraction.SlashCommand("request").WithOption("type", "movie").WithOption("query", "dune")));

            after.LastReply.Content.Should().Be(DiscordText.AdminRequestsInOwnChannel(UserFor(FakeDiscordGuild.Owner).PrivateChannelId));
        }

        // The chooser starts each type they asked for at its instance's default access, and every other type off.
        [TestCase("tv", AccessState.NeedsApproval, "off,approval,off", "010")]
        [TestCase("movie,tv", AccessState.AutoApprove, "approval,auto,off", "120")]
        public async Task the_chooser_starts_from_what_they_asked_for_at_its_instances_default_access(string types, AccessState sonarrDefault, string defaults, string levels)
        {
            var sonarr = Mocker.Resolve<IBackendRepository>().FindByName("Sonarr");
            sonarr.Config.DefaultAccess = sonarrDefault;
            Mocker.Resolve<IBackendRepository>().Update(sonarr);
            await AskForAccess(Carol, null, types.Split(','));

            var chooser = (await Harness.SendAsync(AsAdmin(FakeInteraction.Button($"{AccessRoutes.Approve}:{LastRequest.Id}")))).LastReply;

            chooser.Ephemeral.Should().BeTrue();
            new[] { chooser.SelectMenu }.Concat(chooser.MoreMenus).Select(m => m.Options.Single(o => o.Default).Value).Should().Equal(defaults.Split(','));
            chooser.Buttons.Single().CustomId.Should().Be($"{AccessRoutes.Confirm}:{LastRequest.Id}:{levels}");
        }

        [Test]
        public async Task a_second_click_while_the_request_is_open_answers_with_the_status_and_creates_nothing()
        {
            await AskForAccess(Carol, null, "movie");

            var again = await Press(Carol);

            again.LastReply.Ephemeral.Should().BeTrue();
            again.LastReply.Content.Should().Be(DiscordText.WelcomeSent(new[] { ContentType.Movie }));
            again.LastReply.SelectMenu.Should().BeNull("no second form");
            Mocker.Resolve<IAccessRequestRepository>().All().Should().ContainSingle();
            RequestCards.Should().ContainSingle("no message to the admin per click");
        }

        [Test]
        public async Task a_denial_with_a_reason_is_told_privately_and_the_cooldown_refuses_until_it_passes()
        {
            await AskForAccess(Carol, null, "movie");
            var run = await Deny(LastRequest.Id, "Family only, sorry");

            run.LastReply.Content.Should().Contain("Declined by owner: Family only, sorry");
            var askAgain = Now.AddDays(AccessSettings.DefaultDenialCooldownDays);
            LastDirectMessage(Carol).Content.Should().Contain("declined: Family only, sorry").And.Contain($"<t:{new DateTimeOffset(askAgain).ToUnixTimeSeconds()}:R>");
            UserFor(Carol).Should().BeNull("nobody is added by asking");

            Now = Now.AddDays(3);
            var early = await Press(Carol);
            early.LastReply.Content.Should().Be(DiscordText.WelcomeDeniedWait("Family only, sorry", askAgain));
            early.LastReply.Content.Should().StartWith("Your last request was declined: Family only, sorry. You can ask again");
            Mocker.Resolve<IAccessRequestRepository>().All().Should().ContainSingle();

            Now = Now.AddDays(5);
            (await Press(Carol)).LastReply.SelectMenu.CustomId.Should().StartWith(WelcomeRoutes.Types, "after the cooldown they can ask again");
        }

        [Test]
        public async Task members_already_added_are_told_where_their_channel_is()
        {
            await AddUser(Alice);

            var run = await Press(Alice);

            run.LastReply.Content.Should().Be(DiscordText.WelcomeAlreadyIn(UserFor(Alice).PrivateChannelId));
            Mocker.Resolve<IAccessRequestRepository>().All().Should().BeEmpty();
        }

        [Test]
        public async Task the_walk_shows_access_requests_with_approve_and_deny()
        {
            await AskForAccess(Carol, "please", "movie");

            var walk = await Harness.SendAsync(AsAdmin(FakeInteraction.SlashCommand("admin requests")));

            walk.LastReply.Content.Should().Contain("🙋 **Access request** from **carol**").And.Contain("please");
            walk.LastReply.Buttons.Select(b => b.CustomId).Should().Contain($"{AccessRoutes.Approve}:{LastRequest.Id}").And.Contain($"{AccessRoutes.Deny}:{LastRequest.Id}");
            await Mocker.Resolve<IPanelService>().RefreshAdminPanelAsync();
            PanelIn(AdminRoom).Buttons.First().Label.Should().Be(DiscordText.PanelPendingQueueCount(1), "the admin panel counts it");
        }

        [Test]
        public async Task an_admin_added_from_the_panel_meanwhile_is_approved_without_adding_twice()
        {
            await AskForAccess(Carol, null, "movie");
            await AddUser(Carol);
            var channel = UserFor(Carol).PrivateChannelId;

            var run = await Approve(LastRequest.Id);

            run.LastReply.Content.Should().Contain("Approved");
            UserFor(Carol).PrivateChannelId.Should().Be(channel);
            LastRequest.Status.Should().Be(AccessRequestState.Approved);
        }

        [Test]
        public async Task only_admins_decide_and_only_in_the_admin_channel()
        {
            await AskForAccess(Carol, null, "movie");

            var run = await Harness.SendAsync(FakeInteraction.Button($"{AccessRoutes.Approve}:{LastRequest.Id}").By(Carol).InGuild(FakeDiscordGuild.Guild).InChannel(WelcomeChannel));

            run.LastReply.Content.Should().Be(DiscordText.AdminOnly);
            LastRequest.Status.Should().Be(AccessRequestState.Pending);
        }
    }
}
