using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: every series fix now has a name and a short description, and a request's card shows the description.
    // Requests that kept the Pokémon fix's old line get its description instead.
    [Migration(36)]
    public class series_fix_descriptions : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Execute.Sql("UPDATE \"Requests\" SET \"AppliedFix\" = 'Keeps Pokémon Horizons episodes out of the original series.' WHERE \"AppliedFix\" = 'keeps Pokémon Horizons'' episodes out of the original series'");
        }
    }
}
