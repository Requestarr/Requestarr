using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.MediaServers
{
    // The daily look at what Plex shows next to what the apps have: requested titles are put right, the rest waits for Fix.
    [TestFixture]
    public class MediaServerProblemsFixture : PlexProblemScenario
    {
        private const string Folder = $"{FakePlexServer.Tv}/Severance (2022)/Season 1";
        private const string First = $"{Folder}/e1.mkv";
        private const string Second = $"{Folder}/e2.mkv";

        private int _series;

        // Episode 1 is under another show, as itself and under it: the owner's case.
        [SetUp]
        public void SeveranceThereTwice()
        {
            _series = Sonarr.AddToLibrary(Severance);
            Sonarr.Catalog.Single(c => c.TvdbId == Severance).Path = "/data/tv/Severance (2022)";
            Sonarr.FilesOf[_series] = new List<LibraryFile>
            {
                new(1, new JObject()) { Path = "/data/tv/Severance (2022)/Season 1/e1.mkv", Size = 11 },
                new(2, new JObject()) { Path = "/data/tv/Severance (2022)/Season 1/e2.mkv", Size = 22 }
            };

            Plex.Disk[First] = Plex.Disk[Second] = true;
            Plex.Sizes[First] = 11;
            Plex.Sizes[Second] = 22;
            Plex.Items.Add(new PlexItem("5", "Severance", 2022, new[] { $"tvdb://{Severance}" }) { Guid = "plex://show/severance" });
            Plex.Items.Add(new PlexItem("6", "Severance at Home", 2020, new[] { "tvdb://462015" }) { Guid = "plex://show/home" });
            Plex.Under[First] = "6";
            Plex.Under[Second] = "5";
            Plex.Known[$"tvdb-{Severance}"] = Plex.Items[0];
        }

        private void Requested() => Mocker.Resolve<IRequestRepository>().Insert(new Request
        {
            ContentType = ContentType.Tv, Title = "Severance", Year = 2022, TvdbId = Severance, BackendId = Instance("Sonarr").Id, ExternalItemId = _series, Status = RequestStatus.Available, OwnerUserId = UserFor(Alice).Id
        });

        [Test]
        public async Task a_requested_title_is_put_right_with_nobody_pressing_anything()
        {
            Requested();

            await Problems.CheckAsync();

            Plex.Items.Should().ContainSingle(i => i.Key == "5");
            Plex.Under.Values.Should().AllBe("5");
            Problems.All().Should().BeEmpty();
            Posts.Should().ContainSingle();
            Posts[0].Content.Should().Be("**Library repair:** fixed 1 title.");
            Posts[0].Buttons.Should().BeEmpty();
            AuditTrail.Last(a => a.Action == MediaServerFixes.ResultAction).Detail.Should().Be("Severance (2022): right. Removed the wrong entry, Severance at Home (2020).");

            await Problems.CheckAsync();
            Posts.Should().ContainSingle("nothing's wrong any more");
        }

        [Test]
        public async Task a_title_nobody_requested_waits_for_fix_in_the_private_list()
        {
            await Problems.CheckAsync();

            Problems.All().Single().Should().BeEquivalentTo(new { Title = "Severance (2022)", Problem = "1 episode is under the wrong show.", State = MediaServerProblemState.Open });
            Plex.Did.Should().BeEmpty();
            Posts.Single().Content.Should().Be("**Library repair:** 1 title needs a look.");

            var list = (await Press(Posts[0].Buttons.Single().CustomId)).LastReply;
            list.Ephemeral.Should().BeTrue();
            list.Cards.Single().Text.Should().Be("**Severance (2022)** · TV\n1 episode is under the wrong show.\nSonarr: Severance (2022). Plex: Severance at Home (2020).\nThe file is Severance (2022): 1 release name says 2022, and 1 release name says Severance.\nMove 1 episode to Severance (2022).");

            var after = (await Press(list.Cards[0].Buttons.Single().CustomId)).LastReply;
            after.Cards.Single().Text.Should().Be("Nothing needs repair.");
            Plex.Under[First].Should().Be("5");
            Posts.Should().ContainSingle("whoever pressed Fix saw it work");
        }

        [Test]
        public async Task one_that_cannot_be_put_right_says_why_and_is_not_tried_or_told_again()
        {
            Requested();
            Plex.Known.Clear();

            await Problems.CheckAsync();
            var did = Plex.Did.Count;
            await Problems.CheckAsync();

            Problems.All().Single().Reason.Should().Contain($"tvdb://{Severance}");
            AuditTrail.Last(a => a.Action == MediaServerFixes.ResultAction).Detail.Should().NotContain("Removed");
            Plex.Did.Should().HaveCount(did);
            Posts.Single().Content.Should().Be("**Library repair:** 1 title needs a look.");
        }

        [Test]
        public async Task fix_all_puts_every_one_right()
        {
            Plex.Items.Add(new PlexItem("7", "Gone Show", 2001, new[] { "tvdb://7" }) { Guid = "plex://show/gone" });
            Plex.Under[$"{FakePlexServer.Tv}/Gone Show/Season 1/e1.mkv"] = "7";
            await Problems.CheckAsync();
            Problems.All().Select(p => $"{p.Title}: {p.Problem}").Should().Equal("Gone Show (2001): Plex still lists it, but the file is gone.", "Severance (2022): 1 episode is under the wrong show.");

            Problems.FixAll(Actor.Web("owner")).Message.Should().Be("Fixing 2 titles, one at a time.");

            Problems.All().Should().BeEmpty();
            Plex.Items.Should().ContainSingle(i => i.Key == "5");
            Plex.Did.Should().Contain($"scan {FakePlexServer.Tv}/Gone Show");
            Problems.FixAll(Actor.Web("owner")).Success.Should().BeFalse();
        }

        // Its folder is the only one there: nothing says the disk isn't just away.
        [Test]
        public async Task a_dead_entry_stays_when_nothing_beside_it_can_be_read()
        {
            Sonarr.FilesOf.Clear();
            Plex.Disk.Clear();
            Plex.Disk[$"{FakePlexServer.Tv}/readme.txt"] = true;
            Plex.Under.Remove(Second);
            await Problems.CheckAsync();

            var problem = Problems.All().Single();
            Problems.Fix(problem.Id, Actor.Web("owner"));

            Problems.All().Single().Reason.Should().Contain("may only be on a disk that's away");
            Plex.Did.Should().BeEmpty();
            Plex.Under.Should().ContainKey(First);
        }

        [Test]
        public async Task an_app_that_cannot_be_asked_changes_nothing_in_the_list()
        {
            await Problems.CheckAsync();
            Sonarr.Unreachable = true;

            await Problems.CheckAsync();

            Problems.All().Should().ContainSingle();
            ExceptionVerification.ExpectedWarns(1);
        }

        // Plex goes away between the check and the repair, and comes back.
        [Test]
        public async Task a_requested_title_waits_for_a_server_that_is_away_and_is_put_right_after()
        {
            Requested();
            var problems = (MediaServerProblems)Problems;
            problems.Background = _ => Task.CompletedTask;
            await problems.CheckAsync();
            problems.Background = work => work();
            Plex.IsDown = true;

            problems.Execute(new MediaServerFixCheckCommand());
            Problems.All().Single().State.Should().Be(MediaServerProblemState.Queued);
            Posts.Should().BeEmpty();

            Plex.IsDown = false;
            problems.Execute(new MediaServerFixCheckCommand());
            Plex.Under[First].Should().Be("5");
            Posts.Single().Content.Should().Be("**Library repair:** fixed 1 title.");
        }

        // Found long ago; the disks of six shows went away since, with this one's folder.
        [Test]
        public async Task a_dead_entry_is_looked_at_again_before_it_is_let_go()
        {
            Plex.Items.Add(new PlexItem("7", "Gone Show", 2001, new[] { "tvdb://7" }) { Guid = "plex://show/gone" });
            Plex.Under[$"{FakePlexServer.Tv}/Gone Show/Season 1/e1.mkv"] = "7";
            var problems = (MediaServerProblems)Problems;
            await problems.CheckAsync();

            foreach (var id in Enumerable.Range(10, 6))
            {
                Plex.Items.Add(new PlexItem($"{id}", $"Show {id}", 2000, new[] { $"tvdb://{id}" }));
                Plex.Under[$"{FakePlexServer.Tv}/Show {id}/Season 1/e1.mkv"] = $"{id}";
            }

            problems.Clock = () => DateTime.UtcNow.AddHours(1);
            problems.Fix(Problems.All().Single(p => p.Title == "Gone Show (2001)").Id, Actor.Web("owner"));

            Problems.All().Single(p => p.Title == "Gone Show (2001)").Reason.Should().Contain("may only be on a disk that's away");
            Plex.Did.Should().BeEmpty();

            // The library has a row of its own meanwhile, which only the admin can do something about: it goes once the disk
            // is back.
            var library = Problems.All().Single(p => p.Title == "TV");
            library.Plan.Should().StartWith("Bring the disk back.");
            problems.Fix(library.Id, Actor.Web("owner")).Success.Should().BeFalse();

            Enumerable.Range(10, 6).ToList().ForEach(id => Plex.Disk[$"{FakePlexServer.Tv}/Show {id}/Season 1/e1.mkv"] = true);
            await problems.CheckAsync();
            Problems.All().Should().NotContain(p => p.Title == "TV");
        }

        [Test]
        public async Task a_title_does_not_wait_for_ever_and_is_tried_again_by_the_next_check()
        {
            Requested();
            var problems = (MediaServerProblems)Problems;
            problems.Background = _ => Task.CompletedTask;
            await problems.CheckAsync();
            problems.Background = work => work();
            Plex.IsDown = true;
            problems.Clock = () => DateTime.UtcNow.AddHours(2);

            problems.Execute(new MediaServerFixCheckCommand());
            Problems.All().Single().Should().BeEquivalentTo(new { State = MediaServerProblemState.Open, Reason = "Requestarr couldn't reach Plex" });
            AuditTrail.Should().NotContain(a => a.Action == MediaServerFixes.ResultAction);

            Plex.IsDown = false;
            await problems.CheckAsync();
            Plex.Under[First].Should().Be("5");
        }

        [Test]
        public async Task news_that_could_not_be_posted_is_posted_later()
        {
            var problems = (MediaServerProblems)Problems;
            var channel = Discord.Channels[AdminChannel];
            Discord.Channels.Remove(AdminChannel);
            await problems.CheckAsync();
            ExceptionVerification.ExpectedWarns(1);

            Discord.Channels[AdminChannel] = channel;
            problems.Execute(new MediaServerFixCheckCommand());
            Posts.Should().BeEmpty("it isn't tried every minute");

            problems.Clock = () => DateTime.UtcNow.AddHours(2);
            problems.Execute(new MediaServerFixCheckCommand());
            Posts.Should().ContainSingle();
        }

        [Test]
        public async Task a_repair_a_restart_cut_off_goes_on()
        {
            await Problems.CheckAsync();
            var repository = Mocker.Resolve<IMediaServerProblemRepository>();
            var row = repository.All().Single();
            row.State = MediaServerProblemState.Working;
            repository.Update(row);

            ((MediaServerProblems)Problems).Execute(new MediaServerFixCheckCommand());

            Problems.All().Should().BeEmpty();
            Plex.Under[First].Should().Be("5");
        }
    }
}
