using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Help;
using Requestarr.Core.Imports;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Removals;
using Requestarr.Core.Test.Discord.Harness;

namespace Requestarr.Core.Test.Discord
{
    // Members' and admins' help, kept apart and private: who can open which, what each reader gets, and its buttons and
    // menus. Every card is read in MemberHelpFixture and AdminHelpFixture.
    [TestFixture]
    public class HelpFixture : RequestCardScenario
    {
        private static readonly string[] AllTopics = { "ask", "follow", "fix", "remove", "limits", "news" };
        private static readonly string[] AllAdminTopics = { "answer", "members", "remove", "problems", "channels", "users" };

        private static string[] CardTopics(InteractionRun run) => run.LastReply.Cards.Single().Menu.Options.Select(o => o.Value).ToArray();

        private static string[] Commands(InteractionRun run) => HelpWalk.CommandsNamed(string.Concat(run.LastReply.Cards.Single().Rows.Select(r => r.Text))).ToArray();

        private Task<InteractionRun> Open(string path) => Click(Alice, $"{HelpCards.RouteOpen}:user:{path}:0");

        private Task<InteractionRun> UserHelp(ulong user) => Harness.SendAsync(UserCommand("help", user));

        private Task<InteractionRun> AdminHelp() => Admin("help");

        private Task<InteractionRun> SendAsAdmin(FakeInteraction interaction) => Harness.SendAsync(AsAdmin(interaction));

        [Test]
        public async Task user_help_is_private_and_opens_on_the_commands()
        {
            var run = await UserHelp(Alice);

            run.Responder.Responses.Single().Ephemeral.Should().BeTrue();
            HelpWalk.Title(run.LastReply).Should().Be("Requestarr help");
            Commands(run).Should().Equal("request", "replace", "upgrade");
            CardTopics(run).Should().Equal(AllTopics);
        }

        [Test]
        public async Task the_panel_help_button_opens_the_same_help()
        {
            Commands(await Harness.SendAsync(PanelButton(Alice, PanelRoutes.Help))).Should().Equal("request", "replace", "upgrade");
        }

        [Test]
        public async Task help_follows_what_is_connected_and_what_the_member_has()
        {
            ConnectedSubtitles.IsConnected = true;
            ConnectedMediaServers.Servers.Add(MediaServerProvider.Plex);
            var toPost = 2;
            Mocker.GetMock<IHistoryPosting>().Setup(p => p.NotInChannel(Users.FindByDiscordId(Alice).Id)).Returns(() => toPost);

            Commands(await UserHelp(Alice)).Should().Equal("request", "replace", "repair", "upgrade", "subtitles", "history");
            HelpWalk.Text((await Open("watch")).LastReply).Should().Contain("Get access");

            await Harness.SendAsync(AdminCommand("user mediaserver", Alice).WithOption("service", "plex").WithOption("username", "alice_plex"));
            HelpWalk.Text((await Open("watch")).LastReply).Should().Contain("Pin the libraries").And.NotContain("Get access");

            await SetAccess(Alice, "tv", "off");
            HelpWalk.Title((await Open("ask/show")).LastReply).Should().Be("Ask for something", "she can't ask for shows any more");

            await SetAccess(Alice, "movie", "off");
            Commands(await UserHelp(Alice)).Should().Equal("history");

            toPost = 0;
            Commands(await UserHelp(Alice)).Should().BeEmpty("they're posted, which happens once");
        }

        // Versions are on, but another cut of a movie needs a connection of its own; a show's replaces its episodes.
        [Test]
        public async Task a_certain_version_is_there_only_for_kinds_that_can_have_one()
        {
            ConnectedMediaServers.Servers.Add(MediaServerProvider.Plex);
            ConnectedMediaServers.Editions = true;
            HelpWalk.Text((await Open("ask")).LastReply).Should().Contain("A certain version").And.Contain("Such as extended episodes.");

            await SetAccess(Alice, "tv", "off");
            HelpWalk.Text((await Open("ask")).LastReply).Should().NotContain("A certain version");
        }

        [Test]
        public async Task the_channels_and_the_vote_are_as_this_server_has_them()
        {
            var config = Mocker.Resolve<IGuildSetupService>().GetConfig();
            var removals = Mocker.Resolve<IRemovalSettings>();

            HelpWalk.Text((await Open("follow/feed")).LastReply).Should().Contain(HelpChannels.Of(config).Feed);
            HelpWalk.Text((await Open("remove/movie")).LastReply).Should().Contain($"The vote is open for {DiscordText.FastDuration(removals.VoteWindow)}.");
        }

        [Test]
        public async Task cards_change_in_place_and_back_goes_up()
        {
            var topic = await Harness.SendAsync(FakeInteraction.SelectMenu($"{HelpCards.RouteTopic}:user:first", "ask").By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)));

            topic.Responder.Responses.Single().Kind.Should().Be(ResponseKind.MessageUpdate);
            HelpWalk.Title(topic.LastReply).Should().Be("Ask for something");

            var above = await Click(Alice, topic.LastReply.Cards.Single().Buttons.Single().CustomId);
            HelpWalk.Title(above.LastReply).Should().Be("All guides");
        }

        // Help opened before it had cards: its menu and Back open the new help, as a message of its own.
        [Test]
        public async Task the_earlier_menu_and_back_open_the_first_page()
        {
            var menu = await Harness.SendAsync(FakeInteraction.SelectMenu("help:user", "seasons").By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)));
            var back = await Click(Alice, "help-home:user");

            foreach (var run in new[] { menu, back })
            {
                run.Responder.Responses.Single().Kind.Should().Be(ResponseKind.Response);
                run.Responder.Responses.Single().Ephemeral.Should().BeTrue();
                HelpWalk.Title(run.LastReply).Should().Be("Requestarr help");
            }
        }

        [Test]
        public async Task an_admin_running_help_only_sees_members_help()
        {
            var run = await Harness.SendAsync(FakeInteraction.SlashCommand("help").By(FakeDiscordGuild.Owner, "owner").InGuild(FakeDiscordGuild.Guild).InChannel(AdminChannel));

            CardTopics(run).Should().Equal(AllTopics);
            Commands(run).Should().Equal("request", "replace", "upgrade", "history");
        }

        [Test]
        public async Task admin_help_is_admin_only_and_admin_channel_only()
        {
            (await Harness.SendAsync(UserCommand("admin help", Alice))).LastReply.Content.Should().Be(DiscordText.AdminOnly);
            (await Harness.SendAsync(FakeInteraction.SlashCommand("admin help").By(FakeDiscordGuild.Owner, "owner").InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice))))
                .LastReply.Content.Should().Be(DiscordText.AdminChannelOnly);

            foreach (var route in new[] { "help-open:admin:answer:0", "help-open:adminuser:ask:0", "help-home:admin" })
            {
                (await Click(Alice, route)).LastReply.Content.Should().Be(DiscordText.AdminOnly, route);
            }

            foreach (var route in new[] { "help:admin", "help-topic:admin:first", "help-topic:adminuser:first" })
            {
                (await Harness.SendAsync(FakeInteraction.SelectMenu(route, "answer").By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)))).LastReply.Content.Should().Be(DiscordText.AdminOnly, route);
            }

            var run = await AdminHelp();
            run.LastReply.Ephemeral.Should().BeTrue();
            HelpWalk.Title(run.LastReply).Should().Be("Requestarr admin help");
            CardTopics(run).Should().Equal(AllAdminTopics);
        }

        [Test]
        public async Task the_admin_panel_help_button_opens_admin_help()
        {
            HelpWalk.Title((await AdminButton(PanelRoutes.AdminHelp)).LastReply).Should().Be("Requestarr admin help");
        }

        // From the topics: members' help with everything, in the same message; Back on its first page returns.
        [Test]
        public async Task what_members_see_is_members_help_with_everything_and_a_way_back()
        {
            ConnectedMediaServers.Servers.Add(MediaServerProvider.Plex);
            var members = await SendAsAdmin(FakeInteraction.SelectMenu("help-topic:admin:first", "users"));

            members.Responder.Responses.Single().Kind.Should().Be(ResponseKind.MessageUpdate);
            HelpWalk.Title(members.LastReply).Should().Be("Requestarr help");
            Commands(members).Should().Equal("request", "replace", "repair", "upgrade", "history");

            var ask = await SendAsAdmin(FakeInteraction.Button(members.LastReply.Cards.Single().Rows[0].Button.CustomId));
            HelpWalk.Title(ask.LastReply).Should().Be("Ask for something");
            ask.LastReply.Cards.Single().Menu.CustomId.Should().StartWith($"{HelpCards.RouteTopic}:adminuser:");

            var back = await SendAsAdmin(FakeInteraction.Button(members.LastReply.Cards.Single().Buttons.Single(b => b.Label == "Back").CustomId));
            HelpWalk.Title(back.LastReply).Should().Be("All guides");
            CardTopics(back).Should().Contain("answer");
        }

        [Test]
        public async Task the_earlier_admin_menu_and_back_open_the_first_page()
        {
            foreach (var run in new[] { await SendAsAdmin(FakeInteraction.SelectMenu("help:admin", "onboarding")), await SendAsAdmin(FakeInteraction.Button("help-home:admin")) })
            {
                run.Responder.Responses.Single().Kind.Should().Be(ResponseKind.Response);
                run.Responder.Responses.Single().Ephemeral.Should().BeTrue();
                HelpWalk.Title(run.LastReply).Should().Be("Requestarr admin help");
            }
        }

        [Test]
        public async Task the_tmdb_credit_only_appears_with_a_key()
        {
            (await UserHelp(Alice)).LastReply.Cards.Single().Credit.Should().BeNull();
            (await AdminHelp()).LastReply.Cards.Single().Credit.Should().BeNull();

            TmdbKey.Set("test-key");

            (await UserHelp(Alice)).LastReply.Cards.Single().Credit.Text.Should().Contain("is not endorsed, certified, or otherwise approved by TMDB");
            (await AdminHelp()).LastReply.Cards.Single().Credit.Should().NotBeNull();
        }
    }
}
