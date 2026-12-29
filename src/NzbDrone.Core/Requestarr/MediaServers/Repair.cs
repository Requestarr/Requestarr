using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Messaging;
using Requestarr.Core.Library;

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
        public static string InsteadOfReplace(string server) => $"Wrong in {server}? Use {Discord.CommandMentions.Of(RepairRoutes.Command)}.";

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
            _ => NotRepaired(fix, server)
        };

        // The title is right, though something of it may be left over (the fix's Reason).
        private static RepairOutcome Right(MediaServerFix fix, string server)
        {
            var done = DoneOf(fix, server);
            var left = fix.Reason == null ? null : $". Left over: {fix.Reason}";

            if (done.Count == 0)
            {
                // An entry left over may be just what they see, unless they said it's missing.
                return fix.Reason == null || fix.Repair.Reason == RepairReason.Missing
                    ? new RepairOutcome(NothingWrong(fix.Label, server), "nothing was wrong" + left)
                    : NotRepaired(fix, server);
            }

            var said = string.Join(". ", done.Select((d, n) => n == 0 ? d.Said : d.Said.FirstCharToUpper()));

            return new RepairOutcome($"Repaired **{fix.Label}**: {said}.", string.Join(", ", done.Select(d => d.Result)) + left);
        }

        public static string Unreached(string name) => $"nothing changed: {name} can't be reached";

        private static RepairOutcome NotRepaired(MediaServerFix fix, string server) =>
            new($"Couldn't repair **{fix.Label}** by itself. The admins have been told.", $"not repaired: {fix.Reason} It's on the {server} problems page.", NeedsAdmin: true);

        private static string NothingWrong(string title, string server) => $"Nothing was wrong with **{title}** in {server}. If the copy itself is bad, use {Discord.CommandMentions.Of(BadEpisodes.ReplaceRoutes.Command)}.";

        // Once an admin has settled it.
        public static RepairOutcome FixedByAdmin(string title, string server) => new($"An admin fixed **{title}** in {server}. It's right now.", "an admin fixed it");

        public static RepairOutcome GettingNewCopy(string title) => new($"An admin is getting a new copy of **{title}**.", "an admin is getting a new copy");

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
            else if (repair.Shown != ShownState.Right)
            {
                done.Add(WasMissing(repair, server));
            }

            done.AddRange(wrong.Select(name => ($"the wrong entry, {name}, is gone", $"the wrong entry {name} is gone")));
            done.AddRange(fix.Found.Where(f => f.Kind == ClearedKind.Shared && f.Name != repair.ShownAs).Select(f => ($"its files are out of {f.Name}", $"its files are out of {f.Name}")));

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

        private static (string What, string Was, string Now) Words(Repair repair) =>
            repair.HasManyPieces ? (repair.Pieces, "were", "they're") : (repair.Pieces ?? "it", "was", "it's");
    }
}
