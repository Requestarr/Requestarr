using Requestarr.Core.Requests;

namespace Requestarr.Core.Lookalikes
{
    // What the admins read when a title's file is another one's.
    public static class LookalikeText
    {
        public static string Caught(string asked, NamedTitle arrived) => $"{asked} arrived as {Named(arrived)}. Removed, and searching again.";

        // The app couldn't be asked to search.
        public static string CaughtOnly(string asked, NamedTitle arrived) => $"{asked} arrived as {Named(arrived)}. Removed, but the search failed.";

        public static string CheckIt(NamedTitle title) => $"Check {Named(title)}: the file may be another title.";

        private static string Named(NamedTitle title)
        {
            var year = Titles.WithYear(title.Title, title.Year)[title.Title.Length..];

            return $"**{title.Title}**{year}";
        }
    }
}
