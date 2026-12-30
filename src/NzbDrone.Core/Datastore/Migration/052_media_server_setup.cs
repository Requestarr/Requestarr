using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: a member who accepts their media server invite is sent its setup steps. An invite sent before this may
    // have been accepted long ago, which nothing noticed: only one accepted from now on gets them. A share the admin made
    // on the server itself was taken for accepted whether or not it was, so those are looked at once too.
    [Migration(52)]
    public class media_server_setup : NzbDroneMigrationBase
    {
        // ShareStatus, as it was numbered then.
        private const int Invited = 2;
        private const int Active = 3;

        protected override void MainDbUpgrade()
        {
            Alter.Table("MediaServerAccounts").AddColumn("SetupFrom").AsDateTimeOffset().Nullable();
            Execute.Sql($"UPDATE \"MediaServerAccounts\" SET \"ShareStatus\" = {Invited} WHERE \"ShareStatus\" = {Active} AND \"RemoteShareId\" IS NOT NULL AND \"OwnerId\" IS NULL AND \"KeptLibraries\" LIKE '%\"%'");
            Execute.Sql($"UPDATE \"MediaServerAccounts\" SET \"SetupFrom\" = strftime('%Y-%m-%d %H:%M:%fZ', 'now') WHERE \"ShareStatus\" = {Invited}");
        }
    }
}
