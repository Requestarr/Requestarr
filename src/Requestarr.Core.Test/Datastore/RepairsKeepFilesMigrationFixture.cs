using System;
using System.Linq;
using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Datastore
{
    // A row that would have replaced a file only says what to use for that, and every title repaired or called right before
    // is asked whose files it has, once.
    [TestFixture]
    public class RepairsKeepFilesMigrationFixture : MigrationTest<repairs_keep_files>
    {
        private const int Remove = 4;
        private const int Replace = 7;

        [Test]
        public void nothing_replaces_a_file_any_more_and_what_was_repaired_is_looked_at_again()
        {
            var at = DateTime.UtcNow;
            var db = WithDapperMigrationTestDb(c =>
            {
                foreach (var (fix, plan) in new[] { (Replace, "Search for the right one"), (Remove, "Remove the entry") })
                {
                    c.Insert.IntoTable("MediaServerProblems").Row(new { ServerId = 1, ContentType = 1, BackendId = 1, ItemId = 1, Told = false, Title = "A title", Problem = "Wrong", Fix = fix, Plan = plan, State = 1, ByItself = false, Found = at, Entries = "[]", Files = "[]", Sides = "[]", WrongFiles = "[]" });
                }

                foreach (var (action, detail) in new[] { ("mediaserver.fix.result", "Repaired"), ("mediaserver.fix.result", "Waiting"), ("mediaserver.match", "Right"), ("request.approve", "Approved") })
                {
                    c.Insert.IntoTable("AuditEntries").Row(new { Actor = "system", Action = action, TargetType = "title", TargetId = "1:55", Detail = detail, Timestamp = at, Recorded = at });
                }

                c.Insert.IntoTable("RepairLookBacks").Row(new { Target = "1:55", Detail = "Waiting" });
                c.Insert.IntoTable("ScheduledTasks").Row(new { TypeName = typeof(LibraryRepairCommand).FullName, Interval = 1440, LastExecution = at });
                c.Insert.IntoTable("ScheduledTasks").Row(new { TypeName = "Another", Interval = 60, LastExecution = at });
            });

            db.Query<(int Fix, string Plan, int State)>("SELECT \"Fix\", \"Plan\", \"State\" FROM \"MediaServerProblems\" ORDER BY \"Id\"")
                .Should().Equal((0, "Use /replace to get the right one.", 0), (Remove, "Remove the entry", 1));
            db.Query<string>("SELECT \"Detail\" FROM \"RepairLookBacks\" ORDER BY \"Detail\"").ToList().Should().Equal("Repaired", "Right", "Waiting");
            db.Query<string>("SELECT \"TypeName\" FROM \"ScheduledTasks\"").ToList().Should().Equal("Another");
        }
    }
}
