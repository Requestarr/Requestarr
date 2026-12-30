using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Messaging;
using Requestarr.Core.Discord;
using Requestarr.Core.Library;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // What a member says is wrong with a title on the media server.
    public enum RepairReason
    {
        Missing,
        SomethingElse,
        Picture,
        Twice
    }

    // What was picked for /repair. Season alone: all of its episodes. Neither: everything the title has.
    public record RepairPick(LibraryKey Title, RepairReason Reason, int? Season = null, int? Episode = null);

    // A member's repair, kept with its fix: what they said, and what the server showed before anything was done.
    public class Repair
    {
        public RepairReason Reason { get; set; }
        public ShownState Shown { get; set; }
        public string ShownAs { get; set; }

        // The part of it that was missing or elsewhere ("episode 1"); null when that was all of it.
        public string Pieces { get; set; }
        public bool HasManyPieces { get; set; }

        public int? FeedCardId { get; set; }

        // The title that files of this one really are, and how many are: only /replace gets others.
        public string WrongTitle { get; set; }
        public int WrongFiles { get; set; }

        // Nothing tells whether its files are its own, and that's what was said to be wrong.
        public bool IsUnsure { get; set; }

        // The app or server that couldn't be asked, so the repair never started.
        public string Away { get; set; }
    }

    // Somebody whose repair waits for an admin: they hear how it ends.
    public record RepairAsker(int UserId, string Name, RepairReason Reason, int? FeedCardId);

    // State: how the server left it; null when it couldn't be asked at all.
    public class RepairEndedEvent : IEvent
    {
        public RepairEndedEvent(MediaServerFix fix, MediaServerFixState? state)
        {
            Fix = fix;
            State = state;
        }

        public MediaServerFix Fix { get; }
        public MediaServerFixState? State { get; }
    }

    // How a repair went: to whoever asked, without paths or errors, and to the admins. NeedsAdmin: only they can settle it.
    public record RepairOutcome(string Answer, string Result, bool NeedsAdmin = false);

    public static class RepairText
    {
        public const string Command = "Put right a title that's missing or wrong in the media server";
        public const string OptionTitle = "The title, from what's downloaded";
        public const string CardLabel = "Repair";
        public const string CancelLabel = "Cancel";
        public const string SeasonPlaceholder = "Season";
        public const string EpisodePlaceholder = "Episode";
        public const string AllEpisodes = "All episodes";
        public const string Repairing = "repairing";
        public const string RepairedAlready = "it's already being repaired";
        public const string UnsureFiles = "Its files could be another title's.";
        public const string UnsurePlan = "Play it. If it's another title, use /replace to get the right one. If not, ignore this.";
        public const string ByHand = "Requestarr couldn't put it right by itself. Fix it there, then press Check.";
        public const string BeingRepaired = "It's already being repaired. Try again when that's done.";

        public static readonly IReadOnlyList<(RepairReason Reason, string Label)> Reasons = new[]
        {
            (RepairReason.Missing, "It's missing"),
            (RepairReason.SomethingElse, "It shows as something else"),
            (RepairReason.Picture, "Wrong picture or description"),
            (RepairReason.Twice, "It's there twice")
        };

        public static string CardText(string title) => $"**Repair {title}**";

        public static string ReasonPlaceholder(string server) => $"What's wrong in {server}?";

        // On the /replace card.
        public static string InsteadOfReplace(string server) => $"Wrong in {server}? Use {CommandMentions.Of(RepairRoutes.Command)}.";

        public static string WelcomeLine(MediaServerProvider server) => $"fix a title that's missing or wrong in {server}";

        public static string Why(RepairReason reason) => Reasons.First(r => r.Reason == reason).Label.FirstCharToLower();

        // On the problem's row: "Zoe: it's missing".
        public static string Asked(RepairAsker asker) => $"{asker.Name}: {Why(asker.Reason)}";

        public static string Season(string title, int season) => $"{title} season {season}";

        public static string Started(string title) => $"Repairing **{title}**. You'll hear back here.";

        public static RepairOutcome Of(MediaServerFix fix, MediaServerFixState? state, string server) => state switch
        {
            null when fix.Unreached => new RepairOutcome(MediaServerFixText.Unreachable(server), Unreached(server)),
            null => new RepairOutcome(MediaServerFixText.NotConnected, $"nothing changed: {fix.Reason}"),
            MediaServerFixState.BadFile => new RepairOutcome(MediaServerFixText.BadFile(fix.Label, server), fix.Reason),
            MediaServerFixState.SomeBad => new RepairOutcome(MediaServerFixText.SomeBad(fix.Label, server), fix.Reason),
            MediaServerFixState.Right => Right(fix, server),
            _ => NotRepaired(fix)
        };

        // The title is right, though something of it may be left over (the fix's Reason).
        private static RepairOutcome Right(MediaServerFix fix, string server)
        {
            var done = DoneOf(fix, server);
            var left = fix.Reason == null ? null : $". Left over: {fix.Reason}";

            if (done.Count == 0)
            {
                return NothingDone(fix, server, left);
            }

            var said = string.Join(". ", done.Select((d, n) => n == 0 ? d.Said : d.Said.FirstCharToUpper()));

            var wrong = fix.Repair.WrongTitle == null ? null : $" But {WrongFiles(fix)}";
            var noted = fix.Repair.WrongTitle == null ? null : $". {WhoseFiles(fix)}";

            return new RepairOutcome($"Repaired **{fix.Label}**: {said}.{wrong}", string.Join(", ", done.Select(d => d.Result)) + left + noted);
        }

        // Nothing had to change on the server: if anything is wrong, it's the files or an entry left over.
        private static RepairOutcome NothingDone(MediaServerFix fix, string server, string left)
        {
            if (fix.Repair.WrongTitle != null)
            {
                return OfWrongFiles(fix, server);
            }

            if (fix.Repair.IsUnsure)
            {
                return CannotTell(fix, server);
            }

            // An entry left over may be just what they see, unless they said it's missing.
            return fix.Reason == null || fix.Repair.Reason == RepairReason.Missing
                ? new RepairOutcome(NothingWrong(fix, server), "nothing was wrong" + left)
                : NotRepaired(fix);
        }

        // Nothing on the server can put that right, so nothing is started.
        public static RepairOutcome OfWrongFiles(MediaServerFix fix, string server) => new($"{server} has the right {LibraryProblemText.KindOf(fix.ContentType)}, but {WrongFiles(fix)}", $"nothing changed: {WhoseFiles(fix)}");

        // "the file is an episode of **Harry Potter (2026)**. Use /replace to get the right one."
        public static string WrongFiles(MediaServerFix fix)
        {
            var isOne = fix.Repair.WrongFiles == 1;
            var isAll = fix.Repair.WrongFiles == fix.Files.Count;
            var which = (isOne, isAll) switch
            {
                (true, true) => "the file is",
                (true, false) => "1 of its files is",
                (false, true) => "its files are",
                _ => $"{fix.Repair.WrongFiles} of its files are"
            };
            var piece = isOne ? "an episode of " : "episodes of ";

            return $"{which} {(fix.ContentType == ContentType.Tv ? piece : null)}**{fix.Repair.WrongTitle}**. Use {CommandMentions.Of(BadEpisodes.ReplaceRoutes.Command)} to get the right {(isOne ? "one" : "ones")}.";
        }

        private static string WhoseFiles(MediaServerFix fix) => $"{DiscordText.Plural(fix.Repair.WrongFiles, "file")} {(fix.Repair.WrongFiles == 1 ? "is" : "are")} from {fix.Repair.WrongTitle}";

        private static RepairOutcome CannotTell(MediaServerFix fix, string server) => new(
            $"{server} has it as **{NameOf(fix)}**, but {CannotTellFiles(fix)} The admins have been told.",
            $"not sure its files are its own. It's on the {MediaServerProblemText.Name} page.",
            NeedsAdmin: true);

        public static string CannotTellFiles(MediaServerFix fix) => $"Requestarr can't tell if {(fix.Files.Count == 1 ? "the file is the right one" : "the files are the right ones")}.";

        private static string NameOf(MediaServerFix fix) => Requests.Titles.WithYear(fix.Title, fix.Year);

        public static string Unreached(string name) => $"nothing changed: {name} can't be reached";

        private static RepairOutcome NotRepaired(MediaServerFix fix) =>
            new($"Couldn't repair **{fix.Label}** by itself. The admins have been told.", $"not repaired: {fix.Reason} It's on the {MediaServerProblemText.Name} page.", NeedsAdmin: true);

        // What was looked at is said to someone who saw another title. An artist's albums can be under whoever they were made with.
        private static string NothingWrong(MediaServerFix fix, string server)
        {
            var checkedFor = fix.Repair.Reason == RepairReason.SomethingElse && fix.ContentType != ContentType.Music
                ? $"Nothing was wrong: {server} has it as **{NameOf(fix)}**, with only its own files."
                : $"Nothing was wrong with **{fix.Label}** in {server}.";

            return $"{checkedFor} If the copy itself is bad, use {CommandMentions.Of(BadEpisodes.ReplaceRoutes.Command)}.";
        }

        // Once an admin has settled it.
        public static RepairOutcome FixedByAdmin(string title, string server) => new($"An admin fixed **{title}** in {server}. It's right now.", "an admin fixed it");

        public static RepairOutcome RightNow(string title, string server) => new($"**{title}** is right in {server} now.", "it's right now");

        public static RepairOutcome LeftAlone(string title) => new($"An admin looked at **{title}** and left it as it is.", "an admin left it as it is");

        public static RepairOutcome Dropped(string title) => new($"**{title}** won't be repaired: what it needs isn't connected any more.", "what it needs isn't connected any more");

        public static RepairOutcome Gone(string title) => new($"**{title}** isn't downloaded any more, so there's nothing to repair.", "it isn't downloaded any more");

        // Everything that's different now, the most important first; nothing when it was right all along.
        private static List<(string Said, string Result)> DoneOf(MediaServerFix fix, string server)
        {
            var repair = fix.Repair;
            var wrong = fix.Found.Where(f => f.Kind == ClearedKind.Wrong).Select(f => f.Name).ToList();
            var done = new List<(string Said, string Result)>();

            if (repair.Shown == ShownState.AsAnother)
            {
                // Said with what was under it, so it isn't named again below.
                var isEntryGone = wrong.Remove(repair.ShownAs);
                done.Add(WasAnother(fix, repair, isEntryGone));
            }
            else if (repair.Shown is ShownState.Missing or ShownState.SomeMissing)
            {
                done.Add(WasMissing(repair, server));
            }

            done.AddRange(wrong.Select(name => ($"the wrong entry, {name}, is gone", $"the wrong entry {name} is gone")));
            done.AddRange(fix.Found.Where(f => f.Kind == ClearedKind.Shared && f.Name != repair.ShownAs).Select(f => ($"its files are out of {f.Name}", $"its files are out of {f.Name}")));

            done.AddRange(fix.Found.Where(f => f.Kind == ClearedKind.Returned).Select(f => WasHere(fix.ContentType, f)));

            if (fix.Found.Exists(f => f.Kind == ClearedKind.Twin))
            {
                done.Add(("it was there twice. It's one entry now", "it was there twice, it's one entry now"));
            }

            if (done.Count == 0 && repair.Reason == RepairReason.Picture)
            {
                done.Add(("its picture and description are refreshed", "picture and description refreshed"));
            }

            return done;
        }

        private static (string Said, string Result) WasMissing(Repair repair, string server)
        {
            var (what, was, now) = Words(repair);

            return ($"{what} {was} missing. {now.FirstCharToUpper()} in {server} now", $"{what} {was} missing, {now} in {server} now");
        }

        private static (string Said, string Result) WasAnother(MediaServerFix fix, Repair repair, bool isEntryGone)
        {
            var isWhole = repair.Pieces == null && !fix.IsOnePiece && fix.Rest.Count == 0;

            if (isWhole)
            {
                var showed = repair.ShownAs == null ? "it had no details" : $"it showed as {repair.ShownAs}";
                return ($"{showed}. It's right now", $"{showed}, it's right now");
            }

            var (what, was, now) = Words(repair);
            var other = repair.ShownAs ?? "an entry without details";
            var gone = isEntryGone ? ", and the wrong entry is gone" : null;

            return ($"{what} {was} under {other}. {now.FirstCharToUpper()} back{gone}", $"{what} moved back from {other}");
        }

        // "1 episode of Harry Potter (2026) was under it".
        private static (string Said, string Result) WasHere(ContentType type, ClearedEntry other)
        {
            var count = other.Files.Count;
            var what = $"{DiscordText.Plural(count, PieceOf(type))} of {other.Name} {(count == 1 ? "was" : "were")} under it";
            var now = count == 1 ? "it's back under its own title" : "they're back under their own title";

            return ($"{what}. {now.FirstCharToUpper()}", $"{what}, {now}");
        }

        private static string PieceOf(ContentType type) => type == ContentType.Tv ? "episode" : "file";

        private static (string What, string Was, string Now) Words(Repair repair) =>
            repair.HasManyPieces ? (repair.Pieces, "were", "they're") : (repair.Pieces ?? "it", "was", "it's");
    }
}
