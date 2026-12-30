using System;
using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Datastore
{
    // The daily check goes on as Library Repair, a day after it last ran and not once more after the update.
    [TestFixture]
    public class LibraryRepairTaskMigrationFixture : MigrationTest<library_repair_task>
    {
        [Test]
        public void the_check_keeps_when_it_last_ran()
        {
            var at = new DateTime(2026, 12, 29, 6, 0, 0, DateTimeKind.Utc);
            var db = WithDapperMigrationTestDb(c =>
                c.Insert.IntoTable("ScheduledTasks").Row(new { TypeName = "Requestarr.Core.MediaServers.MediaServerLibraryCheckCommand", Interval = 1440, LastExecution = at }));

            db.QuerySingle<(string Name, DateTime Last)>("SELECT \"TypeName\", \"LastExecution\" FROM \"ScheduledTasks\"")
                .Should().Be((typeof(LibraryRepairCommand).FullName, at));
        }
    }
}
