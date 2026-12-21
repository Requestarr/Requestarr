using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: the libraries a share already had when Requestarr took it over, never removed by Requestarr. Shares
    // taken over before (the only ones marked active) keep what they hold now as their own.
    [Migration(38)]
    public class kept_libraries : NzbDroneMigrationBase
    {
        private const int ActiveShare = 3;

        protected override void MainDbUpgrade()
        {
            Alter.Table("MediaServerAccounts").AddColumn("KeptLibraries").AsString().Nullable();
            Execute.Sql($"UPDATE \"MediaServerAccounts\" SET \"KeptLibraries\" = \"SharedLibraries\" WHERE \"ShareStatus\" = {ActiveShare} AND \"RemoteShareId\" IS NOT NULL");
        }
    }
}
