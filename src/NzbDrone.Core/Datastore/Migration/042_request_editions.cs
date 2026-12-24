using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: the version (cut) picked on a request's card, empty for the server default as every earlier request is,
    // whether it's kept apart from the title's standard copy, and how a show was before the version took its place.
    [Migration(42)]
    public class request_editions : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("Requests")
                .AddColumn("Edition").AsString().Nullable()
                .AddColumn("KeptApart").AsBoolean().WithDefaultValue(false)
                .AddColumn("Replaced").AsString().Nullable();
        }
    }
}
