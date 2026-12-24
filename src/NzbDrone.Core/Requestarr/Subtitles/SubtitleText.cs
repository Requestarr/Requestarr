using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Discord;

namespace Requestarr.Core.Subtitles
{
    // What /subtitles says, to the member and to the admins (the wording the owner approved, 2026-12-23), and what
    // connecting the subtitle app says.
    public static class SubtitleText
    {
        public const string Command = "Get subtitles in any language";
        public const string OptionTitle = "The title, from what's downloaded";
        public const string WelcomeLine = "get subtitles in any language";

        // How many languages are named when what's typed could be any of them.
        private const int LanguagesNamed = 5;

        // The card.
        public const string SeasonPlaceholder = "Season";
        public const string EpisodePlaceholder = "Episode";
        public const string LanguagePlaceholder = "Language";
        public const string TypePlaceholder = "Type";
        public const string AllEpisodes = "All episodes";
        public const string AnotherLanguage = "Another language…";
        public const string AllTypes = "All";
        public const string GetLabel = "Get subtitles";
        public const string CancelLabel = "Cancel";
        public const string InfoLabel = "ℹ️";
        public const string LanguageTitle = "Another language";
        public const string LanguageLabel = "Language";
        public const string Working = "One moment…";

        // Refusals, to the member.
        public const string TitleNotFound = "That title isn't in the library. Pick one from the list as you type.";
        public const string NothingDownloaded = "There's nothing downloaded to get subtitles for.";
        public const string TurnedOff = "Subtitles aren't available right now.";

        // Connecting, to the admin.
        public const string AlreadyConnected = "Subtitles are already connected. Open the card to change it.";
        public const string AddressNeeded = "Enter the full address, like http://bazarr:6767.";
        public const string WrongKey = "The API key was refused.";

        // What each type holds: behind the card's info button and the settings page's info icon.
        public static readonly IReadOnlyList<(SubtitleKind Kind, string Holds)> Kinds = new[]
        {
            (SubtitleKind.Full, "all spoken words"),
            (SubtitleKind.Sdh, "spoken words and sounds"),
            (SubtitleKind.Forced, "foreign language parts only")
        };

        public static string Name(SubtitleKind kind) => kind switch
        {
            SubtitleKind.Sdh => "SDH",
            SubtitleKind.Forced => "Forced",
            _ => "Full"
        };

        public static string KindsExplained => string.Join("\n", Kinds.Select(k => $"**{Name(k.Kind)}:** {k.Holds}"));

        public static string CardText(string title) => $"**Get subtitles for {title}**";

        public static string ServerDefault(string choice) => $"Server default ({choice})";

        public static string UnknownLanguage(string typed) => $"No language called \"{DiscordLimits.Truncate(typed?.Trim(), DiscordLimits.OptionLabelLength)}\". Try its English name.";

        public static string SeveralLanguages(string typed, IReadOnlyList<string> names) =>
            $"Several languages match \"{DiscordLimits.Truncate(typed?.Trim(), DiscordLimits.OptionLabelLength)}\": {string.Join(", ", names.Take(LanguagesNamed))}{(names.Count > LanguagesNamed ? "…" : ".")} Type one in full.";

        // "Severance S2E3", "Severance Season 2", "Severance Specials".
        public static string Episode(string show, int season, int episode) => $"{show} S{season}E{episode}";

        public static string Season(string show, int season) => $"{show} {(season == 0 ? DiscordText.Specials : DiscordText.SeasonLabel(season))}";

        public static string Looking(string language, string what) => $"Looking for {language} subtitles for {what}. You'll hear back here.";

        public static string CouldNotLook(string what) => $"Subtitles for {what} couldn't be looked for. The admins have been told.";

        // What came of it: whether it's in, for a whole season how many episodes got it, and with All which types did.
        public static string Done(string language, string what, IReadOnlyList<SubtitleResult> results)
        {
            var found = results.Where(r => r.Found > 0).ToList();

            if (found.Count == 0)
            {
                return $"No {language} subtitles turned up for {what}.";
            }

            var areIn = $"{language} subtitles for {what} are in";

            if (results.Count == 1)
            {
                return found[0].Found == found[0].Asked ? $"{areIn}." : $"{areIn} for {OutOf(found[0])} episodes.";
            }

            var missing = results.Where(r => r.Found == 0).Select(r => Name(r.Kind)).ToList();
            var listed = string.Join(", ", found.Select(r => r.Found == r.Asked ? Name(r.Kind) : $"{Name(r.Kind)} ({OutOf(r)} episodes)"));

            return missing.Count == 0 ? $"{areIn}: {listed}." : $"{areIn}: {listed}. No {string.Join(" or ", missing)} ones turned up.";
        }

        private static string OutOf(SubtitleResult result) => $"{result.Found} of {result.Asked}";

        // To the admins.
        public static string AdminNotice(string problem) => $"⚠️ **Subtitles:** {problem}";

        public static string NotInApp(string title, string app) => $"{title} isn't in {app}, so it can't look for subtitles for it.";

        public static string NoProfile(string title, string app) => $"{title} has no language profile in {app}, so it can't look for subtitles for it. Any profile will do.";

        public static string SearchFailed(string title, string app) => $"{app} failed a subtitle search for {title}. Its log says why.";

        public static string StillSearching(string title, string app, int minutes) => $"{app} was still searching for {title} after {minutes} minutes. Its job list says what it's doing.";

        public static string Unexpected(string app) => $"Something went wrong asking {app} for subtitles. Requestarr's log says what.";

        public static string Unreachable(string url, string why) => $"{url} couldn't be reached: {why}";

        public static string Refused(string url, int status) => $"{url} answered with error {status}.";

        public static string TooOld(string url) => $"{url} answered, but that Bazarr is too old. Update it to 1.5.3 or newer.";

        public static string AnsweredOddly(string url) => $"{url} answered, but not as Bazarr does. Check the address.";
    }
}
