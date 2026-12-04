using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text.Json.Nodes;
using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Requestarr: an admin's choices for one title (TitleSettings): its series fix on or off, overriding the server's
    // setting, and an anime show's Dub or Sub, overriding its Sonarr's default; none means it follows them. Series fixes
    // now ship with Requestarr, so the shipped Pokémon row leaves SeriesFixes (turned off, it becomes that show's choice),
    // and the fixes an admin added stay there, read-only, with their on or off kept the same way. An anime show whose
    // requests have the other language than its Sonarr's default was switched by an admin: that becomes its choice.
    [Migration(35)]
    public class title_settings : NzbDroneMigrationBase
    {
        private const int Tv = 2;

        protected override void MainDbUpgrade()
        {
            Create.TableForModel("TitleSettings")
                .WithColumn("ContentType").AsInt32()
                .WithColumn("ExternalId").AsInt32()
                .WithColumn("SeriesFix").AsBoolean().Nullable()
                .WithColumn("Language").AsInt32().Nullable();

            Create.Index("IX_TitleSettings_Title").OnTable("TitleSettings").OnColumn("ContentType").Ascending().OnColumn("ExternalId").Ascending().WithOptions().Unique();

            Execute.WithConnection(MoveChoices);
            Execute.Sql("DELETE FROM \"SeriesFixes\" WHERE \"Shipped\" = 1");
            Delete.Column("Enabled").Column("Shipped").FromTable("SeriesFixes");
        }

        private static void MoveChoices(IDbConnection connection, IDbTransaction transaction)
        {
            var choices = new Dictionary<int, (bool? Fix, int? Language)>();

            foreach (var tvdbId in Read(connection, transaction, "SELECT \"TvdbId\" FROM \"SeriesFixes\" WHERE \"Enabled\" = 0", r => r.GetInt32(0)))
            {
                choices[tvdbId] = (false, null);
            }

            foreach (var (tvdbId, language) in SwitchedShows(connection, transaction))
            {
                choices[tvdbId] = (choices.GetValueOrDefault(tvdbId).Fix, language);
            }

            foreach (var (tvdbId, (fix, language)) in choices)
            {
                using var command = Command(connection, transaction, "INSERT INTO \"TitleSettings\" (\"ContentType\", \"ExternalId\", \"SeriesFix\", \"Language\") VALUES (@type, @id, @fix, @language)");
                Add(command, "@type", Tv);
                Add(command, "@id", tvdbId);
                Add(command, "@fix", fix);
                Add(command, "@language", language);
                command.ExecuteNonQuery();
            }
        }

        // Anime shows whose latest request that reached Sonarr (approved or available) has the other language than its
        // Sonarr's default (1 Dub, 2 Sub).
        private static IEnumerable<(int TvdbId, int Language)> SwitchedShows(IDbConnection connection, IDbTransaction transaction)
        {
            const string backends = "SELECT \"Id\", \"Settings\" FROM \"Backends\" WHERE \"Implementation\" = 'Sonarr'";
            const string anime = "SELECT \"Id\", \"TvdbId\", \"Language\", \"BackendId\" FROM \"Requests\" WHERE \"Status\" IN (1, 5) AND \"Language\" IS NOT NULL AND \"TvdbId\" IS NOT NULL AND \"BackendId\" IS NOT NULL";

            var defaults = Read(connection, transaction, backends, r => (Id: r.GetInt32(0), Language: DefaultLanguage(r.IsDBNull(1) ? null : r.GetString(1))))
                .ToDictionary(b => b.Id, b => b.Language);
            var requests = Read(connection, transaction, anime, r => (Id: r.GetInt32(0), TvdbId: r.GetInt32(1), Language: r.GetInt32(2), BackendId: r.GetInt32(3)));

            return requests
                .GroupBy(r => r.TvdbId)
                .Select(g => g.OrderByDescending(r => r.Id).First())
                .Where(r => defaults.TryGetValue(r.BackendId, out var language) && language != r.Language)
                .Select(r => (r.TvdbId, r.Language));
        }

        private static int DefaultLanguage(string settings) =>
            JsonNode.Parse(settings ?? "{}") is JsonObject json && json.TryGetPropertyValue("animeLanguage", out var value) && value is JsonValue text &&
            text.TryGetValue(out string language) && string.Equals(language?.Trim(), "sub", System.StringComparison.OrdinalIgnoreCase)
                ? 2
                : 1;

        private static List<T> Read<T>(IDbConnection connection, IDbTransaction transaction, string sql, System.Func<IDataReader, T> row)
        {
            var rows = new List<T>();
            using var command = Command(connection, transaction, sql);
            using var reader = command.ExecuteReader();

            while (reader.Read())
            {
                rows.Add(row(reader));
            }

            return rows;
        }

        private static IDbCommand Command(IDbConnection connection, IDbTransaction transaction, string sql)
        {
            var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            return command;
        }

        private static void Add(IDbCommand command, string name, object value)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value ?? System.DBNull.Value;
            command.Parameters.Add(parameter);
        }
    }
}
