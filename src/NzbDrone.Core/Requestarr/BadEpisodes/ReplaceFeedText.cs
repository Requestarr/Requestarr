using Requestarr.Core.Discord;

namespace Requestarr.Core.BadEpisodes
{
    // How the admins read a /replace, in their feed and in the history.
    public static class ReplaceFeedText
    {
        // What was typed, when something was: "Other" alone says nothing.
        public static string Why(EpisodeFlag flag) => flag.Note ?? DiscordText.FlagReasonLabel(flag.Reason).ToLowerInvariant();

        public static string NotReplaced(string app) => $"nothing changed: {app} couldn't be reached, or wouldn't delete the file";

        // Days: how long a new copy is waited for.
        public static string Result(EpisodeFlag flag, string app, int days)
        {
            var result = flag.State switch
            {
                FlagState.Searching => "searching",
                FlagState.Downloading => "a new copy is downloading",
                FlagState.Replaced => "a new copy is in",
                FlagState.NotFound => $"{app} found no other copy",
                FlagState.SearchFailed => $"{app} couldn't search",
                _ => $"no new copy came in {days} days"
            };

            var blocked = flag.Block switch
            {
                BlockOutcome.Blocked => string.Empty,
                BlockOutcome.NoRecord => $". Not blocked: {app} has no record of the bad copy's release",
                _ => $". {app} couldn't block the bad copy's release, so it may come back"
            };

            return result + blocked;
        }
    }
}
