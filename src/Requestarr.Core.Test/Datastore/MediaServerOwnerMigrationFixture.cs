using System;
using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Datastore
{
    // Every link and request there was stays as it is, and none is taken for the owner's.
    [TestFixture]
    public class MediaServerOwnerMigrationFixture : MigrationTest<media_server_owner>
    {
        [Test]
        public void links_and_requests_stay_as_they_were()
        {
            var at = DateTime.UtcNow;
            var db = WithDapperMigrationTestDb(c =>
            {
                c.Insert.IntoTable("MediaServerAccounts").Row(new { UserId = 7, Provider = 1, Username = "friend", ShareStatus = 3, Added = at, RemoteShareId = "41", SharedWith = "friend", SharedLibraries = "[\"1\"]", KeptLibraries = "[\"1\"]" });
                c.Insert.IntoTable("MediaServerAccessRequests").Row(new { UserId = 7, Provider = 1, Username = "friend", Status = 0, Requested = at });
            });

            db.QuerySingle<(string Username, string RemoteShareId, string SharedWith, string KeptLibraries, string OwnerId)>("SELECT \"Username\", \"RemoteShareId\", \"SharedWith\", \"KeptLibraries\", \"OwnerId\" FROM \"MediaServerAccounts\"")
                .Should().Be(("friend", "41", "friend", "[\"1\"]", null));
            db.QuerySingle<(string Username, bool OwnsServer)>("SELECT \"Username\", \"OwnsServer\" FROM \"MediaServerAccessRequests\"").Should().Be(("friend", false));
        }
    }
}
