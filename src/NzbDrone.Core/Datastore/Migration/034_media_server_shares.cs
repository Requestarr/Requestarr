using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: what each linked account is shared on its media server (the share's id there, the account it went to
    // and its libraries), and why the last try to bring it up to date failed, so it's tried again.
    [Migration(34)]
    public class media_server_shares : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("MediaServerAccounts")
                .AddColumn("RemoteShareId").AsString().Nullable()
                .AddColumn("SharedWith").AsString().Nullable()
                .AddColumn("SharedLibraries").AsString().Nullable()
                .AddColumn("ShareError").AsString().Nullable();
        }
    }
}
