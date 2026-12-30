using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: whether a member could download from the media server when their share ended for a while, to give it back
    // the same way. The setting itself is only ever on the server, so nobody's changes here.
    [Migration(53)]
    public class media_server_downloads : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("MediaServerAccounts").AddColumn("Downloads").AsBoolean().Nullable();
        }
    }
}
