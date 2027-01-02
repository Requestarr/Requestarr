using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: how the downloads of each part a request still misses go, and whether the admin channel's cards for trouble
    // that was over, which earlier versions left there, have been taken away.
    [Migration(57)]
    public class watched_parts : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("Requests")
                .AddColumn("Watched").AsString().Nullable()
                .AddColumn("HistoryAsked").AsDateTimeOffset().Nullable();
            Alter.Table("DiscordGuildConfigs").AddColumn("OldTroubleCardsGone").AsBoolean().WithDefaultValue(false);
        }
    }
}
