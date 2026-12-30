using System;
using System.Collections.Generic;
using System.Linq;
using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Datastore
{
    // Whoever has access keeps their download setting, which only the server holds: the upgrade marks nobody to be changed.
    [TestFixture]
    public class MediaServerDownloadsMigrationFixture : MigrationTest<media_server_downloads>
    {
        [Test]
        public void nobodys_account_changes_with_the_upgrade()
        {
            var db = WithDapperMigrationTestDb(c =>
                c.Insert.IntoTable("MediaServerAccounts").Row(new { UserId = 1, Provider = 1, Username = "friend", ShareStatus = 3, RemoteShareId = "41", SharedWith = "friend", Added = DateTime.UtcNow, SharedLibraries = "[]", KeptLibraries = "[]" }));

            var account = (IDictionary<string, object>)db.Query("SELECT * FROM \"MediaServerAccounts\"").Single();

            account["Downloads"].Should().BeNull();
            account["RemoteShareId"].Should().Be("41");
            account["ShareStatus"].Should().Be(3L);
        }
    }
}
