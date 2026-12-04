using System;
using System.Linq;
using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Datastore
{
    // Series fixes now ship with Requestarr: the shipped Pokémon row leaves the database (turned off, that becomes the
    // show's own choice), a fix an admin added stays, read-only, and an anime show an admin switched away from its
    // Sonarr's default keeps that language as its own choice (a denied request never reached Sonarr, so it's no choice).
    // Nothing else changes.
    [TestFixture]
    public class TitleSettingsMigrationFixture : MigrationTest<title_settings>
    {
        private const int Pokemon = 76703;
        private const int Added = 12345;
        private const int Switched = 81797;
        private const int OnDefault = 78857;
        private const int Denied = 69691;
        private const int Tv = 2;
        private const int Sub = 2;

        [Test]
        public void choices_move_to_the_titles_and_only_admin_added_fixes_stay()
        {
            var at = DateTime.UtcNow;
            var db = WithDapperMigrationTestDb(c =>
            {
                c.Update.Table("SeriesFixes").Set(new { Enabled = false }).Where(new { TvdbId = Pokemon });
                c.Insert.IntoTable("SeriesFixes").Row(new
                {
                    TvdbId = Added, Series = "Added (2001)", ShortName = "added", MustContain = "[]", MustNotContain = "[\"Other\"]", Reason = "an admin's", Enabled = true, Shipped = false
                });
                c.Insert.IntoTable("Backends").Row(new { Name = "Dub", Implementation = "Sonarr", Enable = true, Added = at, Settings = "{\"animeLanguage\": \"dub\"}" });
                c.Insert.IntoTable("Backends").Row(new { Name = "Sub", Implementation = "Sonarr", Enable = true, Added = at, Settings = "{\"animeLanguage\": \"sub\"}" });
                c.Insert.IntoTable("Requests").Row(new
                {
                    OwnerUserId = 1, ContentType = Tv, Title = "Switched", TvdbId = Switched, BackendId = 1, Language = Sub, Status = 1, Requested = at, MonitorFutureSeasons = false, Seasons = "[1]"
                });
                c.Insert.IntoTable("Requests").Row(new
                {
                    OwnerUserId = 1, ContentType = Tv, Title = "Denied", TvdbId = Denied, BackendId = 1, Language = Sub, Status = 2, Requested = at, MonitorFutureSeasons = false, Seasons = "[1]"
                });
                c.Insert.IntoTable("Requests").Row(new
                {
                    OwnerUserId = 1, ContentType = Tv, Title = "On its default", TvdbId = OnDefault, BackendId = 2, Language = Sub, Status = 1, Requested = at, MonitorFutureSeasons = false, Seasons = "[1]"
                });
            });

            db.Query<int>("SELECT \"TvdbId\" FROM \"SeriesFixes\"").Should().Equal(Added);
            db.Query<string>("SELECT name FROM pragma_table_info('SeriesFixes')").Should().NotContain(new[] { "Enabled", "Shipped" });

            var choices = db.Query<(int ContentType, int ExternalId, bool? SeriesFix, int? Language)>(
                "SELECT \"ContentType\", \"ExternalId\", \"SeriesFix\", \"Language\" FROM \"TitleSettings\" ORDER BY \"ExternalId\"").ToList();
            choices.Should().Equal((Tv, Pokemon, false, null), (Tv, Switched, null, Sub));
        }
    }
}
