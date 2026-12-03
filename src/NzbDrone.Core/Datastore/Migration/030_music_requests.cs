using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: music. Artists and albums are known by MusicBrainz IDs (text); each gets a number of Requestarr's own
    // the first time it's seen, so a music request is found by its artist's number, as a show is by its TVDB ID. A music
    // request remembers the albums it asked for (their numbers in Seasons, their titles and kinds in Albums).
    [Migration(30)]
    public class music_requests : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Create.TableForModel("MusicKeys")
                .WithColumn("ForeignId").AsString().Unique();

            Alter.Table("Requests")
                .AddColumn("ArtistKey").AsInt32().Nullable()
                .AddColumn("Albums").AsString().Nullable();
        }
    }
}
