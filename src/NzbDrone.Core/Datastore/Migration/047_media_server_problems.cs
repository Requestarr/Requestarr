using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: what the media server shows wrong, found by the daily check, and what putting a title right cleared there.
    [Migration(47)]
    public class media_server_problems : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Create.TableForModel("MediaServerProblems")
                .WithColumn("ServerId").AsInt32()
                .WithColumn("ContentType").AsInt32()
                .WithColumn("BackendId").AsInt32()
                .WithColumn("ItemId").AsInt32()
                .WithColumn("Library").AsString().Nullable()
                .WithColumn("Entries").AsString().WithDefaultValue("[]")
                .WithColumn("Title").AsString()
                .WithColumn("Problem").AsString()
                .WithColumn("Found").AsDateTimeOffset()
                .WithColumn("State").AsInt32()
                .WithColumn("ByItself").AsBoolean()
                .WithColumn("Told").AsBoolean()
                .WithColumn("Reason").AsString().Nullable()
                .WithColumn("FixId").AsInt32().Nullable();

            Alter.Table("MediaServerFixes")
                .AddColumn("Library").AsString().Nullable()
                .AddColumn("Entries").AsString().WithDefaultValue("[]")
                .AddColumn("Found").AsString().WithDefaultValue("[]")
                .AddColumn("Rest").AsString().WithDefaultValue("[]")
                .AddColumn("Unreached").AsBoolean().WithDefaultValue(false)
                .AddColumn("Reason").AsString().Nullable();
        }
    }
}
