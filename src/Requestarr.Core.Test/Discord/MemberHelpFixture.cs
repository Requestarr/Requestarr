using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Help;
using Requestarr.Core.Discord.Help.Members;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Discord
{
    // Members' help, every card of it, for each kind of reader: only what they can use, and the connected media server's
    // name, never another's.
    [TestFixture]
    public class MemberHelpFixture
    {
        private const string MadeUp = "Shelfstream";

        private static readonly MediaServerHelp Plex = new("Plex", true, PlexHelp.Own);

        private static readonly HelpViewer Everything = new()
        {
            Server = Plex,
            HasOldRequests = true,
            HasSubtitles = true,
            Versions = new[] { ContentType.Movie, ContentType.Tv },
            HasDubOrSub = true,
            HasTmdb = true
        };

        private static readonly HelpViewer NoServer = Everything with { Server = null, Versions = Array.Empty<ContentType>() };

        // Without what names movies whoever reads: TMDB's own name, and Plex's menus.
        private static HelpViewer Only(ContentType kind) => Everything with { Kinds = new[] { kind }, Versions = Everything.Versions.Intersect(new[] { kind }).ToList(), HasOldRequests = false, HasTmdb = false, Server = new MediaServerHelp(MadeUp, true, MediaServerOwnHelp.None) };

        private static HelpBook Book(HelpViewer viewer) => MemberHelp.Book(viewer);

        private static InteractionReply Show(HelpViewer viewer, string path) => HelpCards.Show(Book(viewer), path);

        private static string[] Names(InteractionReply card) => card.Cards.Single().Rows.Select(r => r.Text.Split("**")[1]).ToArray();

        private static string[] Topics(InteractionReply card) => card.Cards.Single().Menu.Options.Select(o => o.Label).ToArray();

        // Every card there is for a reader, by its path: pressed from the first page and from All guides down.
        private static Dictionary<string, InteractionReply> Cards(HelpViewer viewer) => HelpWalk.Cards(Book(viewer));

        private static string AllText(HelpViewer viewer) => string.Join("\n", Cards(viewer).Values.Select(HelpWalk.Text));

        private static IEnumerable<HelpViewer> Readers()
        {
            yield return Everything;
            yield return Everything with { IsLinked = true };
            yield return Everything with { Server = new MediaServerHelp(MadeUp, false, MediaServerOwnHelp.None) };
            yield return NoServer;
            yield return Only(ContentType.Movie);
            yield return Only(ContentType.Tv);
            yield return Only(ContentType.Music);
            yield return Everything with { Kinds = Array.Empty<ContentType>(), Versions = Array.Empty<ContentType>(), HasOldRequests = false };
        }

        [Test]
        public void the_first_page_is_the_commands_each_opening_its_guides()
        {
            var first = HelpCards.First(Book(Everything));
            var card = first.Cards.Single();

            first.Ephemeral.Should().BeTrue();
            card.Text.Should().Be("### Requestarr help\nType these in your own channel. Only you and the admins can see it.");
            card.Rows.Select(r => r.Text).Should().Equal(
                "**`/request`**\nAsk for a movie, a show or an artist.",
                "**`/replace`**\nGet a new copy of something that plays badly or is the wrong version.",
                "**`/repair`**\nFix a title that's missing or wrong in Plex.",
                "**`/upgrade`**\nGet a better-quality copy.",
                "**`/subtitles`**\nGet subtitles in any language.",
                "**`/history`**\nPost what you asked for with the old request bot.");
            card.Rows.Should().OnlyContain(r => r.Button.Label == "Open");
            card.Rows.Select(r => HelpWalk.Title(HelpWalk.Press(Book(Everything), r.Button))).Should().Equal(
                "Ask for something", "Replace a bad copy", "Missing or wrong in Plex", "Get better quality", "Get subtitles", "How to bring over your old requests");
            card.Buttons.Single().Label.Should().Be("All guides");
            card.Menu.Placeholder.Should().Be("More about...");
        }

        [Test]
        public void all_guides_is_the_index_of_topics()
        {
            Names(Show(Everything, HelpCards.AllGuides)).Should().Equal(
                "Ask for something", "Follow a title", "Fix something", "Watch on Plex", "Remove a title", "Limits and approvals", "News and problems");
            Names(Show(Everything, "ask")).Should().Equal("A movie", "A TV show", "Music", "Anime", "A certain version", "Something you can't find");
            Names(Show(Everything, "ask/show")).Should().Equal("The whole show", "Certain seasons", "More seasons later");
            Names(Show(Everything, "watch")).Should().Equal("Get access", "Pin the libraries", "Hide Plex's extras", "A title isn't showing", "Download to your device");
        }

        [Test]
        public void a_guide_is_one_task_on_one_card()
        {
            Show(Everything, "fix/replace/movie").Cards.Single().Text.Should().Be(
                "-# Fix something › Replace a bad copy\n" +
                "### How to replace a movie\n\n" +
                "**Steps**\n" +
                "1. In your channel, type `/replace` and start typing the title.\n" +
                "2. Pick it from the list and send it.\n" +
                "3. Pick what's wrong: wrong version, picture problem, audio problem, or other. If you pick other, say what it is.\n" +
                "4. Press **Replace**.\n\n" +
                "**What happens next**\n" +
                "- The bad copy is deleted right away.\n" +
                "- The release it came from is blocked, so it isn't picked again.\n" +
                "- A search for another copy starts. You're told when it's in.\n\n" +
                "**Good to know**\n" +
                "- If no other copy is found, you're told, after 7 days at the latest. It stays missing until one turns up.\n" +
                "- If someone asked for the title, you follow it from then on. Press **Unfollow** if you don't want its news.");
            Show(Everything, "fix/subtitles/types").Cards.Single().Text.Should().EndWith("**Full**\nAll the spoken words.\n\n**SDH**\nThe spoken words and sounds, for people who are deaf or hard of hearing.\n\n" +
                "**Forced**\nOnly the parts in a foreign language.\n\n**All**\nAll three, each looked for on its own.");
        }

        [Test]
        public void back_goes_up_one_level_to_the_first_page_which_has_none()
        {
            var book = Book(Everything);
            var titles = new List<string>();

            for (var card = HelpCards.Show(book, "fix/replace/movie"); card != null; card = HelpWalk.Back(book, card))
            {
                titles.Add(HelpWalk.Title(card));
            }

            titles.Should().Equal("How to replace a movie", "Replace a bad copy", "Fix something", "All guides", "Requestarr help");
        }

        // Someone who can only ask for movies has one guide under Replace a bad copy: it opens instead of the list, and Back
        // from it doesn't stop at a list of one.
        [Test]
        public void an_index_with_one_page_left_opens_it()
        {
            var book = Book(Only(ContentType.Movie));
            var guide = HelpCards.Show(book, "fix/replace");

            HelpWalk.Title(guide).Should().Be("How to replace a movie");
            HelpWalk.Title(HelpWalk.Back(book, guide)).Should().Be("Fix something");
        }

        [TestCaseSource(nameof(Readers))]
        public void every_card_has_the_topics_and_fits_a_message(HelpViewer viewer)
        {
            var topics = Names(Show(viewer, HelpCards.AllGuides));

            foreach (var (path, reply) in Cards(viewer))
            {
                var card = reply.Cards.Single();
                var first = path == HelpCards.FirstPage;

                Topics(reply).Should().Equal(topics, path);
                card.Menu.Options.Count(o => o.Default).Should().Be(first || path == HelpCards.AllGuides ? 0 : 1, path);
                card.Buttons.Select(b => b.Label).Should().Equal(first ? "All guides" : "Back");
                HelpWalk.Ids(card).Should().OnlyHaveUniqueItems(path).And.OnlyContain(id => id.Length <= DiscordLimits.CustomIdLength);
                HelpWalk.Text(reply).Length.Should().BeLessThan(DiscordLimits.CardTextLength, path);
                HelpWalk.Parts(DiscordNetResponder.Components(reply).Components).Should().BeLessThanOrEqualTo(DiscordLimits.CardParts, path);
            }
        }

        [Test]
        public void help_names_only_the_connected_media_server()
        {
            var servers = Enum.GetNames<MediaServerProvider>();
            var madeUp = AllText(Everything with { Server = new MediaServerHelp(MadeUp, true, MediaServerOwnHelp.None) });
            var none = AllText(NoServer);

            madeUp.Should().Contain($"Watch on {MadeUp}").And.Contain($"Link {MadeUp}").And.Contain("How to get downloads turned on");
            none.Should().NotContain("/repair").And.NotContain("Watch on").And.NotContain(DiscordText.AnyMediaServer).And.NotContain("Link ");

            foreach (var server in servers)
            {
                madeUp.Should().NotContain(server, "its name belongs in its own part of help");
                none.Should().NotContain(server, "nothing is said of a media server while none is connected");
            }
        }

        [Test]
        public void what_only_plex_has_shows_only_while_it_is_connected()
        {
            var plex = AllText(Everything);
            var other = AllText(Everything with { Server = new MediaServerHelp(MadeUp, false, MediaServerOwnHelp.None) });

            plex.Should().Contain("How to pin the libraries in Plex").And.Contain("plex.tv").And.Contain("Plex Pass");
            other.Should().NotContain("How to pin").And.NotContain("How to get downloads");
        }

        [Test]
        public void nobody_reads_about_a_kind_or_an_app_they_do_not_have()
        {
            AllText(Only(ContentType.Tv)).ToLowerInvariant().Should().NotContain("movie").And.NotContain("album").And.NotContain("artist").And.NotContain("music").And.NotContain("/history");
            AllText(Only(ContentType.Music)).ToLowerInvariant().Should().NotContain("movie").And.NotContain("season").And.NotContain("episode").And.NotContain("anime").And.NotContain("/subtitles").And.NotContain("tmdb:");
            AllText(Everything with { HasSubtitles = false }).ToLowerInvariant().Should().NotContain("/subtitles");
            Names(Show(Everything with { HasDubOrSub = false, Versions = Array.Empty<ContentType>() }, "ask")).Should().NotContain("Anime").And.NotContain("A certain version");
            Names(Show(Everything with { IsLinked = true }, "watch")).Should().NotContain("Get access");
        }

        [Test]
        public void someone_who_can_ask_for_nothing_still_has_help()
        {
            var nobody = Everything with { Kinds = Array.Empty<ContentType>(), Versions = Array.Empty<ContentType>(), HasOldRequests = false, Server = null };

            HelpCards.First(Book(nobody)).Cards.Single().Text.Should().EndWith(DiscordText.NothingToRequest);
            Topics(HelpCards.First(Book(nobody))).Should().Equal("Follow a title", "Limits and approvals", "News and problems");
        }

        [Test]
        public void a_page_no_longer_there_opens_as_far_as_its_path_goes()
        {
            HelpWalk.Title(Show(NoServer, "fix/repair/movie")).Should().Be("Fix something");
            HelpWalk.Title(Show(NoServer, "watch/pin")).Should().Be("Requestarr help");
            HelpWalk.Title(Show(NoServer, null)).Should().Be("Requestarr help");
        }

        [Test]
        public void numbers_come_from_the_settings()
        {
            var changed = AllText(Everything with { Removals = new HelpRemovals("3 days", false, false) });

            changed.Should().Contain("The vote is open for 3 days.").And.NotContain("You get a reminder").And.Contain("an admin removes it by hand");
        }

        [Test]
        public void the_credit_is_at_the_bottom_of_the_first_page_while_a_key_is_set()
        {
            var credited = HelpCards.First(Book(Everything));
            credited.Cards.Single().Credit.Should().Be(new InteractionCredit(DiscordText.TmdbNotice, DiscordText.TmdbLogoUrl));
            DiscordAssets.For(credited).Select(f => f.Name).Should().Equal(DiscordAssets.TmdbLogo);
            HelpCards.First(Book(Everything with { HasTmdb = false })).Cards.Single().Credit.Should().BeNull();
            Cards(Everything).Where(c => c.Key != HelpCards.FirstPage).Should().OnlyContain(c => c.Value.Cards.Single().Credit == null);
        }

        [Test]
        public void every_member_command_and_panel_button_is_explained()
        {
            var text = AllText(Everything);
            var commands = DiscordCommandDefinitions.Leaves().Select(l => l.Path).ToList();

            commands.Where(c => !c.StartsWith("admin") && c != "help").Should().OnlyContain(c => text.Contains($"`/{c}`"), "every command needs a guide");
            PanelButtons.User.Where(b => b != PanelButtons.Help).Should().OnlyContain(b => text.Contains($"**{b.Label("Plex")}**"), "every panel button needs a guide");
            text.Should().NotContain("/admin");
            HelpWalk.CommandsNamed(text).Should().BeSubsetOf(commands, "help must not describe commands that no longer exist");
        }
    }
}
