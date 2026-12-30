using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Help;
using Requestarr.Core.Imports;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Removals;
using Requestarr.Core.Test.Discord.Harness;

namespace Requestarr.Core.Test.Discord
{
    // Members' and admins' help, kept apart and private: who can open which, what each reader gets, and its buttons and
    // menus. Every card of members' help is read in MemberHelpFixture.
    [TestFixture]
    public class HelpFixture : RequestCardScenario
    {
        private static readonly string[] AllTopics = { "ask", "follow", "fix", "remove", "limits", "news" };
        private static readonly string[] AllAdminTopics = { "onboarding", "history", "access", "approvals", "cards", "removing", "announcements", "downloads", "limits", "mediaserver", "anime", "channels", "visibility" };

        private static string[] Topics(InteractionRun run) => run.LastReply.SelectMenu.Options.Select(o => o.Value).ToArray();

        private static string[] CardTopics(InteractionRun run) => run.LastReply.Cards.Single().Menu.Options.Select(o => o.Value).ToArray();

        private static string[] Commands(InteractionRun run) => HelpWalk.CommandsNamed(string.Concat(run.LastReply.Cards.Single().Rows.Select(r => r.Text))).ToArray();

        private Task<InteractionRun> Open(string path) => Click(Alice, $"{HelpCards.RouteOpen}:user:{path}:0");

        private Task<InteractionRun> UserHelp(ulong user) => Harness.SendAsync(UserCommand("help", user));

        private Task<InteractionRun> AdminHelp() => Admin("help");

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
            (await Harness.SendAsync(FakeInteraction.SelectMenu("help:admin", "onboarding").By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice))))
                .LastReply.Content.Should().Be(DiscordText.AdminOnly);

            var run = await AdminHelp();
            run.LastReply.Ephemeral.Should().BeTrue();
            run.LastReply.Content.Should().StartWith("**Requestarr admin help**");
            Topics(run).Should().Equal(AllAdminTopics.Append(HelpCatalog.UsersBranchKey));
        }

        [Test]
        public async Task the_admin_panel_help_button_opens_admin_help()
        {
            Topics(await AdminButton(PanelRoutes.AdminHelp)).Should().Equal(AllAdminTopics.Append(HelpCatalog.UsersBranchKey));
        }

        [Test]
        public async Task what_users_see_opens_members_help_with_everything()
        {
            ConnectedMediaServers.Servers.Add(MediaServerProvider.Plex);
            var branch = await Harness.SendAsync(FakeInteraction.SelectMenu("help:admin", HelpCatalog.UsersBranchKey).By(FakeDiscordGuild.Owner, "owner").InGuild(FakeDiscordGuild.Guild).InChannel(AdminChannel));

            HelpWalk.Title(branch.LastReply).Should().Be("Requestarr help");
            Commands(branch).Should().Equal("request", "replace", "repair", "upgrade", "history");
            branch.LastReply.Cards.Single().Menu.CustomId.Should().StartWith($"{HelpCards.RouteTopic}:adminuser:");

            (await Harness.SendAsync(FakeInteraction.Button($"{HelpCards.RouteOpen}:adminuser:ask:0").By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice))))
                .LastReply.Content.Should().Be(DiscordText.AdminOnly);
        }

        [Test]
        public async Task topic_bodies_are_built_from_the_command_definitions()
        {
            var topic = await Harness.SendAsync(FakeInteraction.SelectMenu("help:admin", "onboarding").By(FakeDiscordGuild.Owner, "owner").InGuild(FakeDiscordGuild.Guild).InChannel(AdminChannel));

            topic.LastReply.Content.Should().StartWith("**Members: adding and managing**")
                .And.Contain($"`/admin user member`: {DiscordText.Commands.AdminUser}")
                .And.Contain($"**{DiscordText.PanelUsers}** on the admin panel")
                .And.Contain(DiscordText.PanelMembers).And.Contain(DiscordText.AddMemberLabel);
        }

        [Test]
        public void admin_help_describes_exactly_the_admin_commands()
        {
            HelpCatalog.AdminTopics.SelectMany(t => t.Commands).Distinct().Should().BeEquivalentTo("admin user", "admin history", "admin requests");
            HelpCatalog.AdminTopics.SelectMany(t => t.Buttons).Should().Contain(PanelButtons.Members);
        }

        [Test]
        public void every_admin_command_and_panel_button_has_a_help_topic()
        {
            var commands = HelpCatalog.AdminTopics.SelectMany(t => t.Commands).Concat(HelpCatalog.AdminEntryCommands).ToHashSet();
            var buttons = HelpCatalog.AdminTopics.SelectMany(t => t.Buttons).Concat(HelpCatalog.AdminEntryButtons).Select(b => b.Route).ToHashSet();

            DiscordCommandDefinitions.Leaves().Select(l => l.Path).Where(p => p.StartsWith("admin")).Should().BeSubsetOf(commands, "every command and subcommand needs a help topic");
            PanelButtons.Admin.Select(b => b.Route).Should().BeSubsetOf(buttons, "every panel button needs a help topic");
        }

        [Test]
        public async Task the_tmdb_credit_only_appears_with_a_key()
        {
            (await UserHelp(Alice)).LastReply.Cards.Single().Credit.Should().BeNull();
            Topics(await AdminHelp()).Should().NotContain("credits");

            TmdbKey.Set("test-key");

            (await UserHelp(Alice)).LastReply.Cards.Single().Credit.Text.Should().Contain("is not endorsed, certified, or otherwise approved by TMDB");
            Topics(await AdminHelp()).Should().Contain("credits");
        }
    }
}
