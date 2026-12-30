using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using Requestarr.Core.Audit;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Handlers;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Portal;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Admin
{
    // The member card (/admin user {member}, the admin panel's member picker and users list) and the request cards
    // opened from it. Each card shows only what applies to the member now and changes in place.
    [TestFixture]
    public class MemberCardFixture : FeedScenario
    {
        private const ulong Carol = 900000000000001004;

        // Link Plex shows only while a Plex server is connected.
        [SetUp]
        public void ConnectPlex() => ConnectedMediaServers.Servers.Add(MediaServerProvider.Plex);

        [SetUp]
        public void AnotherMember()
        {
            Discord.AddMember(Carol, "carol");
        }

        private static string[] Labels(InteractionReply reply) => reply.Buttons.Select(b => b.Label).ToArray();

        // Member cards, per member state.
        [Test]
        public async Task someone_not_added_gets_only_add()
        {
            var card = (await MemberCard(Carol)).LastReply;

            card.Ephemeral.Should().BeTrue("only the admin sees it");
            card.Content.Should().Be(DiscordText.MemberNotAdded("carol", Carol));
            card.Buttons.Select(b => b.CustomId).Should().Equal($"adm-add:{Carol}");
            card.SelectMenu.Should().BeNull();

            var added = await MemberButton(Carol, AdminRoutes.Add);
            added.LastReply.Content.Should().StartWith("Added carol.");
            UserFor(Carol).Status.Should().Be(UserStatus.Active);
            Labels(await CardNow(Carol)).Should().Contain(DiscordText.SuspendLabel);
        }

        [Test]
        public async Task an_active_member_gets_one_access_menu_per_type_more_and_actions()
        {
            var card = (await MemberCard(Alice)).LastReply;

            card.Content.Should().Contain("Status: active").And.Contain("Movies: needs approval");
            var menus = new[] { card.SelectMenu }.Concat(card.MoreMenus).ToList();
            menus.Select(m => m.CustomId).Should().Equal($"adm-access:{Alice}:movie", $"adm-access:{Alice}:tv", $"adm-access:{Alice}:music", $"adm-more:{Alice}");
            menus.Take(3).Select(m => m.Placeholder).Should().Equal(DiscordText.AccessSelectPlaceholder(ContentType.Movie), DiscordText.AccessSelectPlaceholder(ContentType.Tv), DiscordText.AccessSelectPlaceholder(ContentType.Music));
            menus[0].Options.Select(o => (o.Value, o.Default)).Should().Equal(("auto", false), ("approval", true), ("off", false));
            menus[2].Options.Single(o => o.Default).Value.Should().Be("off", "Music starts off, and every type is shown to the admin");
            menus[3].Options.Select(o => o.Value).Should().Equal("limit:movie", "limit:tv", "limit:music", "requests");
            Labels(card).Should().Equal("Link Plex…", DiscordText.SuspendLabel, DiscordText.RemoveLabel);
            (menus.Count + 1).Should().BeLessThanOrEqualTo(5, "Discord allows five rows");
        }

        [Test]
        public async Task with_no_media_server_connected_theres_nothing_to_link()
        {
            ConnectedMediaServers.Servers.Clear();

            Labels((await MemberCard(Alice)).LastReply).Should().Equal(DiscordText.SuspendLabel, DiscordText.RemoveLabel);
        }

        [Test]
        public async Task a_suspended_member_gets_unsuspend_instead()
        {
            await MemberButton(Alice, AdminRoutes.Suspend);

            var card = await CardNow(Alice);
            card.Content.Should().Contain("Status: suspended");
            Labels(card).Should().Contain(DiscordText.UnsuspendLabel).And.NotContain(DiscordText.SuspendLabel);
        }

        [Test]
        public async Task a_pending_plex_link_shows_on_the_card_and_approving_it_refreshes_the_card()
        {
            await Harness.SendAsync(PlexForm(Alice, "alice_plex"));
            var card = await CardNow(Alice);
            card.Content.Should().Contain(DiscordText.PendingLink(MediaServerProvider.Plex, "alice_plex"));
            Labels(card).Should().Contain(new[] { DiscordText.ApproveLinkLabel("Plex"), DiscordText.DenyLinkLabel("Plex") });

            var run = await MemberButton(Alice, AdminRoutes.Link, "1:a");

            run.Responder.Replies.First().Content.Should().Contain("Plex `alice_plex`", "the card is refreshed with the link");
            Labels(run.Responder.Replies.First()).Should().Contain(DiscordText.MediaAccountLabel("Plex", true)).And.NotContain(DiscordText.ApproveLinkLabel("Plex"));
            run.LastReply.Ephemeral.Should().BeTrue();
            Mocker.Resolve<IMediaServerAccessRequestRepository>().Get(1).Status.Should().Be(AccessRequestStatus.Approved);
        }

        [Test]
        public async Task denying_a_pending_plex_link_on_the_card_links_nothing_and_takes_it_off()
        {
            await Harness.SendAsync(PlexForm(Alice, "alice_plex"));

            await MemberButton(Alice, AdminRoutes.Link, "1:d");

            Mocker.Resolve<IMediaServerAccessRequestRepository>().Get(1).Status.Should().Be(AccessRequestStatus.Denied);
            Mocker.Resolve<IMediaServerAccountRepository>().GetForUser(UserFor(Alice).Id).Should().BeEmpty();
            Labels(await CardNow(Alice)).Should().NotContain(DiscordText.ApproveLinkLabel("Plex"), "a decided request leaves the card");
        }

        [Test]
        public async Task a_removed_member_can_be_added_again()
        {
            await MemberButton(Alice, AdminRoutes.Remove);
            await MemberButton(Alice, AdminRoutes.RemoveConfirm);

            var card = await CardNow(Alice);
            card.Content.Should().Contain("Status: removed").And.Contain(DiscordText.MemberNotAdded("alice", Alice));
            card.Buttons.Select(b => b.CustomId).Should().Equal($"adm-add:{Alice}");
        }

        [Test]
        public async Task remove_asks_first_and_keep_goes_back()
        {
            var ask = (await MemberButton(Alice, AdminRoutes.Remove)).LastReply;
            ask.Content.Should().Contain(DiscordText.ConfirmRemove("alice"));
            Labels(ask).Should().Equal(DiscordText.ConfirmRemoveLabel, DiscordText.KeepLabel);

            var back = (await MemberButton(Alice, AdminRoutes.Refresh)).LastReply;
            Labels(back).Should().Contain(DiscordText.RemoveLabel);
            UserFor(Alice).Status.Should().Be(UserStatus.Active);
        }

        [Test]
        public async Task an_access_menu_changes_the_card_in_place_with_nothing_else_posted()
        {
            var access = await Harness.SendAsync(AsAdmin(FakeInteraction.SelectMenu($"adm-access:{Alice}:tv", "auto")));

            access.Responder.Responses.Select(r => r.Kind).Should().Equal(ResponseKind.MessageUpdate);
            access.LastReply.Content.Should().Contain("TV: auto-approve");
            access.LastReply.MoreMenus.First().Options.Single(o => o.Default).Value.Should().Be("auto", "the menu shows the new level");
        }

        [Test]
        public async Task granting_a_type_with_nothing_connected_tells_the_admin_privately()
        {
            var run = await Harness.SendAsync(AsAdmin(FakeInteraction.SelectMenu($"adm-access:{Alice}:music", "auto")));

            run.Responder.Replies.First().Content.Should().Contain("Music: auto-approve");
            run.LastReply.Ephemeral.Should().BeTrue();
            run.LastReply.Content.Should().Be(DiscordText.NotConnectedYet("alice", ContentType.Music));
            Mocker.Resolve<IPanelService>().UserPanel(UserFor(Alice)).Content.Should().NotContain("Music", "users don't see a type until an instance for it has connected");
        }

        [Test]
        public async Task the_more_menu_sets_limits_and_instances_and_lists_their_requests()
        {
            var form = await MemberMenu(Alice, AdminRoutes.More, "limit:movie");
            form.Responder.LastModal.CustomId.Should().Be($"adm-limit-form:{Alice}:movie");
            var limit = await MemberForm($"adm-limit-form:{Alice}:movie", ("limit", "2"), ("days", "30"));
            limit.Responder.Replies.First().Content.Should().Contain("Movies: needs approval (quota 2 per 30 days)");

            var bad = await MemberForm($"adm-limit-form:{Alice}:movie", ("limit", "lots"));
            bad.LastReply.Content.Should().Be(DiscordText.InvalidLimit);
        }

        [Test]
        public async Task the_plex_button_lists_the_servers_accounts_and_links_the_one_picked()
        {
            ConnectPlex(new MediaServerShare("41", "alice_plex", "alice@example.com"), new MediaServerShare("42", "", "invited@example.com"));
            Labels(await CardNow(Alice)).Should().Contain("Link Plex…").And.NotContain("Plex…");

            var opened = (await MemberButton(Alice, AdminRoutes.Plex)).LastReply;

            opened.Content.Should().Contain("Plex account: not linked");
            opened.SelectMenu.CustomId.Should().Be($"adm-plex-pick:{Alice}");
            opened.SelectMenu.Placeholder.Should().Be("Pick an account");
            opened.SelectMenu.Options.Select(o => (o.Label, o.Value, o.Default)).Should().Equal(("alice_plex", "41", false), ("invited@example.com", "42", false), ("Invite someone new…", "invite", false));
            opened.SelectMenu.Options.Last().Description.Should().Be("Plex will send them an invite.");
            Labels(opened).Should().Equal(DiscordText.BackLabel);

            var linked = await MemberMenu(Alice, AdminRoutes.PlexPick, "41");

            linked.LastReply.Content.Should().Be("`alice_plex` is now linked to alice.");
            Labels(linked.Responder.Replies.First()).Should().Contain("Plex…").And.NotContain("Link Plex…");
        }

        [Test]
        public async Task the_servers_owner_is_linked_and_unlinked_from_the_card_like_anyone()
        {
            ConnectPlex(new MediaServerShare("41", "alice_plex", "alice@example.com")).Setup(s => s.Owner()).Returns(MediaServerShare.OwnedBy("7", "boss", "boss@example.com"));

            var owner = (await MemberButton(Alice, AdminRoutes.Plex)).LastReply.SelectMenu.Options.First();
            owner.Label.Should().Be("boss");
            owner.Description.Should().Be("Owns this server · boss@example.com");

            (await MemberMenu(Alice, AdminRoutes.PlexPick, owner.Value)).LastReply.Content.Should().Be("`boss` is now linked to alice.");
            (await MemberButton(Alice, AdminRoutes.Plex)).LastReply.Content.Should().Contain("Plex account: `boss` (Owns this server)");
            (await MemberButton(Alice, AdminRoutes.PlexUnlink)).LastReply.Content.Should().Be("Unlink `boss` from alice? They own this server, so nothing changes in Plex.");
            (await MemberButton(Alice, AdminRoutes.PlexUnlinkConfirm)).LastReply.Content.Should().Be("`boss` is unlinked and back in the list to match.");
        }

        // The Discord server's owner, an admin: added as a member, or only ever here as an admin.
        [TestCase(true)]
        [TestCase(false)]
        public async Task the_discord_servers_owner_can_be_picked_for_an_account(bool isAdded)
        {
            ConnectPlex(new MediaServerShare("41", "alice_plex", "alice@example.com"));
            var members = Mocker.Resolve<IUserManagementService>();
            members.EnsureAdminUser(FakeDiscordGuild.Owner, "owner", "The boss");

            if (isAdded)
            {
                await AddUser(FakeDiscordGuild.Owner);
            }

            var boss = UserFor(FakeDiscordGuild.Owner);
            (boss.PrivateChannelId != null).Should().Be(isAdded);
            var page = Mocker.Resolve<PortalServerUsersService>();

            page.List().Members.Select(m => m.Id).Should().Contain(boss.Id);
            Mocker.Resolve<IMediaServerLinks>().ChoicesFor(boss.Id).Accounts.Select(a => a.Account).Should().Equal("alice_plex");
            page.Link(boss.Id, "alice_plex", Actor.System).Success.Should().BeTrue();
            page.List().Linked.Single().MemberId.Should().Be(boss.Id);

            Labels(await CardNow(FakeDiscordGuild.Owner)).Should().Contain("Plex…");
            (await MemberButton(FakeDiscordGuild.Owner, AdminRoutes.PlexUnlinkConfirm)).LastReply.Content.Should().StartWith("`alice_plex` is unlinked");
            Labels(await CardNow(FakeDiscordGuild.Owner)).Should().Contain("Link Plex…");
        }

        [Test]
        public async Task asking_for_the_owners_account_says_so_everywhere_an_admin_decides_it()
        {
            ConnectPlex(new MediaServerShare("41", "alice_plex", "alice@example.com")).Setup(s => s.Owner()).Returns(MediaServerShare.OwnedBy("7", "boss", "boss@example.com"));

            await Harness.SendAsync(PlexForm(Alice, "BOSS"));

            Discord.Channels[AdminChannel].Messages.Last(m => m.Content?.Contains("BOSS") == true).Content.Should().EndWith("asks for Plex access as `BOSS` (Owns this server).");
            (await CardNow(Alice)).Content.Should().Contain("a Plex link request as `BOSS` (Owns this server).");
            var request = Mocker.Resolve<IMediaServerAccessRequestRepository>().Get(1);
            request.OwnsServer.Should().BeTrue();

            await MemberButton(Alice, AdminRoutes.Link, "1:a");

            Mocker.Resolve<IMediaServerAccountRepository>().GetForUser(UserFor(Alice).Id).Single().Username.Should().Be("BOSS");
        }

        [Test]
        public async Task inviting_someone_new_is_the_only_choice_that_asks_for_a_name()
        {
            ConnectPlex();

            var invite = await MemberMenu(Alice, AdminRoutes.PlexPick, "invite");

            invite.Responder.LastModal.CustomId.Should().Be($"adm-plex-form:{Alice}");
            (await MemberForm($"adm-plex-form:{Alice}", ("username", "alice_plex"))).Responder.Replies.First().Content.Should().Contain("Plex `alice_plex`");
        }

        [Test]
        public async Task a_linked_member_is_unlinked_from_the_card_after_a_question()
        {
            ConnectPlex(new MediaServerShare("41", "alice_plex", "alice@example.com"));
            await MemberMenu(Alice, AdminRoutes.PlexPick, "41");

            var opened = (await MemberButton(Alice, AdminRoutes.Plex)).LastReply;
            opened.SelectMenu.Options.First(o => o.Default).Label.Should().Be("alice_plex");
            Labels(opened).Should().Equal(DiscordText.UnlinkLabel, DiscordText.BackLabel);

            var asked = (await MemberButton(Alice, AdminRoutes.PlexUnlink)).LastReply;
            asked.Content.Should().Be("Unlink `alice_plex` from alice? They keep the Plex libraries they had before linking.");
            Mocker.Resolve<IMediaServerAccountRepository>().GetForUser(UserFor(Alice).Id).Should().ContainSingle("nothing changes before the answer");

            var unlinked = await MemberButton(Alice, AdminRoutes.PlexUnlinkConfirm);

            unlinked.LastReply.Content.Should().Be("`alice_plex` is unlinked and back in the list to match.");
            Labels(unlinked.Responder.Replies.First()).Should().Contain("Link Plex…");
        }

        [Test]
        public async Task a_server_that_cant_be_reached_says_so_and_still_unlinks()
        {
            var server = ConnectPlex(new MediaServerShare("41", "alice_plex", "alice@example.com"));
            await MemberMenu(Alice, AdminRoutes.PlexPick, "41");
            server.Setup(s => s.Shares()).Throws(new MediaServerException("plex.tv couldn't be reached."));

            var opened = (await MemberButton(Alice, AdminRoutes.Plex)).LastReply;

            opened.Content.Should().Contain("`alice_plex`").And.Contain("plex.tv couldn't be reached.");
            Labels(opened).Should().Contain(DiscordText.UnlinkLabel);
            (await MemberButton(Alice, AdminRoutes.PlexUnlinkConfirm)).LastReply.Content.Should().Be("`alice_plex` is unlinked.");
        }

        [Test]
        public async Task more_accounts_than_a_menu_holds_go_a_page_at_a_time()
        {
            ConnectPlex(Enumerable.Range(1, 60).Select(i => new MediaServerShare($"{i}", $"friend{i:00}", null)).ToArray());

            var first = (await MemberButton(Alice, AdminRoutes.Plex)).LastReply.SelectMenu.Options;
            first.Count.Should().BeLessThanOrEqualTo(25);
            var second = (await MemberMenu(Alice, AdminRoutes.PlexPick, first.Last().Value)).LastReply.SelectMenu.Options;

            second.Select(o => o.Label).Should().Contain("friend30").And.NotContain("friend01");
        }

        private Mock<IMediaServer> ConnectPlex(params MediaServerShare[] shares)
        {
            var server = new Mock<IMediaServer>();
            server.SetupGet(s => s.Provider).Returns(MediaServerProvider.Plex);
            server.Setup(s => s.Shares()).Returns(shares);
            var plex = new MediaServerDefinition { Id = 1, Name = "Plex", Enable = true };
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition> { plex });
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.GetInstance(plex)).Returns(server.Object);

            return server;
        }

        [Test]
        public async Task their_requests_lists_and_opens_a_members_requests()
        {
            await PendingMovie(Alice, Dune);
            await PendingMovie(Bob, DuneTwo);

            var list = (await MemberMenu(Alice, AdminRoutes.More, "requests")).LastReply;

            list.Content.Should().StartWith(DiscordText.MemberRequestsHeader("alice", 1)).And.Contain("#1 ·").And.NotContain("#2 ·");
            list.SelectMenu.Options.Select(o => o.Value).Should().Equal("1");
        }

        // Request cards.
        [Test]
        public async Task a_request_card_from_their_requests_acts_in_place()
        {
            await PendingMovie(Alice, Dune);
            var card = (await Harness.SendAsync(AsAdmin(FakeInteraction.SelectMenu(AdminRoutes.Request, "1")))).LastReply;
            ButtonIds(card).Should().Equal("req-approve:1", "req-deny:1", "req-available:1", "req-admin-cancel:1");
            ButtonIds(card).Should().Equal(ButtonIds(CardOf(1)), "the same buttons as its card anywhere else");

            var approved = await RequestCardButton("req-approve:1");

            approved.Responder.Replies.First().Embeds.Single().Description.Should().StartWith("✅ **Sent**, searching", "the card changes in place");
            approved.LastReply.Content.Should().StartWith("Approved request #1");
            Reload(1).Status.Should().Be(RequestStatus.Approved);

            (await RequestCardButton("req-approve:1")).LastReply.Content.Should().Be(DiscordText.NotPending(1, RequestStatus.Approved));
        }

        [Test]
        public async Task a_request_card_denies_marks_available_and_cancels_with_the_reason_kept()
        {
            await PendingMovie(Alice, Dune);
            await PendingMovie(Bob, DuneTwo);
            await AskTv(Alice);

            (await Harness.SendAsync(AdminSlash("deny").WithOption("id", 1L).WithOption("reason", "no"))).LastReply.Content.Should().Be(DiscordText.AdminDenied(RequestStore.Get(1)));
            (await Harness.SendAsync(AdminSlash("available").WithOption("id", 2L))).LastReply.Content.Should().Be(DiscordText.AdminMarkedAvailable(RequestStore.Get(2)));
            (await Harness.SendAsync(AdminSlash("cancel").WithOption("id", 3L).WithOption("reason", "duplicate"))).LastReply.Content.Should().Be(DiscordText.AdminCancelled(RequestStore.Get(3)));

            RequestStore.All().OrderBy(r => r.Id).Select(r => r.Status).Should().Equal(RequestStatus.Denied, RequestStatus.Available, RequestStatus.Cancelled);
            RequestStore.Get(1).DecisionReason.Should().Be("no");
            RequestStore.Get(3).DecisionReason.Should().Be("duplicate");
        }

        // The admin panel's ways to a member card.
        [Test]
        public async Task the_member_picker_opens_any_members_card()
        {
            var picker = (await Harness.SendAsync(AsAdmin(FakeInteraction.Button(AdminRoutes.Pick)))).LastReply;

            picker.Ephemeral.Should().BeTrue();
            picker.SelectMenu.Kind.Should().Be(SelectMenuKind.User, "Discord's own member picker");
            picker.SelectMenu.CustomId.Should().Be(AdminRoutes.Member);

            var card = (await Harness.SendAsync(AsAdmin(FakeInteraction.SelectMenu(AdminRoutes.Member, Carol.ToString())))).LastReply;
            card.Content.Should().Be(DiscordText.MemberNotAdded("carol", Carol));
        }

        [Test]
        public async Task the_users_list_opens_the_same_card()
        {
            var list = (await Harness.SendAsync(AsAdmin(FakeInteraction.Button(PanelRoutes.AdminUsers)))).LastReply;

            list.Content.Should().StartWith(DiscordText.UsersHeader(2));
            list.SelectMenu.Options.Select(o => (o.Label, o.Value)).Should().Equal(("alice", Alice.ToString()), ("bob", Bob.ToString()));
            list.Buttons.Single().CustomId.Should().Be(AdminRoutes.Pick);

            var card = (await Harness.SendAsync(AsAdmin(FakeInteraction.SelectMenu(AdminRoutes.Member, Bob.ToString())))).LastReply;
            card.Content.Should().StartWith("**bob**");
        }

        private async Task<InteractionReply> CardNow(ulong member) => (await MemberCard(member)).LastReply;

        private async Task AskTv(ulong user)
        {
            var message = await Ask(user, "tv", $"tvdb:{DarkMatter2015}");
            await ClickOn(user, message, $"req-tv-all:{DarkMatter2015}");
        }
    }
}
