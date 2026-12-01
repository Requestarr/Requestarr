using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Discord;

namespace Requestarr.Core.Test.Discord
{
    // A new users group's name: from the owner's list, a group picked by weight (Deep cuts 50, Next tier 35, Easy mode 15),
    // then a name within it; never one the server has; a group with none left shares its turn by the others' weights.
    [TestFixture]
    public class CategoryNamesFixture
    {
        private const int Picks = 20000;

        // Each group's share of many picks lands within this of its weight.
        private const double Tolerance = 0.02;

        private static IEnumerable<string> AllNames => CategoryNames.Groups.SelectMany(g => g.Names);

        [Test]
        public void the_owners_list_is_built_in_as_given()
        {
            CategoryNames.Groups.Select(g => (g.Name, g.Weight, g.Names.Count)).Should().Equal(("Deep cuts", 50, 25), ("Next tier", 35, 25), ("Easy mode", 15, 25));
            AllNames.Should().OnlyHaveUniqueItems().And.HaveCount(75).And.Contain(new[] { "Rocinante", "Helm's Deep", "Rivendell", "Barad-dur" });
        }

        [Test]
        public void groups_are_picked_by_their_weights()
        {
            var shares = Shares(Array.Empty<string>());

            shares["Deep cuts"].Should().BeApproximately(0.50, Tolerance);
            shares["Next tier"].Should().BeApproximately(0.35, Tolerance);
            shares["Easy mode"].Should().BeApproximately(0.15, Tolerance);
        }

        [Test]
        public void a_group_with_no_names_left_shares_its_turn_by_the_others_weights()
        {
            var shares = Shares(CategoryNames.Groups[0].Names);

            shares.Should().NotContainKey("Deep cuts");
            shares["Next tier"].Should().BeApproximately(35.0 / 50, Tolerance);
            shares["Easy mode"].Should().BeApproximately(15.0 / 50, Tolerance);
        }

        [Test]
        public void names_are_never_repeated_until_none_are_left()
        {
            var random = new Random(7);
            var taken = new List<string>();

            for (var i = 0; i < 75; i++)
            {
                taken.Add(CategoryNames.Pick(taken, random));
            }

            taken.Should().OnlyHaveUniqueItems().And.BeEquivalentTo(AllNames);
            CategoryNames.Pick(taken, random).Should().BeNull();
        }

        [Test]
        public void a_name_the_server_has_counts_as_taken_whatever_its_case()
        {
            var taken = AllNames.Where(n => n != "Rivendell").Select(n => n.ToUpperInvariant()).ToList();

            CategoryNames.Pick(taken, new Random(1)).Should().Be("Rivendell");
        }

        private static Dictionary<string, double> Shares(IReadOnlyCollection<string> taken)
        {
            var random = new Random(42);
            var groupOf = CategoryNames.Groups.SelectMany(g => g.Names.Select(n => (n, g.Name))).ToDictionary(x => x.n, x => x.Name);

            return Enumerable.Range(0, Picks)
                .Select(_ => groupOf[CategoryNames.Pick(taken, random)])
                .GroupBy(g => g)
                .ToDictionary(g => g.Key, g => (double)g.Count() / Picks);
        }
    }
}
