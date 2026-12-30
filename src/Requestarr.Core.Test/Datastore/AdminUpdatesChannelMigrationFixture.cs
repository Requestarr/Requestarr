using System.Collections.Generic;
using System.Linq;
using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Datastore
{
    // A server from before the updates channel: the next start makes it, and moves the version cards there.
    [TestFixture]
    public class AdminUpdatesChannelMigrationFixture : MigrationTest<admin_updates_channel>
    {
        [Test]
        public void a_server_keeps_its_channels_and_has_its_cards_still_to_move()
        {
            var db = WithDapperMigrationTestDb(c =>
                c.Insert.IntoTable("DiscordGuildConfigs").Row(new { GuildId = "1", AdminChannelId = "2", AdminFeedChannelId = "3", RequestCategoryIds = "[]" }));

            var config = (IDictionary<string, object>)db.Query("SELECT * FROM \"DiscordGuildConfigs\"").Single();

            config["AdminChannelId"].Should().Be("2");
            config["AdminFeedChannelId"].Should().Be("3");
            config["AdminUpdatesChannelId"].Should().BeNull();
            config["AdminCardsMoved"].Should().Be(0L);
        }
    }
}
