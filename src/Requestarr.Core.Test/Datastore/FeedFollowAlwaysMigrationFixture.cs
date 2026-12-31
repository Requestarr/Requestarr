using System.Collections.Generic;
using System.Linq;
using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Datastore
{
    // A server that updates keeps its cards and followers; the cards in the feed are drawn again.
    [TestFixture]
    public class FeedFollowAlwaysMigrationFixture : MigrationTest<feed_follow_always>
    {
        [Test]
        public void cards_in_the_feed_are_due_and_nothing_else_changes()
        {
            var db = WithDapperMigrationTestDb(c =>
            {
                c.Insert.IntoTable("Requests").Row(Request("One", "11"));
                c.Insert.IntoTable("Requests").Row(Request("Two", null));
                c.Insert.IntoTable("RequestSubscribers").Row(new { RequestId = 1, UserId = 7, Added = "2026-12-01 00:00:00", FromFeed = true });
            });

            var requests = db.Query("SELECT * FROM \"Requests\" ORDER BY \"Id\"").Cast<IDictionary<string, object>>().ToList();
            requests.Select(r => ((string)r["Title"], (string)r["FeedMessageId"], (long)r["FeedCardDue"])).Should().Equal(("One", "11", 1L), ("Two", null, 0L));
            requests.Select(r => r["EpisodesSeen"]).Should().OnlyContain(e => e == null);
            requests[0].Keys.Should().NotContain("MoreToCome");
            db.Query<(int, int, bool)>("SELECT \"RequestId\", \"UserId\", \"FromFeed\" FROM \"RequestSubscribers\"").Should().Equal((1, 7, true));
        }

        [Test]
        public void a_requests_columns_keep_their_defaults()
        {
            var db = WithDapperMigrationTestDb();

            db.Execute("INSERT INTO \"Requests\" (\"OwnerUserId\", \"ContentType\", \"Title\", \"Status\", \"Requested\") VALUES (1, 0, 'One', 3, '2026-12-01 00:00:00')");

            db.Query<(bool, bool, int)>("SELECT \"Imported\", \"FeedCardDue\", \"PartsTotal\" FROM \"Requests\"").Should().Equal((false, false, 0));
        }

        private static object Request(string title, string card) => new
        {
            OwnerUserId = 1, Title = title, Year = 2021, ContentType = 0, Status = 3, Requested = "2026-12-01 00:00:00", FeedMessageId = card, MoreToCome = true
        };
    }
}
