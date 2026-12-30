using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: the daily check of the media server is called Library Repair now, and keeps when it last ran.
    [Migration(51)]
    public class library_repair_task : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Execute.Sql("UPDATE \"ScheduledTasks\" SET \"TypeName\" = 'Requestarr.Core.MediaServers.LibraryRepairCommand' WHERE \"TypeName\" = 'Requestarr.Core.MediaServers.MediaServerLibraryCheckCommand'");
        }
    }
}
