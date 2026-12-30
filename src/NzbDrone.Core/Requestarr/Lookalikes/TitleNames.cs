using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Requestarr.Core.Users;

namespace Requestarr.Core.Lookalikes
{
    // A title as it can be mistaken for another: its name, year, and the other names its app knows it by.
    public record NamedTitle(string Title, int? Year, IReadOnlyList<string> OtherTitles = null)
    {
        // It's in the same library as the one it's mistaken for.
        public bool IsInLibrary { get; init; }
    }

    // Whose name a release carries, of a title and the ones like it.
    public enum NameVerdict
    {
        // It names neither, or this one best.
        Own,

        // Plainly another one's (by its name and year, or it's in the library too), and not this one's by any of its names.
        Other,

        // It fits both, or another one that may have nothing to do with it.
        Unsure
    }

    // Titles that differ only by a leading or joining word ("The", "A", "and"), and release names read for which of them
    // they mean. Release names write a title's words with dots, spaces or underscores, then its year or episode.
    public static class TitleNames
    {
        // How well a name fits: by its words and year, by its words alone, or by its words with a year next to its own.
        private const int Exact = 3;
        private const int WordsOnly = 2;
        private const int Loose = 1;
        private const int NotIt = 0;

        // Between a title's words, and what a release group may put before them.
        private const string Gap = @"[\W_]+";
        private const string Lead = @"^(?:\[[^\]]*\][\W_]*)?";

        // After a year: the month and day an episode aired, so the year is its own and not its show's.
        private const string AirDay = @"[\W_]+[01]\d[\W_]+[0-3]\d(?!\d)";

        private static readonly HashSet<string> Articles = new(StringComparer.Ordinal) { "the", "a", "an" };
        private static readonly HashSet<string> SmallWords = new(StringComparer.Ordinal) { "the", "a", "an", "and", "or", "of" };

        private static readonly Regex Word = new(@"[\p{L}\p{N}]+", RegexOptions.Compiled);
        private static readonly Regex EndingYear = new(@"\s*\((?<year>(?:19|20)\d\d)\)\s*$", RegexOptions.Compiled);
        private static readonly Regex GroupLead = new(@"^\[[^\]]*\]", RegexOptions.Compiled);
        private static readonly Regex YearWord = new(@"^(?:19|20)\d\d$", RegexOptions.Compiled);

        private static readonly Regex EpisodeWord = new(@"^s\d+(?:e\d+)+$", RegexOptions.Compiled);

        private static readonly Regex SeasonWord = new(@"^s\d+$", RegexOptions.Compiled);

        private static readonly Regex DayOrMonth = new(@"^[0-3]\d$", RegexOptions.Compiled);

        // What follows a title's name in a release besides its year: an episode, a season, a resolution or a source.
        private static readonly Regex AfterTitle = new(@"^(?:s\d+(?:e\d+)*|season|e\d+|\d+x\d+|\d{1,4}[pi]?|web|webdl|webrip|bluray|hdtv|dvd\w*|remux|uhd|complete)$", RegexOptions.Compiled);

        // A part's number, as in "John Wick 2".
        private static readonly Regex PartNumber = new(@"^\d{1,2}$", RegexOptions.Compiled);

        // The same for titles that can be mistaken for each other.
        public static string Key(string title)
        {
            var words = Words(WithoutYear(title));
            var telling = words.Where(w => !SmallWords.Contains(w)).ToList();

            return string.Concat(telling.Count > 0 ? telling : words);
        }

        // Its name as a lookup finds the ones like it: without a leading article or the year.
        public static string SearchTerm(string title)
        {
            var words = Words(WithoutYear(title));

            return string.Join(' ', words.Count > 1 && Articles.Contains(words[0]) ? words.Skip(1) : words);
        }

        public static bool SameWords(string title, string other) => Words(WithoutYear(title)).SequenceEqual(Words(WithoutYear(other)));

        // Whether a title is the other one, or goes on after it: "Pilot (1)" and "Pilot".
        public static bool BeginsWith(string title, string other) => MoreWords(title, other) != null;

        // Whether a title is the other one, or has its country after it, which releases leave out: "The Office (US)" and "The
        // Office". "Severance at Home" isn't "Severance".
        public static bool IsShortenedTo(string title, string other) => MoreWords(title, other) <= 1;

        private static int? MoreWords(string title, string other)
        {
            var (words, others) = (Words(WithoutYear(title)), Words(WithoutYear(other)));

            return words.Take(others.Count).SequenceEqual(others) ? words.Count - others.Count : null;
        }

        // Out in the same year or the one beside it, as far as is known: two sources often disagree by one.
        public static bool SameTime(NamedTitle title, NamedTitle other) =>
            YearOf(title) is not { } year || YearOf(other) is not { } otherYear || Math.Abs(year - otherYear) <= 1;

        // Which title a release's name means. A name both could have is only this one's when it fits it better.
        public static NameVerdict Judge(string release, NamedTitle own, IEnumerable<NamedTitle> others, out NamedTitle meant)
        {
            meant = null;
            var words = Words(GroupLead.Replace(release ?? string.Empty, string.Empty));
            var ownFit = (own.OtherTitles ?? Array.Empty<string>()).Append(own.Title).Max(name => Fit(words, name, YearOf(own)));
            var best = others.Select(o => (Title: o, Fit: Fit(words, o.Title, YearOf(o)))).OrderByDescending(o => o.Fit).FirstOrDefault();

            if (best.Fit == NotIt || ownFit > best.Fit)
            {
                return NameVerdict.Own;
            }

            meant = best.Title;
            var isOthers = ownFit == NotIt && (best.Fit == Exact || best.Title.IsInLibrary) && !IsMaybeAPart(words, own.Title, best.Title.Title);

            return isOthers ? NameVerdict.Other : NameVerdict.Unsure;
        }

        // "John.Wick.2.1080p" can be "John Wick: Chapter 2", though it's named as "John Wick".
        private static bool IsMaybeAPart(IReadOnlyList<string> release, string own, string other)
        {
            var words = Words(WithoutYear(other)).Count;

            return MoreWords(own, other) > 0 && release.Count > words && PartNumber.IsMatch(release[words]);
        }

        // Whether a release's name begins with one of these names, and the year it says after it; null when it says none.
        public static bool IsNamed(string release, IEnumerable<string> names, out int? year)
        {
            var words = Words(GroupLead.Replace(release ?? string.Empty, string.Empty));
            year = null;

            // The longest name first: "Ghosts (US)" before "Ghosts".
            foreach (var name in names.Select(n => Words(WithoutYear(n))).Where(n => n.Count > 0).OrderByDescending(n => n.Count))
            {
                var next = words.ElementAtOrDefault(name.Count);

                if (words.Take(name.Count).SequenceEqual(name) && (next == null || YearWord.IsMatch(next) || AfterTitle.IsMatch(next)))
                {
                    year = next != null && YearWord.IsMatch(next) && !IsAirDate(words, name.Count) ? int.Parse(next, CultureInfo.InvariantCulture) : null;
                    return true;
                }
            }

            return false;
        }

        // What a release calls its title: all before its episode, its year or its quality. Null when it starts with one of those.
        public static string NameIn(string release)
        {
            var words = Words(GroupLead.Replace(release ?? string.Empty, string.Empty));
            var episode = words.FindIndex(w => EpisodeWord.IsMatch(w) || SeasonWord.IsMatch(w));

            // The last year: "2012" came out in 2009.
            var end = new[] { episode, words.FindLastIndex(YearWord.IsMatch), words.Skip(1).ToList().FindIndex(AfterTitle.IsMatch) + 1 }.FirstOrDefault(at => at > 0, words.Count);
            var name = words.Take(end).ToList();

            if (end == episode && name.Count > 1 && YearWord.IsMatch(name[^1]))
            {
                name.RemoveAt(name.Count - 1);
            }

            return name.Count == 0 ? null : string.Join(' ', name);
        }

        // Whether a release that came in for a title could be another's: it says another year, or a name that only begins as the
        // title's does, or goes on after it.
        public static bool MayBeAnothers(string release, string title, int? year, IReadOnlyCollection<string> names)
        {
            if (IsNamed(release, names, out var said))
            {
                return IsOtherYear(said, title, year);
            }

            return NameIn(release) is { } name && names.Any(n => BeginsWith(n, name) || BeginsWith(name, n));
        }

        // The other title a file no app knows is named as, and its year when it says one; null for one that's named as the
        // title, or as neither. One word less can be the title without its country, which only another year tells apart.
        // names: every name its app knows the title by.
        public static string OtherIn(string file, string title, int? year, IReadOnlyCollection<string> names, out int? otherYear)
        {
            otherYear = null;

            if (!MayBeAnothers(file, title, year, names) || NameIn(file) is not { } name)
            {
                return null;
            }

            IsNamed(file, new[] { name }, out otherYear);

            return IsOtherYear(otherYear, title, year) || (otherYear == null && !IsShortenedTo(title, name)) ? name : null;
        }

        // Whether a release or a file has this episode's title right after its number: "S01E03.Thief.of.Budapest.1080p".
        public static bool SaysEpisode(string release, string episodeTitle)
        {
            var title = Words(episodeTitle);
            var words = Words(release);
            var number = words.FindIndex(EpisodeWord.IsMatch);

            return title.Count > 0 && number >= 0 && words.Skip(number + 1).Take(title.Count).SequenceEqual(title);
        }

        // Whether a year is plainly not the title's: sources often disagree by one.
        public static bool IsOtherYear(int? said, string title, int? year) => said is { } found && YearOf(title, year) is { } own && Math.Abs(found - own) > 1;

        // The year a title goes by: the one in its name, else its own.
        public static int? YearOf(string title, int? year) => YearOf(new NamedTitle(title, year));

        // A release profile's term (a pattern) for releases named as the other title; null when its name can't be told
        // from this one's.
        public static string TermFor(ContentType type, NamedTitle other, NamedTitle own)
        {
            var name = string.Join(Gap, Words(WithoutYear(other.Title)).Select(Regex.Escape));
            var year = YearOf(other);

            if (SameWords(other.Title, own.Title))
            {
                return year == null || year == YearOf(own) ? null : $"/{Lead}{name}{Gap}{year}(?!\\d|{AirDay})/i";
            }

            // A show's releases often leave the year out; a movie's never do.
            var next = type == ContentType.Movie ? $@"(?:{Years(year)})(?!\d)" : @"(?:s\d|season|\d)";

            return $"/{Lead}{name}{Gap}{next}/i";
        }

        private static string Years(int? year) => year is { } known ? string.Join('|', Enumerable.Range(known - 1, 3)) : @"(?:19|20)\d\d";

        private static int Fit(IReadOnlyList<string> release, string title, int? year)
        {
            var words = Words(WithoutYear(title));

            if (words.Count == 0)
            {
                return NotIt;
            }

            // "The Runner" is also written "Runner, The".
            var forms = words.Count > 1 && Articles.Contains(words[0]) ? new[] { words, words.Skip(1).Append(words[0]).ToList() } : new[] { words };

            return forms.Max(form => FitAs(release, form, year, EndingYear.IsMatch(title)));
        }

        private static int FitAs(IReadOnlyList<string> release, IReadOnlyList<string> words, int? year, bool isNamedWithYear)
        {
            if (!release.Take(words.Count).SequenceEqual(words))
            {
                return NotIt;
            }

            var next = release.ElementAtOrDefault(words.Count);

            if (next != null && YearWord.IsMatch(next) && !IsAirDate(release, words.Count))
            {
                return FitYear(int.Parse(next, CultureInfo.InvariantCulture), year);
            }

            if (next != null && !AfterTitle.IsMatch(next))
            {
                return NotIt;
            }

            // "John.Wick.2.2017" isn't "John Wick", which came out in 2014.
            if (next != null && PartNumber.IsMatch(next) && release.ElementAtOrDefault(words.Count + 1) is { } after && YearWord.IsMatch(after) && FitYear(int.Parse(after, CultureInfo.InvariantCulture), year) == NotIt)
            {
                return NotIt;
            }

            // Of shows with one name, the one whose own name has no year is the one releases name without it.
            return isNamedWithYear ? Loose : WordsOnly;
        }

        private static bool IsAirDate(IReadOnlyList<string> release, int yearAt) => release.Skip(yearAt + 1).Take(2).Count(word => DayOrMonth.IsMatch(word)) == 2;

        private static int FitYear(int found, int? year)
        {
            if (year is not { } known)
            {
                return Loose;
            }

            return Math.Abs(found - known) switch
            {
                0 => Exact,
                1 => Loose,
                _ => NotIt
            };
        }

        private static int? YearOf(NamedTitle title) =>
            EndingYear.Match(title.Title ?? string.Empty) is { Success: true } match ? int.Parse(match.Groups["year"].Value, CultureInfo.InvariantCulture) : title.Year;

        public static string WithoutYear(string title) => EndingYear.Replace(title ?? string.Empty, string.Empty);

        // Its words, without accents, apostrophes or capitals.
        public static List<string> Words(string text)
        {
            var plain = new StringBuilder();

            foreach (var letter in (text ?? string.Empty).Replace("&", " and ").Normalize(NormalizationForm.FormD))
            {
                if (letter is not ('\'' or '’' or '`') && CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark)
                {
                    plain.Append(char.ToLowerInvariant(letter));
                }
            }

            return Word.Matches(plain.ToString().Normalize(NormalizationForm.FormC)).Select(m => m.Value).ToList();
        }
    }
}
