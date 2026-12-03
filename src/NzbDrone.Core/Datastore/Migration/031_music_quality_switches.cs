using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: a member asking for an artist's music in a lower quality waits for an admin (QualitySwitches), the way
    // an anime show's language switch does.
    [Migration(31)]
    public class music_quality_switches : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Create.TableForModel("QualitySwitches")
                .WithColumn("BackendId").AsInt32()
                .WithColumn("ArtistId").AsInt32()
                .WithColumn("ArtistKey").AsInt32()
                .WithColumn("Title").AsString()
                .WithColumn("PosterUrl").AsString().Nullable()
                .WithColumn("QualityProfileId").AsInt32()
                .WithColumn("QualityName").AsString()
                .WithColumn("FromName").AsString().Nullable()
                .WithColumn("UserId").AsInt32()
                .WithColumn("RequestId").AsInt32().Nullable()
                .WithColumn("Status").AsInt32()
                .WithColumn("Asked").AsDateTimeOffset()
                .WithColumn("Decided").AsDateTimeOffset().Nullable()
                .WithColumn("DecidedByUserId").AsInt32().Nullable()
                .WithColumn("DecidedByName").AsString().Nullable()
                .WithColumn("CardMessageId").AsString().Nullable();
        }
    }
}
