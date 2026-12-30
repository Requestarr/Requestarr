using System.Collections.Generic;
using System.Linq;

namespace Requestarr.Core.Discord.Help
{
    // Help is a guide with an index: pages that lead to pages (HelpIndex), down to the guide for one task (HelpGuide).
    // Built afresh for whoever is reading, so it holds only what they can use now. Hint: the line under its name in a list.
    public abstract record HelpPage(string Key, string Name, string Hint);

    public record HelpIndex(string Key, string Name, string Hint, IReadOnlyList<HelpPage> Pages) : HelpPage(Key, Name, Hint)
    {
        // Null, so left out itself, when the reader can use none of its pages.
        public static HelpIndex Of(string key, string name, string hint, params HelpPage[] pages)
        {
            var usable = HelpLines.Of(pages);

            return usable.Count == 0 ? null : new HelpIndex(key, name, hint, usable);
        }
    }

    // One task on one card. A part with nothing in it isn't shown.
    public record HelpGuide(string Key, string Name, string Hint) : HelpPage(Key, Name, Hint)
    {
        public string Title { get; init; }
        public IReadOnlyList<string> Steps { get; init; } = HelpLines.Of<string>();
        public IReadOnlyList<string> Next { get; init; } = HelpLines.Of<string>();
        public IReadOnlyList<string> GoodToKnow { get; init; } = HelpLines.Of<string>();

        // Instead of steps: a list of what things mean.
        public IReadOnlyList<HelpMeaning> Meanings { get; init; } = HelpLines.Of<HelpMeaning>();
    }

    public record HelpMeaning(string Name, string Text);

    // A page that is another help altogether: opening it opens that one's first page.
    public record HelpLink(string Key, string Name, string Hint, HelpBook Book) : HelpPage(Key, Name, Hint);

    // A row of the first page. Path: the page its Open button goes to ("fix/replace").
    public record HelpEntry(string Name, string Hint, string Path);

    // One help: its first page, and the topics of its index.
    public record HelpBook(HelpTree Tree, string Title, string Intro, IReadOnlyList<HelpEntry> Entries, IReadOnlyList<HelpPage> Topics)
    {
        // The Movie Database's notice and logo are at the bottom of the first page while its key is set.
        public bool CreditsTmdb { get; init; }

        // The help this one was opened from: Back on the first page returns to its index.
        public HelpTree? OpenedFrom { get; init; }
    }

    public static class HelpLines
    {
        // What's given, without what's null: a line or page that isn't for this reader.
        public static IReadOnlyList<T> Of<T>(params T[] lines)
            where T : class
            => lines.Where(l => l != null).ToList();

        // A line or page only for some readers: null, so left out of its list, for the others.
        public static T When<T>(this T line, bool isForReader)
            where T : class
            => isForReader ? line : null;
    }
}
