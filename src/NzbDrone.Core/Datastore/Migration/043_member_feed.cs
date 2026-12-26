using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: the feed every member reads, in the Requestarr Info group, takes the admin feed's place.
    // DiscordGuildConfigs.FeedChannelId stays the admin feed's channel until setup has deleted it. The cards in it go with
    // it, so nothing points at them any more; what still needs an admin gets a card in the admin channel.
    [Migration(43)]
    public class member_feed : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("DiscordGuildConfigs")
                .AddColumn("InfoCategoryId").AsString().Nullable()
                .AddColumn("MemberFeedChannelId").AsString().Nullable()
                .AddColumn("MemberFeedStarted").AsDateTimeOffset().Nullable();
            Delete.Column("FeedSeeded").FromTable("DiscordGuildConfigs");

            Alter.Table("Requests")
                .AddColumn("TroubleMessageId").AsString().Nullable()
                .AddColumn("PartsHave").AsInt32().WithDefaultValue(0)
                .AddColumn("PartsTotal").AsInt32().WithDefaultValue(0)
                .AddColumn("MoreToCome").AsBoolean().WithDefaultValue(false);
            Execute.Sql("UPDATE \"Requests\" SET \"FeedMessageId\" = NULL");

            Alter.Table("RequestSubscribers").AddColumn("FromFeed").AsBoolean().WithDefaultValue(false);

            Rename.Column("FeedMessageId").OnTable("RemovalProposals").To("AdminMessageId");
            Execute.Sql("UPDATE \"RemovalProposals\" SET \"AdminMessageId\" = NULL");
            Rename.Column("FeedMessageId").OnTable("EpisodeFlags").To("AdminMessageId");
            Execute.Sql("UPDATE \"EpisodeFlags\" SET \"AdminMessageId\" = NULL");

            // Imported requests waiting to be posted in the admin feed.
            Execute.Sql("DELETE FROM \"HistoryPosts\" WHERE \"Destination\" = 0");
            Delete.Index("IX_HistoryPosts_RequestId_Destination_ChannelId").OnTable("HistoryPosts");
            Delete.Column("Destination").FromTable("HistoryPosts");
            Create.Index("IX_HistoryPosts_RequestId_ChannelId").OnTable("HistoryPosts")
                .OnColumn("RequestId").Ascending()
                .OnColumn("ChannelId").Ascending()
                .WithOptions().Unique();
        }
    }
}
