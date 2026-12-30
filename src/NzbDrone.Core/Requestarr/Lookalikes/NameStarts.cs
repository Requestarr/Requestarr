using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Backends;

namespace Requestarr.Core.Lookalikes
{
    // A library's titles by the words their names start with, so the ones that go on after another's ("Harry Potter at Home"
    // after "Harry Potter") are found without comparing each with all. One word more is a country or a place, which releases
    // leave out: "The Office (US)" is still named "The Office".
    public class NameStarts
    {
        private const int WordsMore = 2;

        private readonly ILookup<string, LibraryTitle> _whole;
        private readonly ILookup<string, LibraryTitle> _starts;

        public NameStarts(IEnumerable<LibraryTitle> library)
        {
            var titles = library.Select(t => (Title: t, Words: WordsOf(t.Title))).Where(t => t.Words.Count > 0).ToList();
            _whole = titles.ToLookup(t => string.Join(' ', t.Words), t => t.Title);
            _starts = titles.SelectMany(t => Starts(t.Words).Select(start => (Start: start, t.Title))).ToLookup(s => s.Start, s => s.Title);
        }

        // The titles whose name starts this one's, and those whose name this one starts.
        public IEnumerable<LibraryTitle> Near(string title)
        {
            var words = WordsOf(title);

            return Starts(words).SelectMany(start => _whole[start]).Concat(_starts[string.Join(' ', words)]);
        }

        private static IEnumerable<string> Starts(IReadOnlyList<string> words) =>
            Enumerable.Range(1, words.Count).TakeWhile(count => count <= words.Count - WordsMore).Select(count => string.Join(' ', words.Take(count)));

        private static List<string> WordsOf(string title) => TitleNames.Words(TitleNames.WithoutYear(title));
    }
}
