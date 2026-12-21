using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: /upgrade puts a title on a temporary quality profile until its better copy comes (TitleUpgrades), and
    // keeps which profiles it made in an app (UpgradeProfiles), the only ones it ever deletes there. Titles /upgrade moved
    // before have no row, so they stay where they are.
    [Migration(40)]
    public class title_upgrades : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Create.TableForModel("TitleUpgrades")
                .WithColumn("BackendId").AsInt32()
                .WithColumn("ContentType").AsInt32()
                .WithColumn("ItemId").AsInt32()
                .WithColumn("Title").AsString()
                .WithColumn("UserId").AsInt32()
                .WithColumn("OriginalProfileId").AsInt32()
                .WithColumn("ChosenProfileId").AsInt32()
                .WithColumn("TemporaryProfileId").AsInt32()
                .WithColumn("FromLabel").AsString()
                .WithColumn("ToLabel").AsString()
                .WithColumn("OldFiles").AsString()
                .WithColumn("Status").AsInt32()
                .WithColumn("Started").AsDateTimeOffset()
                .WithColumn("Finished").AsDateTimeOffset().Nullable();

            Create.TableForModel("UpgradeProfiles")
                .WithColumn("BackendId").AsInt32()
                .WithColumn("ProfileId").AsInt32()
                .WithColumn("Name").AsString();
        }
    }
}
