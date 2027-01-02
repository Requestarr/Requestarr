using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: the searches and cards members have open, and the updates that wait until they're done with them.
    [Migration(58)]
    public class open_cards : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Create.TableForModel("OpenCards")
                .WithColumn("ChannelId").AsString()
                .WithColumn("MessageId").AsString()
                .WithColumn("IsPrivate").AsBoolean()
                .WithColumn("LastPress").AsDateTimeOffset()
                .WithColumn("IsLeft").AsBoolean()
                .WithColumn("Shown").AsString();

            Create.TableForModel("HeldUpdates")
                .WithColumn("ChannelId").AsString().Indexed()
                .WithColumn("Held").AsDateTimeOffset()
                .WithColumn("Message").AsString().Nullable()
                .WithColumn("Replaces").AsString().Nullable()
                .WithColumn("About").AsString().Nullable()
                .WithColumn("PostedAs").AsString().Nullable();
        }
    }
}
