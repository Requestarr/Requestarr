using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: each connection's titles as last read, for the title lists right after a start.
    [Migration(46)]
    public class library_titles : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Create.TableForModel("SavedLibraries")
                .WithColumn("BackendId").AsInt32().Unique()
                .WithColumn("Titles").AsString();
        }
    }
}
