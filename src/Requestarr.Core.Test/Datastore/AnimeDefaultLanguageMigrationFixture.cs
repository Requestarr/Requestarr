using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Datastore
{
    // Each Sonarr's rule for two people wanting different versions becomes its default language: sub stays Sub, dub and
    // first become Dub. A Radarr is left as it was, and requests keep their language.
    [TestFixture]
    public class AnimeDefaultLanguageMigrationFixture : MigrationTest<anime_default_language>
    {
        [Test]
        public void each_sonarrs_priority_becomes_its_default_language()
        {
            var at = DateTime.UtcNow;
            var db = WithDapperMigrationTestDb(c =>
            {
                c.Insert.IntoTable("Backends").Row(new { Name = "Dub wins", Implementation = "Sonarr", Enable = true, Added = at, Settings = "{\"animePriority\": \"dub\"}" });
                c.Insert.IntoTable("Backends").Row(new { Name = "Sub wins", Implementation = "Sonarr", Enable = true, Added = at, Settings = "{\"animePriority\": \"sub\"}" });
                c.Insert.IntoTable("Backends").Row(new { Name = "First wins", Implementation = "Sonarr", Enable = true, Added = at, Settings = "{\"animePriority\": \"first\"}" });
                c.Insert.IntoTable("Backends").Row(new { Name = "Never set", Implementation = "Sonarr", Enable = true, Added = at, Settings = "{}" });
                c.Insert.IntoTable("Backends").Row(new { Name = "Radarr", Implementation = "Radarr", Enable = true, Added = at, Settings = "{\"url\": \"http://radarr:7878\"}" });
            });

            var settings = db.Query<(string Name, string Settings)>("SELECT \"Name\", \"Settings\" FROM \"Backends\" ORDER BY \"Id\"")
                .ToDictionary(r => r.Name, r => JsonNode.Parse(r.Settings)!.AsObject());

            settings.Where(s => s.Key != "Radarr").ToDictionary(s => s.Key, s => (string)s.Value["animeLanguage"]).Should().Equal(new Dictionary<string, string>
            {
                ["Dub wins"] = "dub",
                ["Sub wins"] = "sub",
                ["First wins"] = "dub",
                ["Never set"] = "dub"
            });
            settings.Values.Should().OnlyContain(s => !s.ContainsKey("animePriority"));
            settings["Radarr"].ToJsonString().Should().Be("{\"url\":\"http://radarr:7878\"}");
        }

        [Test]
        public void asks_to_switch_a_language_get_a_table_of_their_own()
        {
            var db = WithDapperMigrationTestDb(_ => { });

            db.Query<string>("SELECT name FROM pragma_table_info('LanguageSwitches')").Should()
                .Contain(new[] { "BackendId", "TvdbId", "Language", "UserId", "RequestId", "Status", "Asked", "CardMessageId" });
        }
    }
}
