using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NzbDrone.Core.ThingiProvider;
using Requestarr.Core.Users;

namespace Requestarr.Core.Subtitles
{
    // What a subtitle holds: every spoken word, those and the sounds (for people who can't hear them), or only the parts
    // spoken in another language than the title's.
    public enum SubtitleKind
    {
        Full,
        Sdh,
        Forced
    }

    // A language as the subtitle app knows it: its two-letter code there and its English name.
    public record SubtitleLanguage(string Code, string Name, string LongCode = null);

    // The connection's own language and type, which a member's card starts on. Type: one of SubtitleTypes' keys.
    public record SubtitleDefaults(string Language, string Type);

    // Subtitles to get for a library title: its ID in its app, what else the title is known by (a show's TVDB ID, a movie's
    // IMDb ID, its name), the episodes (their IDs in the app; none for a movie), the language and each kind asked for.
    public record SubtitleOrder(ContentType Type, int TitleId, string ExternalId, string Title, IReadOnlyList<int> Episodes, string Language, IReadOnlyList<SubtitleKind> Kinds);

    // One kind's outcome: how many of the videos asked about got it.
    public record SubtitleResult(SubtitleKind Kind, int Found, int Asked);

    // What came of an order. Problem: something the admins should look at, in their words, or null.
    public record SubtitleOutcome(IReadOnlyList<SubtitleResult> Results, string Problem = null);

    // An app that gets subtitles (Bazarr), as a Servarr provider. A failure is a SubtitleException saying why in the
    // admins' words; a member never sees it.
    public interface ISubtitleApp : IProvider
    {
        SubtitleDefaults Defaults { get; }

        Task<IReadOnlyList<SubtitleLanguage>> LanguagesAsync();

        // Asks for each kind and waits until the app has looked for all of them.
        Task<SubtitleOutcome> FetchAsync(SubtitleOrder order);
    }

    // The subtitle app couldn't be asked, or can't do this title.
    public class SubtitleException : Exception
    {
        public SubtitleException(string message, Exception inner = null)
            : base(message, inner)
        {
        }
    }

    // The types a card offers and a connection starts on, by the key each is kept as: the three kinds, or all of them.
    public static class SubtitleTypes
    {
        public const string Full = "full";
        public const string Sdh = "sdh";
        public const string Forced = "forced";
        public const string All = "all";

        public static readonly IReadOnlyList<(string Key, string Name, IReadOnlyList<SubtitleKind> Kinds)> Choices = new (string, string, IReadOnlyList<SubtitleKind>)[]
        {
            (Full, SubtitleText.Name(SubtitleKind.Full), new[] { SubtitleKind.Full }),
            (Sdh, SubtitleText.Name(SubtitleKind.Sdh), new[] { SubtitleKind.Sdh }),
            (Forced, SubtitleText.Name(SubtitleKind.Forced), new[] { SubtitleKind.Forced }),
            (All, SubtitleText.AllTypes, new[] { SubtitleKind.Full, SubtitleKind.Sdh, SubtitleKind.Forced })
        };

        public static bool IsKnown(string key) => Choices.Any(c => c.Key == key);

        // Anything unknown reads as Full.
        public static string NameOf(string key) => Of(key).Name;

        public static IReadOnlyList<SubtitleKind> KindsOf(string key) => Of(key).Kinds;

        private static (string Key, string Name, IReadOnlyList<SubtitleKind> Kinds) Of(string key) => Choices.FirstOrDefault(c => c.Key == key, Choices[0]);
    }

    // The languages offered without searching for one, by Bazarr's codes and names, the most watched first.
    public static class SubtitleLanguages
    {
        public const string English = "en";

        public static readonly IReadOnlyList<SubtitleLanguage> Common = new SubtitleLanguage[]
        {
            new(English, "English"),
            new("es", "Spanish"),
            new("ea", "Spanish (Latino)"),
            new("fr", "French"),
            new("de", "German"),
            new("it", "Italian"),
            new("pt", "Portuguese"),
            new("pb", "Portuguese (Brazil)"),
            new("nl", "Dutch"),
            new("sv", "Swedish"),
            new("no", "Norwegian"),
            new("da", "Danish"),
            new("fi", "Finnish"),
            new("pl", "Polish"),
            new("ru", "Russian"),
            new("tr", "Turkish"),
            new("ar", "Arabic"),
            new("hi", "Hindi"),
            new("zh", "Chinese Simplified"),
            new("ja", "Japanese"),
            new("ko", "Korean")
        };

        // The languages someone may have typed: the one with that name or code, or that name before a "(…)", or else every one
        // whose name has it in it.
        public static IReadOnlyList<SubtitleLanguage> Matches(IReadOnlyList<SubtitleLanguage> languages, string typed)
        {
            var term = typed?.Trim() ?? string.Empty;

            if (term.Length == 0)
            {
                return Array.Empty<SubtitleLanguage>();
            }

            var exact = languages.FirstOrDefault(l => new[] { l.Name, l.Code, l.LongCode }.Contains(term, StringComparer.OrdinalIgnoreCase))
                ?? languages.FirstOrDefault(l => l.Name.StartsWith($"{term} (", StringComparison.OrdinalIgnoreCase));

            return exact != null ? new[] { exact } : languages.Where(l => l.Name.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
        }
    }
}
