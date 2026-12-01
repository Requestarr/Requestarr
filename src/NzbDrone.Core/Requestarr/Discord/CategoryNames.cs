using System;
using System.Collections.Generic;
using System.Linq;

namespace Requestarr.Core.Discord
{
    // The names a users group after the first takes ("Requestarr Users · Rivendell"): the owner's list of places and terms
    // from fantasy and science fiction, in three groups. A group is picked by its weight, so the rarer names come up more
    // often than the familiar ones, then a name at random within it. A name the server already has is never picked; a
    // group with none left shares its turn among the others, by their weights.
    public static class CategoryNames
    {
        public record NameGroup(string Name, int Weight, IReadOnlyList<string> Names);

        public static readonly IReadOnlyList<NameGroup> Groups = new[]
        {
            new NameGroup("Deep cuts", 50, new[]
            {
                "Rocinante", "Bebop", "Axiom", "Yamato", "Caladan", "Giedi Prime", "Trantor", "Terminus", "Magrathea", "Skaro",
                "Bajor", "Milliways", "Cair Paravel", "Numenor", "Valinor", "Erebor", "Mirkwood", "Lothlorien", "Braavos", "Valyria",
                "Harrenhal", "Ankh-Morpork", "Kaer Morhen", "Weirwood", "Barad-dur"
            }),
            new NameGroup("Next tier", 35, new[]
            {
                "Serenity", "Galactica", "Nostromo", "Voyager", "Normandy", "Red Dwarf", "Hoth", "Endor", "Dagobah", "Naboo",
                "Coruscant", "Gallifrey", "Arrakis", "Gondor", "Rohan", "Moria", "Isengard", "Hogsmeade", "Azkaban", "The Wall",
                "Hyrule", "Cloud City", "Helm's Deep", "Orthanc", "Mandrake"
            }),
            new NameGroup("Easy mode", 15, new[]
            {
                "Enterprise", "Millennium Falcon", "Death Star", "TARDIS", "Tatooine", "Hogwarts", "Narnia", "Camelot", "Atlantis", "Gotham",
                "Metropolis", "Krypton", "Neverland", "Wonderland", "Emerald City", "Olympus", "Valhalla", "Asgard", "Wakanda", "Mordor",
                "The Shire", "Rivendell", "Winterfell", "Vulcan", "Pandora"
            })
        };

        // A name none of taken has; null once every name is in use.
        public static string Pick(IReadOnlyCollection<string> taken, Random random)
        {
            var open = Groups
                .Select(g => (g.Weight, Names: g.Names.Where(n => !taken.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList()))
                .Where(g => g.Names.Count > 0)
                .ToList();

            if (open.Count == 0)
            {
                return null;
            }

            var roll = random.Next(open.Sum(g => g.Weight));
            var group = open[0];

            foreach (var candidate in open)
            {
                group = candidate;

                if (roll < candidate.Weight)
                {
                    break;
                }

                roll -= candidate.Weight;
            }

            return group.Names[random.Next(group.Names.Count)];
        }
    }
}
