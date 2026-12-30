using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Help;
using Requestarr.Core.Discord.Help.Admins;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Discord
{
    // Admins' help, every card of it, for each kind of server: the connected media server's name and never another's, the
    // kinds connected, and the numbers the server has set.
    [TestFixture]
    public class AdminHelpFixture
    {
        private const string MadeUp = "Shelfstream";

        private static readonly HelpViewer Members = new() { Server = new MediaServerHelp("Plex", true, PlexHelp.Own), HasDubOrSub = true, HasTmdb = true };

        private static readonly AdminHelpViewer Everything = new(Members) { Apps = new[] { "Sonarr", "Radarr" } };

        private static AdminHelpViewer With(HelpViewer members) => Everything with { Members = members };

        private static HelpBook Book(AdminHelpViewer viewer) => AdminHelp.Book(viewer);

        private static InteractionReply Show(AdminHelpViewer viewer, string path) => HelpCards.Show(Book(viewer), path);

        private static string Text(AdminHelpViewer viewer, string path) => Show(viewer, path).Cards.Single().Text;

        // Without What members see, whose text is members' help.
        private static string AllText(AdminHelpViewer viewer) => string.Join("\n", Cards(viewer).Values.Select(HelpWalk.Text));

        private static Dictionary<string, InteractionReply> Cards(AdminHelpViewer viewer) =>
            HelpWalk.Cards(Book(viewer)).Where(c => c.Key != "users").ToDictionary(c => c.Key, c => c.Value);

        private static IEnumerable<AdminHelpViewer> Servers()
        {
            yield return Everything;
            yield return With(Members with { Server = new MediaServerHelp(MadeUp, false, MediaServerOwnHelp.None) });
            yield return With(Members with { Server = null });
            yield return With(Members with { Kinds = new[] { ContentType.Movie } });
            yield return With(Members with { Kinds = new[] { ContentType.Tv } });
            yield return With(Members with { Kinds = new[] { ContentType.Music } });
            yield return With(Members with { Kinds = Array.Empty<ContentType>(), Server = null }) with { Apps = Array.Empty<string>() };
        }

        [Test]
        public void the_first_page_is_the_commands_each_opening_its_guides()
        {
            var book = Book(Everything);
            var card = HelpCards.First(book).Cards.Single();

            card.Text.Should().Be("### Requestarr admin help\nThese work in this channel. What they open is only visible to you.");
            card.Rows.Select(r => r.Text).Should().Equal(
                "**`/admin requests` or Pending queue**\nGo through everything that needs you.",
                "**`/admin user` or Add or find a member**\nOpen one person's card.",
                "**Users**\nSee everyone, with their status, channel and access.",
                "**`/admin history`**\nPost requests brought over from the old bot.",
                "**Remove a title**\nRemove something from the library.");
            card.Rows.Select(r => HelpWalk.Title(HelpWalk.Press(book, r.Button))).Should().Equal(
                "Answer requests", "Manage members", "Manage members", "How to post old requests", "Remove titles");
            card.Buttons.Single().Label.Should().Be("All guides");
        }

        [Test]
        public void all_guides_is_the_index_of_topics()
        {
            HelpWalk.Names(Show(Everything, HelpCards.AllGuides)).Should().Equal(
                "Answer requests", "Manage members", "Plex accounts", "Remove titles", "Solve problems", "Channels and admins", "What members see");
            HelpWalk.Names(Show(Everything, "answer")).Should().Equal(
                "Go through the queue", "Approve or deny a title", "Let someone new in", "Cancel a request", "Unblock someone", "Ask for something yourself");
            HelpWalk.Names(Show(Everything, "members")).Should().Equal(
                "Add someone", "Change what they can ask for", "Set a limit", "See their requests", "Suspend someone", "Remove someone", "Post old requests");
            HelpWalk.Names(Show(Everything, "accounts")).Should().Equal(
                "Approve a Plex request", "Link an account yourself", "Change or unlink", "Turn downloads on or off", "Fix titles that are wrong");
            HelpWalk.Names(Show(Everything, "remove")).Should().Equal("Ask members first", "Delete it now", "Call off a removal", "Deleting is turned off");
            HelpWalk.Names(Show(Everything, "problems")).Should().Equal(
                "A download is stuck or failed", "An app is down", "Progress is slow to show", "Switch anime to Dub or Sub", "Update Requestarr", "Report a problem");
            HelpWalk.Names(Show(Everything, "channels")).Should().Equal("What each channel is for", "Post news to members", "Make someone an admin");
        }

        [Test]
        public void a_guide_is_one_task_on_one_card()
        {
            Text(Everything, "members/limit").Should().Be(
                "-# Manage members\n" +
                "### How to set a limit\n\n" +
                "**Steps**\n" +
                "1. In the admin channel, press **Add or find a member** and pick them, or use `/admin user`.\n" +
                "2. Open **Limits, their requests…**.\n" +
                "3. Pick the kind to limit.\n" +
                "4. Type how many requests, and in how many days.\n" +
                "5. Send it.\n\n" +
                "**What happens next**\n" +
                "- They see it under **My limits**.\n\n" +
                "**Good to know**\n" +
                "- Type 0 requests for no limit.");
            Text(Everything, "channels/each").Should().Contain("**#requestarr-admin-updates**\nWhat's new in each version. Admins only.")
                .And.Contain("\n\n**Good to know**\n- If a channel is deleted,");
        }

        [TestCaseSource(nameof(Servers))]
        public void every_card_has_the_topics_and_fits_a_message(AdminHelpViewer viewer)
        {
            var topics = HelpWalk.Names(Show(viewer, HelpCards.AllGuides));

            topics[^1].Should().Be("What members see");

            foreach (var (path, reply) in Cards(viewer))
            {
                HelpWalk.ShouldFit(path, reply, topics);
            }
        }

        // Opened from the last row or the menu: all of members' help, and Back from its first page to the index it's in.
        [Test]
        public void what_members_see_is_members_help_and_leads_back()
        {
            var members = AdminHelp.MembersBook(Everything);
            var opened = Show(Everything, "users");

            HelpWalk.Title(opened).Should().Be("Requestarr help");
            opened.Cards.Single().Buttons.Select(b => (b.Label, b.CustomId)).Should().Equal(("All guides", "help-open:adminuser:all:all"), ("Back", "help-open:admin:all:back"));
            HelpWalk.Parts(DiscordNetResponder.Components(opened).Components).Should().BeLessThanOrEqualTo(DiscordLimits.CardParts);
            HelpWalk.Cards(members).Should().HaveCountGreaterThan(30).And.NotContainKey("users");
            HelpWalk.AllText(members).Should().NotContain("/admin").And.NotContain("Pending queue");
        }

        [Test]
        public void help_names_only_the_connected_media_server()
        {
            var madeUp = AllText(With(Members with { Server = new MediaServerHelp(MadeUp, true, MediaServerOwnHelp.None) }));
            var none = AllText(With(Members with { Server = null }));

            madeUp.Should().Contain($"{MadeUp} accounts").And.Contain($"**Link {MadeUp}…**").And.Contain("How to turn downloads on or off");
            none.Should().NotContain("accounts").And.NotContain(DiscordText.AnyMediaServer).And.NotContain("libraries").And.NotContain("Library repair");

            foreach (var server in Enum.GetNames<MediaServerProvider>())
            {
                madeUp.Should().NotContain(server);
                none.Should().NotContain(server);
            }
        }

        [Test]
        public void nothing_is_said_of_what_this_server_does_not_have()
        {
            HelpWalk.Names(Show(With(Members with { Server = new MediaServerHelp(MadeUp, false, MediaServerOwnHelp.None) }), "accounts")).Should().NotContain("Turn downloads on or off");
            AllText(With(Members with { HasDubOrSub = false })).Should().NotContain("Dub").And.NotContain("anime");
            AllText(With(Members with { Kinds = new[] { ContentType.Tv } })).Should().NotContain("album").And.NotContain("artist").And.NotContain("movies").And.NotContain("usic");
            AllText(With(Members with { Kinds = new[] { ContentType.Music }, HasTmdb = false })).Should().NotContain("season").And.NotContain("episode").And.NotContain("movies").And.NotContain("TV,");
            Text(With(Members with { Kinds = new[] { ContentType.Movie } }), "remove/ask").Should().NotContain("pick all of it");
        }

        [Test]
        public void the_apps_named_are_those_connected()
        {
            HelpWalk.Text(Show(Everything, "problems")).Should().Contain("Sonarr, Radarr or another.");
            HelpWalk.Text(Show(Everything with { Apps = new[] { "Lidarr" } }, "problems")).Should().Contain("Lidarr or another.").And.NotContain("Sonarr");
        }

        [Test]
        public void numbers_and_the_role_come_from_the_settings()
        {
            var changed = With(Members with { Removals = new HelpRemovals("3 days", HasReminder: true, DeletesFiles: false) }) with
            {
                DaysToAskAgain = 1,
                RequesterHas = "2 days",
                PollMinutes = 5,
                AdminRole = AdminHelpViewer.RoleOf(new DiscordGuildConfig { AdminRoleId = "42" })
            };

            Text(changed, "answer/access").Should().Contain("They can ask again after 1 day.");
            Text(changed with { DaysToAskAgain = 0 }, "answer/access").Should().Contain("They can ask again right away.");
            Text(changed, "remove/ask").Should().Contain("They have 2 days").And.Contain("has 3 days to press").And.Contain("delete it by hand");
            Text(changed, "problems/slow").Should().Contain("every 5 minutes");
            Text(changed, "problems/down").Should().Contain("after 3 minutes").And.Contain("After 30 minutes");
            Text(changed, "problems/stuck").Should().Contain("6 hours");
            Text(changed, "channels/admin").Should().Contain("give them the <@&42> role");
        }

        // Its commands can be pressed once the bot knows their ID: /admin's, which its parts share.
        [Test]
        public void admin_commands_are_mentions()
        {
            CommandMentions.Learn(new[] { ("admin", 77UL) });

            try
            {
                Text(Everything, "answer/queue").Should().Contain("type </admin requests:77>");
            }
            finally
            {
                CommandMentions.Learn(Array.Empty<(string, ulong)>());
            }
        }

        [Test]
        public void every_admin_command_and_panel_button_is_explained()
        {
            var text = AllText(Everything);
            var commands = DiscordCommandDefinitions.Paths();

            commands.Where(c => c.StartsWith("admin ") && c != "admin help").Should().OnlyContain(c => text.Contains($"`/{c}`"), "every command needs a guide");
            PanelButtons.Admin.Where(b => b != PanelButtons.AdminHelp).Should().OnlyContain(b => text.Contains($"**{b.Label("Plex")}**"), "every panel button needs a guide");
            HelpWalk.CommandsNamed(text).Where(c => c != "admin").Should().BeSubsetOf(commands, "help must not describe commands that no longer exist");
        }

        // The web app's pages and buttons, by the names it has for them.
        [Test]
        public void the_web_app_is_named_as_it_names_itself()
        {
            var web = JObject.Parse(File.ReadAllText(RepoFiles.Path("src", "NzbDrone.Core", "Localization", "Core", "en.json")));

            new Dictionary<string, string>
            {
                ["PortalMembers"] = AdminHelpText.WebMembers,
                ["PortalRequests"] = AdminHelpText.WebRequests,
                ["Settings"] = AdminHelpText.WebSettings,
                ["SettingsConnections"] = AdminHelpText.WebConnections,
                ["System"] = AdminHelpText.WebSystem,
                ["Status"] = AdminHelpText.WebStatus,
                ["General"] = AdminHelpText.WebGeneral,
                ["TellNewVersions"] = AdminHelpText.WebTellNewVersions,
                ["PortalDownloads"] = AdminHelpText.WebDownloads,
                ["PortalIgnore"] = AdminHelpText.WebIgnore,
                ["PlexAllowDownloads"] = AdminHelpText.WebAllowDownloads,
                ["PortalLibraryRepair"] = MediaServerProblemText.Name,
                ["PortalServerUsers"] = "{server} users"
            }.Should().OnlyContain(name => (string)web[name.Key] == name.Value);
        }
    }
}
