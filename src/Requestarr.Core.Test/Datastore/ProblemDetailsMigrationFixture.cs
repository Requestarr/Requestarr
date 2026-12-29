using System;
using System.Linq;
using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Datastore
{
    // A repair still waiting when the update came was never checked against the files: it's an admin's again, and the check
    // that asks them comes soon after the start.
    [TestFixture]
    public class ProblemDetailsMigrationFixture : MigrationTest<media_server_problem_details>
    {
        private const string Check = "Requestarr.Core.MediaServers.MediaServerLibraryCheckCommand";

        [Test]
        public void what_was_found_before_waits_for_the_next_check_which_comes_soon()
        {
            var at = DateTime.UtcNow;
            var db = WithDapperMigrationTestDb(c =>
            {
                foreach (var state in new[] { 0, 1, 2, 3 })
                {
                    c.Insert.IntoTable("MediaServerProblems").Row(new { ServerId = 1, ContentType = 1, BackendId = 1, ItemId = 1, Told = false, Title = $"Title {state}", Problem = "Not in Plex", State = state, ByItself = true, Found = at, Entries = "[]" });
                }

                foreach (var action in new[] { "mediaserver.fix.result", "mediaserver.fix.result", "mediaserver.match", "request.approve" })
                {
                    c.Insert.IntoTable("AuditEntries").Row(new { Actor = "system", Action = action, TargetType = "title", TargetId = "1:55", Detail = $"By {action}", Timestamp = at, Recorded = at });
                }

                c.Insert.IntoTable("ScheduledTasks").Row(new { TypeName = Check, Interval = 1440, LastExecution = at });
                c.Insert.IntoTable("ScheduledTasks").Row(new { TypeName = "Another", Interval = 60, LastExecution = at });
            });

            db.Query<(int State, string Files, string Sides)>("SELECT \"State\", \"Files\", \"Sides\" FROM \"MediaServerProblems\" ORDER BY \"Id\"")
                .Should().Equal((0, "[]", "[]"), (0, "[]", "[]"), (0, "[]", "[]"), (3, "[]", "[]"));
            db.Query<string>("SELECT \"TypeName\" FROM \"ScheduledTasks\"").ToList().Should().Equal("Another");

            // What was put right so far is to be looked at again, once each.
            db.Query<(string Target, string Detail)>("SELECT \"Target\", \"Detail\" FROM \"RepairLookBacks\" ORDER BY \"Detail\"")
                .Should().Equal(("1:55", "By mediaserver.fix.result"), ("1:55", "By mediaserver.match"));
        }
    }
}
