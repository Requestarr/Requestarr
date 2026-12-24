using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: the version (cut) picked on a request's card; empty for the server default, as every earlier request is.
    [Migration(42)]
    public class request_editions : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("Requests").AddColumn("Edition").AsString().Nullable();
        }
    }
}
