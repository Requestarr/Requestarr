using System;
using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Datastore
{
    // Shares Requestarr took over before (marked active) keep the libraries they hold as the friend's own; shares
    // Requestarr made keep none.
    [TestFixture]
    public class KeptLibrariesMigrationFixture : MigrationTest<kept_libraries>
    {
        [Test]
        public void shares_taken_over_before_keep_what_they_hold_now()
        {
            var at = DateTime.UtcNow;
            var db = WithDapperMigrationTestDb(c =>
            {
                c.Insert.IntoTable("MediaServerAccounts").Row(new { UserId = 1, Provider = 1, Username = "friend", ShareStatus = 3, Added = at, RemoteShareId = "41", SharedWith = "friend", SharedLibraries = "[\"1\",\"2\"]" });
                c.Insert.IntoTable("MediaServerAccounts").Row(new { UserId = 2, Provider = 1, Username = "invited", ShareStatus = 2, Added = at, RemoteShareId = "42", SharedWith = "invited", SharedLibraries = "[\"1\"]" });
            });

            db.Query<(string Username, string KeptLibraries)>("SELECT \"Username\", \"KeptLibraries\" FROM \"MediaServerAccounts\" ORDER BY \"Id\"")
                .Should().Equal(("friend", "[\"1\",\"2\"]"), ("invited", null));
        }
    }
}
