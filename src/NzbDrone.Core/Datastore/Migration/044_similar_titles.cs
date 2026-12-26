using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: titles that can be mistaken for another (Lookalikes.TitleWatch), and titles whose match on the media
    // server is looked at once their new file is there (MediaServers.MatchCheck).
    [Migration(44)]
    public class similar_titles : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Create.TableForModel("TitleWatches")
                .WithColumn("ContentType").AsInt32()
                .WithColumn("BackendId").AsInt32()
                .WithColumn("ItemId").AsInt32()
                .WithColumn("Lookalikes").AsString().WithDefaultValue("[]")
                .WithColumn("KnownFiles").AsString().WithDefaultValue("[]")
                .WithColumn("KnownDownloads").AsString().WithDefaultValue("[]")
                .WithColumn("Due").AsString().WithDefaultValue("[]")
                .WithColumn("Taking").AsString().WithDefaultValue("[]");
            Create.Index("IX_TitleWatches_BackendId_ItemId").OnTable("TitleWatches")
                .OnColumn("BackendId").Ascending()
                .OnColumn("ItemId").Ascending()
                .WithOptions().Unique();

            Create.TableForModel("MatchChecks")
                .WithColumn("ContentType").AsInt32()
                .WithColumn("BackendId").AsInt32()
                .WithColumn("ItemId").AsInt32()
                .WithColumn("Since").AsDateTimeOffset();
        }
    }
}
