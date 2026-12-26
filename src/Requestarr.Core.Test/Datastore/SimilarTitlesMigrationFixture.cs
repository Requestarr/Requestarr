using System;
using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Datastore
{
    // Titles with lookalikes start with nothing looked at, one row for each title in an app.
    [TestFixture]
    public class SimilarTitlesMigrationFixture : MigrationTest<similar_titles>
    {
        [Test]
        public void a_title_is_watched_once_for_each_app()
        {
            var db = WithDapperMigrationTestDb();
            db.Execute("INSERT INTO \"TitleWatches\" (\"ContentType\", \"BackendId\", \"ItemId\") VALUES (1, 1, 7), (1, 2, 7)");

            db.QuerySingle<string>("SELECT \"KnownFiles\" FROM \"TitleWatches\" WHERE \"BackendId\" = 1").Should().Be("[]");
            var again = () => db.Execute("INSERT INTO \"TitleWatches\" (\"ContentType\", \"BackendId\", \"ItemId\") VALUES (1, 1, 7)");
            again.Should().Throw<Exception>();
            db.QuerySingle<int>("SELECT COUNT(*) FROM \"MatchChecks\"").Should().Be(0);
        }
    }
}
