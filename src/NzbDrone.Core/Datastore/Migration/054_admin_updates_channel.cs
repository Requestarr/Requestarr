using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: the admins' channel of what's new in each version, and whether the version cards that were in the admin
    // channel have all moved there.
    [Migration(54)]
    public class admin_updates_channel : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("DiscordGuildConfigs").AddColumn("AdminUpdatesChannelId").AsString().Nullable();
            Alter.Table("DiscordGuildConfigs").AddColumn("AdminCardsMoved").AsBoolean().WithDefaultValue(false);
        }
    }
}
