using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: a member can be linked to the account that owns the media server, and an ask to be linked says when it's
    // that account.
    [Migration(48)]
    public class media_server_owner : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("MediaServerAccounts")
                .AddColumn("OwnerId").AsString().Nullable();

            Alter.Table("MediaServerAccessRequests")
                .AddColumn("OwnsServer").AsBoolean().WithDefaultValue(false);
        }
    }
}
