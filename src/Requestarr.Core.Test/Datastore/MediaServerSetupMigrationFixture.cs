using System;
using System.Linq;
using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Datastore
{
    // Invites already sent count from the upgrade, so nobody who accepted theirs before it is sent the setup steps.
    [TestFixture]
    public class MediaServerSetupMigrationFixture : MigrationTest<media_server_setup>
    {
        [Test]
        public void only_invites_already_sent_count_from_the_upgrade()
        {
            var db = WithDapperMigrationTestDb(c =>
            {
                c.Insert.IntoTable("MediaServerAccounts").Row(new { UserId = 1, Provider = 1, Username = "invited", ShareStatus = 2, Added = DateTime.UtcNow, SharedLibraries = "[]", KeptLibraries = "[]" });
                c.Insert.IntoTable("MediaServerAccounts").Row(new { UserId = 2, Provider = 1, Username = "active", ShareStatus = 3, Added = DateTime.UtcNow, SharedLibraries = "[]", KeptLibraries = "[]" });
            });

            var from = db.Query<DateTime?>("SELECT \"SetupFrom\" FROM \"MediaServerAccounts\" ORDER BY \"Id\"").ToList();

            from[0].Value.ToUniversalTime().Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(5));
            from[1].Should().BeNull();
        }
    }
}
