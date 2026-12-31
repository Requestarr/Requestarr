using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: every card in the members' feed has Follow, so the cards already there are drawn again, and a ready
    // show's episodes are remembered one by one instead of whether more are to come.
    [Migration(56)]
    public class feed_follow_always : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("Requests")
                .AddColumn("FeedCardDue").AsBoolean().WithDefaultValue(false)
                .AddColumn("EpisodesSeen").AsString().Nullable();
            Execute.Sql("UPDATE \"Requests\" SET \"FeedCardDue\" = 1 WHERE \"FeedMessageId\" IS NOT NULL");

            // Dropped by the database itself: Delete.Column rebuilds the table on SQLite, without its columns' defaults.
            Execute.Sql("ALTER TABLE \"Requests\" DROP COLUMN \"MoreToCome\"");
        }
    }
}
