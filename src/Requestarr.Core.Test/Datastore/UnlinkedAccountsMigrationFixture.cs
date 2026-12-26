using System;
using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Datastore
{
    // Every link there was stays with its member, and an account can now be nobody's.
    [TestFixture]
    public class UnlinkedAccountsMigrationFixture : MigrationTest<unlinked_accounts>
    {
        [Test]
        public void links_stay_as_they_were_and_two_accounts_can_be_nobodys()
        {
            var at = DateTime.UtcNow;
            var db = WithDapperMigrationTestDb(c =>
                c.Insert.IntoTable("MediaServerAccounts").Row(new { UserId = 7, Provider = 1, Username = "friend", ShareStatus = 3, Added = at, RemoteShareId = "41", SharedWith = "friend", SharedLibraries = "[\"1\"]", KeptLibraries = "[\"1\"]" }));

            db.Execute("INSERT INTO \"MediaServerAccounts\" (\"UserId\", \"Provider\", \"Username\", \"ShareStatus\", \"Added\") VALUES (NULL, 1, 'one', 0, @at), (NULL, 1, 'two', 0, @at)", new { at });

            db.Query<(int? UserId, string Username, string RemoteShareId, string KeptLibraries)>("SELECT \"UserId\", \"Username\", \"RemoteShareId\", \"KeptLibraries\" FROM \"MediaServerAccounts\" ORDER BY \"Id\"")
                .Should().Equal((7, "friend", "41", "[\"1\"]"), (null, "one", null, null), (null, "two", null, null));
        }

        [Test]
        public void a_member_still_has_one_account_on_a_server()
        {
            var at = DateTime.UtcNow;
            var db = WithDapperMigrationTestDb(c => c.Insert.IntoTable("MediaServerAccounts").Row(new { UserId = 7, Provider = 1, Username = "friend", ShareStatus = 0, Added = at }));

            db.Invoking(d => d.Execute("INSERT INTO \"MediaServerAccounts\" (\"UserId\", \"Provider\", \"Username\", \"ShareStatus\", \"Added\") VALUES (7, 1, 'second', 0, @at)", new { at }))
                .Should().Throw<Exception>().WithMessage("*UNIQUE*");
        }
    }
}
