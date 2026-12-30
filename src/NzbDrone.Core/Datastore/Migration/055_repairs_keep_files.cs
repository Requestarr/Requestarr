using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: the list of what the media server shows wrong no longer replaces files, and titles repaired or found right
    // before are asked once more whether their files are their own.
    [Migration(55)]
    public class repairs_keep_files : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            // 7 was Replace. An open message's button for one finds nothing to do and says the same.
            Execute.Sql("UPDATE \"MediaServerProblems\" SET \"Fix\" = 0, \"Plan\" = 'Use /replace to get the right one.', \"State\" = CASE \"State\" WHEN 4 THEN 4 ELSE 0 END WHERE \"Fix\" = 7");
            Delete.Column("WrongFiles").FromTable("MediaServerProblems");

            Execute.Sql("INSERT INTO \"RepairLookBacks\" (\"Target\", \"Detail\") SELECT DISTINCT \"TargetId\", \"Detail\" FROM \"AuditEntries\" WHERE \"Action\" IN ('mediaserver.fix.result', 'mediaserver.match') AND NOT EXISTS (SELECT 1 FROM \"RepairLookBacks\" WHERE \"Target\" = \"TargetId\" AND \"RepairLookBacks\".\"Detail\" = \"AuditEntries\".\"Detail\")");

            // Without its last run, the check comes soon after the start.
            Execute.Sql("DELETE FROM \"ScheduledTasks\" WHERE \"TypeName\" = 'Requestarr.Core.MediaServers.LibraryRepairCommand'");
        }
    }
}
