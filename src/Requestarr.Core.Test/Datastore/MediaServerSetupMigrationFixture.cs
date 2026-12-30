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

        [Test]
        public void a_share_made_on_the_server_itself_is_looked_at_again()
        {
            var db = WithDapperMigrationTestDb(c =>
            {
                c.Insert.IntoTable("MediaServerAccounts").Row(new { UserId = 1, Provider = 1, Username = "friend", ShareStatus = 3, RemoteShareId = "41", Added = DateTime.UtcNow, SharedLibraries = "[]", KeptLibraries = "[\n  \"1\"\n]" });
                c.Insert.IntoTable("MediaServerAccounts").Row(new { UserId = 2, Provider = 1, Username = "invited here", ShareStatus = 3, RemoteShareId = "42", Added = DateTime.UtcNow, SharedLibraries = "[]", KeptLibraries = "[]" });
                c.Insert.IntoTable("MediaServerAccounts").Row(new { UserId = 3, Provider = 1, Username = "owner", ShareStatus = 3, OwnerId = "9", Added = DateTime.UtcNow, SharedLibraries = "[]", KeptLibraries = "[]" });
            });

            db.Query<int>("SELECT \"ShareStatus\" FROM \"MediaServerAccounts\" ORDER BY \"Id\"").Should().Equal(2, 3, 3);
            db.Query<int>("SELECT COUNT(*) FROM \"MediaServerAccounts\" WHERE \"SetupFrom\" IS NOT NULL").Should().Equal(1);
        }
    }
}
