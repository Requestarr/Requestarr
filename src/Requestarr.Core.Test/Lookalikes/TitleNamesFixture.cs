using System.Text.RegularExpressions;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Lookalikes;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Lookalikes
{
    // Which titles can be mistaken for each other, and which of them a release's name means.
    [TestFixture]
    public class TitleNamesFixture
    {
        private static readonly NamedTitle Runner = new("Runner", 2026);
        private static readonly NamedTitle TheRunner = new("The Runner", 2026) { IsInLibrary = true };

        [TestCase("Runner", "The Runner", true)]
        [TestCase("Quiet Place", "A Quiet Place", true)]
        [TestCase("Fast & Furious", "Fast and Furious", true)]
        [TestCase("Dark Matter", "Dark Matter (2024)", true)]
        [TestCase("Pokémon", "Pokemon", true)]
        [TestCase("Runner", "Runner Runner", false)]
        [TestCase("The The", "The", false, Description = "a name of small words only keeps them")]
        [TestCase("Dune", "Dune: Part Two", false)]
        public void titles_that_differ_only_by_small_words_can_be_mistaken(string title, string other, bool expected) =>
            (TitleNames.Key(title) == TitleNames.Key(other)).Should().Be(expected);

        [TestCase("The Runner", "runner")]
        [TestCase("Runner", "runner")]
        [TestCase("Dark Matter (2024)", "dark matter")]
        [TestCase("A", "a")]
        public void a_lookup_leaves_out_the_article_and_the_year(string title, string expected) =>
            TitleNames.SearchTerm(title).Should().Be(expected);

        [TestCase("Runner.2026.1080p.WEB-DL.H264-GRP", NameVerdict.Own)]
        [TestCase("The.Runner.2026.1080p.WEB-DL.H264-GRP", NameVerdict.Other)]
        [TestCase("[GRP] The Runner (2026) [1080p]", NameVerdict.Other)]
        [TestCase("Runner, The (2026) 1080p", NameVerdict.Other)]
        [TestCase("Coureur.2026.1080p.WEB-DL.H264-GRP", NameVerdict.Own, Description = "a name neither has says nothing")]
        [TestCase("The.Runner.2015.1080p.WEB-DL.H264-GRP", NameVerdict.Own, Description = "another year is neither's")]
        [TestCase(null, NameVerdict.Own)]
        public void a_release_is_judged_by_the_name_it_carries(string release, NameVerdict expected)
        {
            TitleNames.Judge(release, Runner, new[] { TheRunner }, out var meant).Should().Be(expected);

            meant.Should().Be(expected == NameVerdict.Own ? null : TheRunner);
        }

        [Test]
        public void a_name_both_titles_have_cannot_be_told()
        {
            var alsoCalledTheRunner = Runner with { OtherTitles = new[] { "The Runner" } };

            TitleNames.Judge("The.Runner.2026.1080p.WEB-DL-GRP", alsoCalledTheRunner, new[] { TheRunner }, out _).Should().Be(NameVerdict.Unsure);
        }

        // A later part is often written with only its number, which its own name has in words.
        [TestCase("Back.to.the.Future.2.1989.1080p.BluRay-GRP", NameVerdict.Own)]
        [TestCase("Back.to.the.Future.Part.II.1989.1080p.BluRay-GRP", NameVerdict.Own)]
        [TestCase("Back.to.the.Future.2.1080p.BluRay-GRP", NameVerdict.Unsure)]
        [TestCase("Back.to.the.Future.1985.1080p.BluRay-GRP", NameVerdict.Other)]
        [TestCase("Back.to.the.Future.1080p.BluRay-GRP", NameVerdict.Other)]
        public void a_later_part_is_never_taken_for_the_first(string release, NameVerdict expected) =>
            TitleNames.Judge(release, new NamedTitle("Back to the Future Part II", 1989), new[] { new NamedTitle("Back to the Future", 1985) { IsInLibrary = true } }, out _).Should().Be(expected);

        [TestCase("Kingdom.S01E01.1080p.WEB-GRP", NameVerdict.Own)]
        [TestCase("Kingdom.2025.S01E01.1080p.WEB-GRP", NameVerdict.Own)]
        [TestCase("The.Kingdom.S01E01.1080p.WEB-GRP", NameVerdict.Other)]
        [TestCase("The.Kingdom.2025.S01.1080p.WEB-GRP", NameVerdict.Other)]
        public void a_shows_release_is_judged_with_or_without_its_year(string release, NameVerdict expected) =>
            TitleNames.Judge(release, new NamedTitle("Kingdom (2025)", 2025), new[] { new NamedTitle("The Kingdom (2025)", 2025) { IsInLibrary = true } }, out _).Should().Be(expected);

        [Test]
        public void the_same_name_in_another_year_is_told_by_the_year()
        {
            var older = new NamedTitle("Dune", 1984);
            var newer = new NamedTitle("Dune", 2021);

            TitleNames.Judge("Dune.1984.1080p.BluRay-GRP", newer, new[] { older }, out _).Should().Be(NameVerdict.Other);
            TitleNames.Judge("Dune.2021.1080p.BluRay-GRP", newer, new[] { older }, out _).Should().Be(NameVerdict.Own);
        }

        // One that isn't in the library may have nothing to do with the file.
        [TestCase("The.Runner.2026.1080p.WEB-DL-GRP", NameVerdict.Other)]
        [TestCase("The.Runner.2027.1080p.WEB-DL-GRP", NameVerdict.Unsure)]
        [TestCase("The.Runner.S01E01.1080p.WEB-DL-GRP", NameVerdict.Unsure)]
        public void only_the_year_settles_it_for_a_title_that_is_not_there(string release, NameVerdict expected) =>
            TitleNames.Judge(release, Runner, new[] { new NamedTitle("The Runner", 2026) }, out _).Should().Be(expected);

        [Test]
        public void the_day_an_episode_aired_is_not_the_shows_year()
        {
            var daily = new NamedTitle("Tonight", 2010);
            var other = new NamedTitle("Tonight (2025)", 2025) { IsInLibrary = true };

            TitleNames.Judge("Tonight.2026.03.01.1080p.WEB-GRP", daily, new[] { other }, out _).Should().Be(NameVerdict.Own);
            Refuses(TitleNames.TermFor(ContentType.Tv, other, daily), "Tonight.2025.03.01.1080p.WEB-GRP").Should().BeFalse();
            Refuses(TitleNames.TermFor(ContentType.Tv, other, daily), "Tonight.2025.S01E01.1080p.WEB-GRP").Should().BeTrue();
        }

        [TestCase("The.Runner.2026.1080p.WEB-DL-GRP", true)]
        [TestCase("[GRP] The Runner (2026)", true)]
        [TestCase("Runner.2026.1080p.WEB-DL-GRP", false)]
        [TestCase("The.Runner.2015.1080p.WEB-DL-GRP", false)]
        [TestCase("Meet.The.Runner.2026.1080p.WEB-DL-GRP", false)]
        public void a_movies_term_refuses_only_the_other_titles_releases(string release, bool expected) =>
            Refuses(TitleNames.TermFor(ContentType.Movie, TheRunner, Runner), release).Should().Be(expected);

        [TestCase("The.Kingdom.S01E01.1080p-GRP", true)]
        [TestCase("The.Kingdom.2025.S01E01.1080p-GRP", true)]
        [TestCase("The.Kingdom.Of.Dogs.S01E01.1080p-GRP", false)]
        [TestCase("Kingdom.S01E01.1080p-GRP", false)]
        public void a_shows_term_refuses_the_other_shows_releases(string release, bool expected) =>
            Refuses(TitleNames.TermFor(ContentType.Tv, new NamedTitle("The Kingdom", 2025), new NamedTitle("Kingdom", 2025)), release).Should().Be(expected);

        [Test]
        public void one_name_has_a_term_only_with_different_years()
        {
            TitleNames.TermFor(ContentType.Movie, new NamedTitle("Runner", 2026), Runner).Should().BeNull();
            Refuses(TitleNames.TermFor(ContentType.Movie, new NamedTitle("Runner", 2025), Runner), "Runner.2025.1080p-GRP").Should().BeTrue();
        }

        // As Radarr and Sonarr read a term between slashes: a pattern, and its options.
        private static bool Refuses(string term, string release)
        {
            term.Should().StartWith("/").And.EndWith("/i");

            return Regex.IsMatch(release, term[1..^2], RegexOptions.IgnoreCase);
        }

        // A file no app knows, found under a title.
        [TestCase("Harry.Potter.2026.S01E01.1080p-GRP.mkv", "Harry Potter at Home", 2020, "harry potter", 2026)]
        [TestCase("Harry.Potter.S01E01.1080p-GRP.mkv", "Harry Potter at Home", 2020, "harry potter", null)]
        [TestCase("Harry.Potter.at.Home.S01E01.1080p-GRP.mkv", "Harry Potter", 2026, "harry potter at home", null)]
        [TestCase("Dune.2021.1080p.BluRay-GRP.mkv", "Dune", 1984, "dune", 2021)]
        [TestCase("Dune.1984.2160p.BluRay-GRP.mkv", "Dune", 1984, null, null)]
        [TestCase("The.Office.S01E01.720p-GRP.mkv", "The Office (US)", 2005, null, null)]
        [TestCase("The.Office.2001.S01E01.720p-GRP.mkv", "The Office (US)", 2005, "the office", 2001)]
        [TestCase("Money.Heist.S01E01.1080p-GRP.mkv", "La Casa de Papel", 2017, null, null)]
        [TestCase("e1.mkv", "Harry Potter at Home", 2020, null, null)]
        public void a_files_name_can_say_it_is_another_title(string file, string title, int year, string other, int? otherYear)
        {
            TitleNames.OtherIn(file, title, year, new[] { title }, out var said).Should().Be(other);
            (other == null ? null : said).Should().Be(otherYear);
        }

        // Unless it's a name the title goes by too, and no other year says otherwise.
        [TestCase("CSI.S01E01.1080p-GRP.mkv", null)]
        [TestCase("CSI.2021.S01E01.1080p-GRP.mkv", "csi")]
        public void a_title_can_be_named_by_its_other_name(string file, string other) =>
            TitleNames.OtherIn(file, "CSI: Crime Scene Investigation", 2000, new[] { "CSI: Crime Scene Investigation", "CSI" }, out _).Should().Be(other);
    }
}
