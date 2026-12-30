using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Messaging.Commands;
using Requestarr.Core.Admin;
using Requestarr.Core.Announcements;
using Requestarr.Core.Audit;
using Requestarr.Core.Discord;
using Requestarr.Core.Library;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.MediaServers
{
    // /repair: the member always hears what was done, the admins read who asked, why and how it ended, and what the files
    // don't settle goes to the admins, whose answer the member hears too.
    [TestFixture]
    public class MemberRepairFixture : PlexProblemScenario
    {
        private const string First = $"{SeveranceSeason}/e1.mkv";
        private const string Second = $"{SeveranceSeason}/e2.mkv";

        private int _series;

        private string Result => AdminFeed.Messages[^1].Content.Split("\nResult: ")[1];

        [SetUp]
        public async Task EpisodeOneIsUnderAnotherShow()
        {
            await AddUser(Bob);
            _series = AddSeveranceWithItsFirstEpisodeElsewhere();
        }

        private async Task<string> Repair(RepairReason reason = RepairReason.Missing, ulong member = Alice, int? season = null)
        {
            await PressRepair(reason, member, season);

            return Told(member);
        }

        private Task<InteractionRun> PressRepair(RepairReason reason, ulong member, int? season = null)
        {
            var state = new RepairState(Instance("Sonarr").Id, _series, season, null, reason, 0, 0);

            return Harness.SendAsync(FakeInteraction.Button($"{RepairRoutes.Go}:{state.Id}").By(member).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(member)));
        }

        private string Told(ulong member) => Discord.Channels[ChannelOf(member)].Messages[^1].Content.Replace($"<@{member}> ", string.Empty);

        [TestCase(null, "Severance (2022)")]
        [TestCase(1, "Severance (2022) season 1")]
        public async Task what_was_wrong_is_put_right_and_said(int? season, string label)
        {
            (await Repair(season: season)).Should().Be($"Repaired **{label}**: episode 1 was under Severance at Home (2020). It's back, and the wrong entry is gone.");

            Plex.Under.Values.Should().AllBe("5");
            AdminFeed.Messages.Should().ContainSingle().Which.Content.Should().Be($"**alice** asked to repair **{label}**\nWhy: it's missing\nResult: episode 1 moved back from Severance at Home (2020)");
            Problems.All().Should().BeEmpty();
            AuditTrail.Where(a => a.TargetType == "title").Select(a => a.Detail).Should().Equal($"{label} on Plex: it's missing", $"{label}: episode 1 moved back from Severance at Home (2020)");
        }

        [Test]
        public async Task a_title_that_shows_as_another_is_right_again()
        {
            Plex.Under[Second] = "6";
            Plex.Items.RemoveAt(0);

            (await Repair(RepairReason.SomethingElse)).Should().StartWith("Repaired **Severance (2022)**: it showed as Severance at Home (2020). It's right now");
        }

        [Test]
        public async Task when_nothing_was_wrong_it_says_so_and_a_picture_is_refreshed()
        {
            Plex.Under[First] = "5";

            (await Repair()).Should().Be("Nothing was wrong with **Severance (2022)** in Plex. If the copy itself is bad, use `/replace`.");
            Result.Should().Be("nothing was wrong");

            (await Repair(RepairReason.Picture)).Should().Be("Repaired **Severance (2022)**: its picture and description are refreshed.");
            Result.Should().Be("picture and description refreshed");
        }

        // The file's own release says it's the other show.
        [Test]
        public async Task what_the_files_do_not_agree_with_is_never_changed_and_goes_to_the_admins()
        {
            Sonarr.FilesOf[_series][0] = Sonarr.FilesOf[_series][0] with { OriginalName = "Severance.at.Home.2020.S01E01.1080p.WEB-DL-GROUP" };

            (await Repair()).Should().Be("Couldn't repair **Severance (2022)** by itself. The admins have been told.");

            Plex.Under[First].Should().Be("6");
            Plex.Did.Should().NotContain(d => d.StartsWith("match") || d.StartsWith("split") || d.StartsWith("merge"));
            Result.Should().StartWith("not repaired: ").And.EndWith("It's on the Library repair page.");
            MediaServerProblemText.AskedBy(Problems.All().Single()).Should().Be("alice: it's missing");
            Posts.Should().ContainSingle();
        }

        [Test]
        public async Task everyone_who_asked_hears_when_an_admin_fixes_it()
        {
            await StuckAsync();
            await Repair(RepairReason.Twice, Bob);
            var row = Problems.All().Single();
            MediaServerProblemText.AskedBy(row).Should().Be("alice: it's missing; bob: it's there twice");

            Plex.Known[$"tvdb-{Severance}"] = Plex.Items[0];
            Problems.Fix(row.Id, Actor.Web("owner")).Success.Should().BeTrue();

            foreach (var member in new[] { Alice, Bob })
            {
                Told(member).Should().Be("An admin fixed **Severance (2022)** in Plex. It's right now.");
            }

            AdminFeed.Messages.Select(m => m.Content).Should().HaveCount(2).And.OnlyContain(c => c.EndsWith("Result: an admin fixed it"));
            Problems.All().Should().BeEmpty();
        }

        [Test]
        public async Task an_admin_who_ignores_it_answers_once_and_asking_again_brings_it_back()
        {
            await StuckAsync();
            Problems.Ignore(Problems.All().Single().Id, Actor.Web("owner"));

            Told(Alice).Should().Be("An admin looked at **Severance (2022)** and left it as it is.");
            Result.Should().Be("an admin left it as it is");
            Problems.All().Should().BeEmpty();

            await Repair();

            Problems.All().Single().Askers.Should().ContainSingle();
            Problems.Ignored().Should().BeEmpty();
        }

        [Test]
        public async Task the_next_check_tells_them_when_it_came_right_meanwhile()
        {
            await StuckAsync();
            Plex.Items.RemoveAll(i => i.Key == "6");
            Plex.Under[First] = "5";

            await Problems.CheckAsync();

            Told(Alice).Should().Be("**Severance (2022)** is right in Plex now.");
            Problems.All().Should().BeEmpty();
        }

        [Test]
        public async Task the_next_check_tells_them_when_the_title_is_gone()
        {
            await StuckAsync();
            Sonarr.Catalog.Single(c => c.TvdbId == Severance).LibraryId = null;
            Sonarr.FilesOf.Remove(_series);

            await Problems.CheckAsync();

            Told(Alice).Should().Be("**Severance (2022)** isn't downloaded any more, so there's nothing to repair.");
        }

        [Test]
        public async Task one_repair_of_a_title_at_a_time()
        {
            var fixes = (MediaServerFixes)Mocker.Resolve<IMediaServerFixes>();
            fixes.Background = _ => Task.CompletedTask;
            await Repair();

            var second = await PressRepair(RepairReason.Missing, Bob);

            second.LastReply.Content.Should().Be(RepairText.BeingRepaired);
            AdminFeed.Messages.Should().ContainSingle();
        }

        [Test]
        public async Task a_repair_waits_while_discord_is_away_and_is_answered_after()
        {
            Discord.IsConnected = false;
            await PressRepair(RepairReason.Missing, Alice);
            Plex.Under[First].Should().Be("6", "nobody could be told");

            Discord.IsConnected = true;
            await Mocker.Resolve<IMediaServerFixes>().CheckAsync();

            Told(Alice).Should().StartWith("Repaired **Severance (2022)**");
            Result.Should().Be("episode 1 moved back from Severance at Home (2020)");
        }

        [Test]
        public async Task an_admins_answer_waits_for_discord_too()
        {
            await StuckAsync();
            Discord.IsConnected = false;
            Problems.Ignore(Problems.All().Single().Id, Actor.Web("owner"));
            Told(Alice).Should().Contain("The admins have been told.");

            Discord.IsConnected = true;
            var check = (IExecute<MediaServerFixCheckCommand>)Problems;
            check.Execute(new MediaServerFixCheckCommand());
            check.Execute(new MediaServerFixCheckCommand());

            Told(Alice).Should().Be("An admin looked at **Severance (2022)** and left it as it is.");
            Discord.Channels[ChannelOf(Alice)].Messages.Count(m => m.Content.Contains("left it as it is")).Should().Be(1);
        }

        [Test]
        public async Task a_title_whose_app_was_deleted_is_not_waited_for()
        {
            await StuckAsync();
            var rows = Mocker.Resolve<IMediaServerProblemRepository>();
            var row = rows.All().Single();
            row.BackendId = 99;
            rows.Update(row);

            await Problems.CheckAsync();

            Told(Alice).Should().Be("**Severance (2022)** won't be repaired: what it needs isn't connected any more.");
            Problems.All().Should().NotContain(p => p.BackendId == 99);
        }

        [Test]
        public async Task an_app_that_is_away_is_named_in_the_feed()
        {
            await Mocker.Resolve<ILibraryTitles>().LatestAsync(new[] { Instance("Sonarr") });
            Sonarr.Unreachable = true;

            var said = await PressRepair(RepairReason.Missing, Alice);

            said.LastReply.Content.Should().StartWith("Sonarr couldn't be reached");
            AdminFeed.Messages.Single().Content.Should().Be("**alice** asked to repair **Severance (2022)**\nWhy: it's missing\nResult: nothing changed: Sonarr can't be reached");
            ExceptionVerification.IgnoreWarns();
        }

        // Asked about season 1, which is all right: what was put right is in season 2.
        [Test]
        public async Task what_is_put_right_outside_the_pick_is_called_by_its_own_name()
        {
            var elsewhere = Sonarr.FilesOf[_series][0] with { SeasonNumber = 2 };
            Sonarr.FilesOf[_series][0] = elsewhere;
            var episodes = Sonarr.Episodes[_series];
            var at = episodes.FindIndex(e => e.EpisodeFileId == elsewhere.Id);
            episodes[at] = episodes[at] with { SeasonNumber = 2 };

            (await Repair(season: 1)).Should().Contain("S2E1 was under Severance at Home (2020)");
        }

        [Test]
        public async Task what_the_feed_could_not_post_comes_with_the_next_start()
        {
            var configs = Mocker.Resolve<IDiscordGuildConfigRepository>();
            var config = Config;
            var channel = config.AdminFeedChannelId;
            config.AdminFeedChannelId = null;
            configs.Update(config);
            await Repair();

            config.AdminFeedChannelId = channel;
            configs.Update(config);
            AdminFeed.Messages.Should().BeEmpty();
            var feed = (AdminFeed)Mocker.Resolve<IAdminFeed>();
            feed.HandleAsync(new DiscordReadyEvent());
            feed.HandleAsync(new DiscordReadyEvent());

            AdminFeed.Messages.Should().ContainSingle().Which.Content.Should().EndWith("moved back from Severance at Home (2020)");
        }

        // Plex doesn't know the show by its ID, so nothing can be done.
        private async Task StuckAsync()
        {
            Plex.Known.Clear();
            await Repair();
            Told(Alice).Should().Contain("The admins have been told.");
        }
    }
}
