using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: the admins' feed of what members ask for with /repair, /replace and /upgrade, and what a repair is about.
    // AdminFeedChannelId is the new feed's channel; FeedChannelId stays the retired one's.
    [Migration(50)]
    public class repair_and_admin_feed : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("DiscordGuildConfigs").AddColumn("AdminFeedChannelId").AsString().Nullable();

            Create.TableForModel("AdminFeedCards")
                .WithColumn("Kind").AsInt32()
                .WithColumn("Who").AsString()
                .WithColumn("What").AsString()
                .WithColumn("Why").AsString().Nullable()
                .WithColumn("Result").AsString()
                .WithColumn("MessageId").AsString().Nullable()
                .WithColumn("IsPosted").AsBoolean();

            // A replaced copy's card in the admin channel is done with: the feed has its own.
            Alter.Table("EpisodeFlags").AddColumn("FeedCardId").AsInt32().Nullable();
            Delete.Column("AdminMessageId").FromTable("EpisodeFlags");

            Alter.Table("UpgradeAsks").AddColumn("FeedCardId").AsInt32().Nullable();
            Alter.Table("TitleUpgrades").AddColumn("FeedCardId").AsInt32().Nullable();

            Alter.Table("MediaServerFixes").AddColumn("Repair").AsString().Nullable();
            Alter.Table("MediaServerProblems").AddColumn("Askers").AsString().WithDefaultValue("[]");

            // What members whose repair waited for an admin are still to be told.
            Create.TableForModel("RepairAnswers")
                .WithColumn("Askers").AsString()
                .WithColumn("Answer").AsString()
                .WithColumn("Result").AsString();
        }
    }
}
