using System.Collections.Generic;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Portal;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.Portal
{
    [TestFixture]
    public class ServerUserMatchingFixture : TestBase
    {
        private static readonly IReadOnlyList<(int Id, IReadOnlyList<string> Names)> Members = new List<(int, IReadOnlyList<string>)>
        {
            (1, new[] { "Chad Radcliffe", "oneradchad" }),
            (2, new[] { "Zoë", "zoe_k" }),
            (3, new[] { "Bob", "bob" })
        };

        [TestCase("OneRadChad", "", 1, ServerUserMatch.Same)]
        [TestCase("", "one.rad.chad@example.com", 1, ServerUserMatch.Same)]
        [TestCase("oneradchad2", "", 1, ServerUserMatch.Close)]
        [TestCase("onerdchad", "", 1, ServerUserMatch.Close)]
        [TestCase("zoe", "", 2, ServerUserMatch.Same)]
        [TestCase("zoek", "", 2, ServerUserMatch.Same)]
        [TestCase("bob", "", 3, ServerUserMatch.Same)]
        public void a_user_is_suggested_the_member_whose_name_matches(string username, string email, int member, ServerUserMatch match)
        {
            ServerUserMatching.Suggest(new[] { new MediaServerShare("s", username, email) }, Members)
                .Should().ContainKey("s").WhoseValue.Should().Be((member, match));
        }

        [TestCase("bobby")]
        [TestCase("someone-else")]
        [TestCase("rob")]
        public void a_user_nobody_matches_is_suggested_nobody(string username)
        {
            ServerUserMatching.Suggest(new[] { new MediaServerShare("s", username, "") }, Members).Should().BeEmpty();
        }

        [Test]
        public void each_member_is_suggested_once_for_the_closest_user()
        {
            var users = new[] { new MediaServerShare("near", "oneradchad1", ""), new MediaServerShare("same", "oneradchad", "") };

            ServerUserMatching.Suggest(users, Members).Should().BeEquivalentTo(new Dictionary<string, (int, ServerUserMatch)> { ["same"] = (1, ServerUserMatch.Same) });
        }
    }
}
