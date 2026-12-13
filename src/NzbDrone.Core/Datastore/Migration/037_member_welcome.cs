using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: the welcome message at the top of each member's channel, kept current like the panel.
    [Migration(37)]
    public class member_welcome : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("RequestarrUsers").AddColumn("WelcomeMessageId").AsString().Nullable();
        }
    }
}
