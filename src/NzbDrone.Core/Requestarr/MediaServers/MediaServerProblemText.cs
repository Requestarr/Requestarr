using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Extensions;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;

namespace Requestarr.Core.MediaServers
{
    // Custom IDs of the check's message and its private list.
    public static class MediaServerProblemRoutes
    {
        public const string Show = "msp-show";
        public const string Page = "msp-page";      // msp-page:{page}
        public const string Fix = "msp-fix";        // msp-fix:{page}:{problem}
        public const string FixAll = "msp-fix-all"; // msp-fix-all:{page}

        // What's asked before those that need it: both go on to the two above.
        public const string Ask = "msp-ask";        // msp-ask:{page}:{problem}
        public const string AskAll = "msp-ask-all"; // msp-ask-all:{page}
    }

    public static class MediaServerProblemText
    {
        // What the check, its page and its task are called, whatever the media server is.
        public const string Name = "Library repair";
        public const string NotThereAnyMore = "That one is already handled.";
        public const string CheckFirst = "Press Check first.";
        public const string AppGone = "its app isn't connected any more.";
        public const string NothingToFix = "There's nothing to fix.";
        public const string ShowLabel = "Show them";
        public const string FixLabel = "Fix";
        public const string ReplaceLabel = "Replace";
        public const string FixAllLabel = "Fix all";
        public const string FixingNow = "Fixing…";
        public const string NextLabel = "Next";

        public static string FilesGone(string app) => $"{app} doesn't have those files any more.";

        public static string Fixing(string title) => $"Fixing **{title}**.";

        public static string FixingAll(int count) => $"Fixing {Titles(count)}, one at a time.";

        public static string Ignoring(string title) => $"Ignoring **{title}**.";

        public static string NoLongerIgnored(string title) => $"**{title}** is back on the list.";

        public static string Replaced(string title, int files) => $"{title}: {files} wrong {(files == 1 ? "file" : "files")} dropped, searching again.";

        public const string NothingToRepair = "Nothing needs repair.";

        // "Library repair: fixed 2 titles. 2 more need a look."
        public static InteractionReply Summary(int fixedCount, int left)
        {
            var done = fixedCount == 0 ? null : $" fixed {Titles(fixedCount)}.";

            if (left == 0)
            {
                return new InteractionReply { Content = $"**{Name}:**{done}" };
            }

            var subject = fixedCount == 0 ? Titles(left) : $"{left} more";
            var need = left == 1 ? "needs" : "need";

            return new InteractionReply
            {
                Content = $"**{Name}:**{done} {subject} {need} a look.",
                Buttons = new List<InteractionButton> { new() { CustomId = MediaServerProblemRoutes.Show, Label = ShowLabel, Style = ButtonStyle.Primary } }
            };
        }

        public static string ChangeLabel(string server) => $"Change {server}";

        // What the row's button says; null when it has none.
        public static string ButtonOf(MediaServerProblem problem, string server) => problem.Fix switch
        {
            ProblemFix.None => null,
            ProblemFix.Replace => ReplaceLabel,
            ProblemFix.ChangeAnyway => ChangeLabel(server),
            _ => FixLabel
        };

        // What's asked before it's done; null when nothing has to be.
        public static string QuestionOf(MediaServerProblem problem) => problem.IsSure || problem.Fix == ProblemFix.None ? null : $"{problem.Plan?.TrimEnd('.')}?";

        // "Change 4 titles, scan 11 folders, remove 1 entry?" Null when there's nothing to do without asking about each.
        public static string FixAllQuestion(IEnumerable<MediaServerProblem> problems)
        {
            var counts = problems.Where(p => p.IsSure && !p.IsWaiting).GroupBy(p => p.Fix).OrderBy(g => g.Key).Select(g => Doing(g.Key, g.Count())).ToList();

            return counts.Count == 0 ? null : $"{string.Join(", ", counts).FirstCharToUpper()}?";
        }

        private static string Doing(ProblemFix fix, int count) => fix switch
        {
            ProblemFix.Change => $"change {Titles(count)}",
            ProblemFix.Scan => $"scan {DiscordText.Plural(count, "folder")}",
            ProblemFix.Move => $"move files of {Titles(count)}",
            ProblemFix.Remove => $"remove {(count == 1 ? "1 entry" : $"{count} entries")}",
            _ => $"put {Titles(count)} together"
        };

        // One in the private list, as its row on the web page.
        public static string Line(MediaServerProblem problem)
        {
            var lines = new[]
            {
                $"**{problem.Title}**{DiscordText.Dot}{DiscordText.TypeOfOne(problem.ContentType)}",
                problem.Problem,
                problem.Says,
                problem.Why,
                problem.Plan,
                AskedBy(problem),
                problem.Reason == null ? null : $"-# {problem.Reason}"
            };

            return string.Join("\n", lines.Where(l => l != null));
        }

        // Who asked for it with /repair, and why; null when nobody did.
        public static string AskedBy(MediaServerProblem problem) => problem.Askers.Count == 0 ? null : string.Join("; ", problem.Askers.Select(RepairText.Asked).Distinct());

        public static string Range(int first, int last, int all) => $"{first} to {last} of {all}";

        private static string Titles(int count) => count == 1 ? "1 title" : $"{count} titles";
    }
}
