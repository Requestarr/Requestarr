using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: an account an admin unlinked belongs to no member until its share is let go on the media server. Every
    // link there is stays as it is.
    [Migration(45)]
    public class unlinked_accounts : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("MediaServerAccounts").AlterColumn("UserId").AsInt32().Nullable();
        }
    }
}
