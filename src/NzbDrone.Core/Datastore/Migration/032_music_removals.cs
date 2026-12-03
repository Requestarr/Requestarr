using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: removal votes for music, by artist or by album. A proposal names its artist by Requestarr's number for
    // it, and the albums it takes by name for the messages (their numbers go in Seasons, as a show's seasons do).
    [Migration(32)]
    public class music_removals : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("RemovalProposals")
                .AddColumn("ArtistKey").AsInt32().Nullable()
                .AddColumn("Albums").AsString().Nullable();
        }
    }
}
