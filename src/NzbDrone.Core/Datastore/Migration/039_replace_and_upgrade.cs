using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: /replace takes over from /bad-episode, for movies and music too. A flag says which kind of title it's
    // about; every flag made before was an episode (ContentType.Tv, 2), so they carry over as they are. A music flag
    // names its album, and every track file it dropped. /upgrade asks that need an admin wait in UpgradeAsks, as a music
    // quality switch does.
    [Migration(39)]
    public class replace_and_upgrade : NzbDroneMigrationBase
    {
        private const int Tv = 2;

        protected override void MainDbUpgrade()
        {
            Alter.Table("EpisodeFlags")
                .AddColumn("ContentType").AsInt32().NotNullable().WithDefaultValue(Tv)
                .AddColumn("AlbumId").AsInt32().Nullable()
                .AddColumn("Album").AsString().Nullable()
                .AddColumn("OldFileIds").AsString().Nullable();

            Create.TableForModel("UpgradeAsks")
                .WithColumn("BackendId").AsInt32()
                .WithColumn("ContentType").AsInt32()
                .WithColumn("ItemId").AsInt32()
                .WithColumn("Title").AsString()
                .WithColumn("PosterUrl").AsString().Nullable()
                .WithColumn("FromProfileId").AsInt32()
                .WithColumn("FromLabel").AsString()
                .WithColumn("ToProfileId").AsInt32()
                .WithColumn("ToLabel").AsString()
                .WithColumn("ToTier").AsString()
                .WithColumn("Within").AsBoolean()
                .WithColumn("UserId").AsInt32()
                .WithColumn("Status").AsInt32()
                .WithColumn("Asked").AsDateTimeOffset()
                .WithColumn("Decided").AsDateTimeOffset().Nullable()
                .WithColumn("DecidedByUserId").AsInt32().Nullable()
                .WithColumn("DecidedByName").AsString().Nullable()
                .WithColumn("CardMessageId").AsString().Nullable();
        }
    }
}
