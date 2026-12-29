using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: what each side says about a title the media server shows wrong, what will be done about it, and what its
    // files say.
    [Migration(49)]
    public class media_server_problem_details : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("MediaServerProblems")
                .AddColumn("Says").AsString().Nullable()
                .AddColumn("Fix").AsInt32().WithDefaultValue(0)
                .AddColumn("Plan").AsString().Nullable()
                .AddColumn("Folder").AsString().Nullable()
                .AddColumn("Files").AsString().WithDefaultValue("[]")
                .AddColumn("ShownAs").AsString().Nullable()
                .AddColumn("ShownKey").AsString().Nullable()
                .AddColumn("Answer").AsInt32().Nullable()
                .AddColumn("Why").AsString().Nullable()
                .AddColumn("Sides").AsString().WithDefaultValue("[]")
                .AddColumn("WrongFiles").AsString().WithDefaultValue("[]")
                .AddColumn("Tried").AsDateTimeOffset().Nullable()
                .AddColumn("LookedBack").AsBoolean().WithDefaultValue(false);

            // What was found before is only put right once a check has asked the files. Without its last run, the check comes
            // soon after the start, as on a new install.
            Execute.Sql("UPDATE \"MediaServerProblems\" SET \"State\" = 0, \"ByItself\" = 0 WHERE \"State\" IN (1, 2)");
            Execute.Sql("DELETE FROM \"ScheduledTasks\" WHERE \"TypeName\" = 'Requestarr.Core.MediaServers.MediaServerLibraryCheckCommand'");
        }
    }
}
