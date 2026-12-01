using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: a member flags a bad episode (/bad-episode). Its file is dropped in Sonarr and another version searched
    // for at once; the flag is kept so the member and the admin feed hear how the replacement ends.
    [Migration(29)]
    public class episode_flags : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Create.TableForModel("EpisodeFlags")
                .WithColumn("UserId").AsInt32()
                .WithColumn("BackendId").AsInt32()
                .WithColumn("SeriesId").AsInt32()
                .WithColumn("EpisodeId").AsInt32()
                .WithColumn("OldFileId").AsInt32()
                .WithColumn("TvdbId").AsInt32().Nullable()
                .WithColumn("EpisodeMonitored").AsBoolean()
                .WithColumn("Show").AsString()
                .WithColumn("SeasonNumber").AsInt32()
                .WithColumn("EpisodeNumber").AsInt32()
                .WithColumn("EpisodeTitle").AsString().Nullable()
                .WithColumn("Reason").AsInt32()
                .WithColumn("Note").AsString().Nullable()
                .WithColumn("State").AsInt32()
                .WithColumn("Block").AsInt32()
                .WithColumn("BlockedRelease").AsString().Nullable()
                .WithColumn("HistoryMark").AsInt32()
                .WithColumn("SearchCommandId").AsInt32().Nullable()
                .WithColumn("FollowedRequestId").AsInt32().Nullable()
                .WithColumn("ChannelId").AsString().Nullable()
                .WithColumn("MessageId").AsString().Nullable()
                .WithColumn("FeedMessageId").AsString().Nullable()
                .WithColumn("Flagged").AsDateTimeOffset()
                .WithColumn("Finished").AsDateTimeOffset().Nullable();
        }
    }
}
