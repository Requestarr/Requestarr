using System.Collections.Generic;
using System.Data;
using System.Text.Json.Nodes;
using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: each Sonarr's rule for two people wanting different versions of an anime show becomes its default
    // language for new anime requests. "sub" (sub won) becomes Sub; "dub" and "first" (whoever asked first) become Dub,
    // the list's first choice. Shows and requests keep the language they have. Members now ask to switch a show's
    // language and an admin decides (LanguageSwitches).
    [Migration(28)]
    public class anime_default_language : NzbDroneMigrationBase
    {
        private const string OldKey = "animePriority";
        private const string NewKey = "animeLanguage";
        private const string Sub = "sub";
        private const string Dub = "dub";

        protected override void MainDbUpgrade()
        {
            Execute.WithConnection(SetDefaultLanguages);

            Create.TableForModel("LanguageSwitches")
                .WithColumn("BackendId").AsInt32()
                .WithColumn("TvdbId").AsInt32()
                .WithColumn("Title").AsString()
                .WithColumn("Year").AsInt32().Nullable()
                .WithColumn("PosterUrl").AsString().Nullable()
                .WithColumn("Language").AsInt32()
                .WithColumn("UserId").AsInt32()
                .WithColumn("RequestId").AsInt32().Nullable()
                .WithColumn("Status").AsInt32()
                .WithColumn("Asked").AsDateTimeOffset()
                .WithColumn("Decided").AsDateTimeOffset().Nullable()
                .WithColumn("DecidedByUserId").AsInt32().Nullable()
                .WithColumn("DecidedByName").AsString().Nullable()
                .WithColumn("CardMessageId").AsString().Nullable();
        }

        private static void SetDefaultLanguages(IDbConnection connection, IDbTransaction transaction)
        {
            foreach (var (id, settings) in ReadSonarrs(connection, transaction))
            {
                var old = settings.TryGetPropertyValue(OldKey, out var value) && value is JsonValue text && text.TryGetValue(out string rule) ? rule : null;

                settings[NewKey] = string.Equals(old?.Trim(), Sub, System.StringComparison.OrdinalIgnoreCase) ? Sub : Dub;
                settings.Remove(OldKey);
                Write(connection, transaction, id, settings);
            }
        }

        private static List<(int Id, JsonObject Settings)> ReadSonarrs(IDbConnection connection, IDbTransaction transaction)
        {
            var rows = new List<(int, JsonObject)>();

            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT \"Id\", \"Settings\" FROM \"Backends\" WHERE \"Implementation\" = 'Sonarr'";

            using var reader = command.ExecuteReader();

            while (reader.Read())
            {
                var settings = reader.IsDBNull(1) ? null : JsonNode.Parse(reader.GetString(1)) as JsonObject;
                rows.Add((reader.GetInt32(0), settings ?? new JsonObject()));
            }

            return rows;
        }

        private static void Write(IDbConnection connection, IDbTransaction transaction, int id, JsonObject settings)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "UPDATE \"Backends\" SET \"Settings\" = @settings WHERE \"Id\" = @id";
            AddParameter(command, "@settings", settings.ToJsonString());
            AddParameter(command, "@id", id);
            command.ExecuteNonQuery();
        }

        private static void AddParameter(IDbCommand command, string name, object value)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }
    }
}
