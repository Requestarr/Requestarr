using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: each connection's titles as last read, for the title lists right after a start, and the titles being put
    // right on a media server.
    [Migration(46)]
    public class title_lists_and_server_fixes : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Create.TableForModel("SavedLibraries")
                .WithColumn("BackendId").AsInt32().Unique()
                .WithColumn("Titles").AsString();

            Create.TableForModel("MediaServerFixes")
                .WithColumn("ServerId").AsInt32()
                .WithColumn("For").AsInt32()
                .WithColumn("UserId").AsInt32().Nullable()
                .WithColumn("ContentType").AsInt32()
                .WithColumn("BackendId").AsInt32()
                .WithColumn("ItemId").AsInt32()
                .WithColumn("Label").AsString()
                .WithColumn("Title").AsString()
                .WithColumn("Year").AsInt32().Nullable()
                .WithColumn("Ids").AsString().WithDefaultValue("[]")
                .WithColumn("Folder").AsString()
                .WithColumn("Files").AsString().WithDefaultValue("[]")
                .WithColumn("IsOnePiece").AsBoolean()
                .WithColumn("Done").AsInt32()
                .WithColumn("Asked").AsDateTimeOffset()
                .WithColumn("Changed").AsDateTimeOffset()
                .WithColumn("Told").AsBoolean()
                .WithColumn("Finished").AsDateTimeOffset().Nullable()
                .WithColumn("Succeeded").AsBoolean()
                .WithColumn("Message").AsString().Nullable();
        }
    }
}
