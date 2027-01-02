using System;
using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Requests;

namespace Requestarr.Core.Availability
{
    // What a request still misses: its movie, an episode that's out, an album. Id is its number in its app.
    public record MissingPart(int Id, string Label, int? Season = null);

    // How a request's downloads are going, judged by what's still missing and not by any one download: the apps try another
    // release by themselves, so a part is in trouble only once its last download failed, was refused or stopped moving, and
    // nothing has taken its place for a while.
    public static class DownloadJudge
    {
        // A download whose remaining size hasn't changed for this long has stopped.
        public static readonly TimeSpan StallAfter = TimeSpan.FromHours(6);

        // How long the app gets to find another download. Its history is asked no more often for the same request.
        public static readonly TimeSpan ReplaceWithin = TimeSpan.FromMinutes(30);

        private const int LongestReason = 200;

        public static ProgressSnapshot Judge(Request request, IReadOnlyList<MissingPart> missing, IReadOnlyList<QueueEntry> queue, IReadOnlyList<EpisodeHistoryEvent> history, IReadOnlyList<int> available, DateTime now)
        {
            var sizeLeft = queue.Any() ? queue.Sum(q => q.SizeLeft) : (long?)null;
            var unchangedSince = request.ProgressSizeLeft == sizeLeft ? request.ProgressSince : null;
            var look = new Look(request, queue, history, now, QueueMovedAt: unchangedSince ?? now);
            var watched = missing.Select(part => Watch(part, look)).ToList();
            var troubled = watched.Where(w => w.IsInTrouble).ToList();
            var detail = troubled.Count == 0 ? null : DiscordText.TroubleDetail(request.ContentType, troubled);

            return new ProgressSnapshot(false, available, StateOf(watched, troubled, queue), detail, sizeLeft)
            {
                Watched = watched
            };
        }

        // Whether the app's history may tell more: a part has no download, and nothing says why yet.
        public static bool AsksHistory(Request request, IReadOnlyList<MissingPart> missing, IReadOnlyList<QueueEntry> queue, DateTime now)
        {
            var isDue = request.HistoryAsked == null || request.HistoryAsked <= now - ReplaceWithin;

            return missing.Any(part =>
            {
                var before = BeforeOf(request, part);
                var lostItsDownload = before?.SizeLeft != null;

                return before?.TroubleSince == null && (isDue || lostItsDownload) && !queue.Any(q => IsFor(q, part));
            });
        }

        public static bool IsOnItsWay(QueueEntry entry) => !HasFailed(entry) && !IsFlagged(entry);

        private static DownloadProgress StateOf(IReadOnlyList<PartWatch> watched, IReadOnlyList<PartWatch> troubled, IReadOnlyList<QueueEntry> queue)
        {
            if (troubled.Count > 0)
            {
                return troubled.All(w => w.HasFailed) ? DownloadProgress.Failed : DownloadProgress.Stalled;
            }

            // Nothing that's out is missing: whatever is in the queue is ahead of its time.
            var isComing = watched.Count == 0 ? queue.Any(IsOnItsWay) : watched.Any(w => w.SizeLeft != null);

            return isComing ? DownloadProgress.Downloading : DownloadProgress.None;
        }

        private static PartWatch Watch(MissingPart part, Look look)
        {
            var watch = BeforeOf(look.Request, part) is { } before ? Copy(before) : new PartWatch { Id = part.Id };
            watch.Label = part.Label;

            var entries = look.Queue.Where(q => IsFor(q, part)).ToList();
            var coming = entries.Where(q => IsOnItsWay(q) && !IsRefusedStill(q, watch)).ToList();
            var refused = entries.Where(q => !IsOnItsWay(q)).ToList();

            foreach (var entry in refused)
            {
                watch.Refused.RemoveAll(r => r.Download == KeyOf(entry));
                watch.Refused.Add(new RefusedDownload { Download = KeyOf(entry), SizeLeft = entry.SizeLeft });
            }

            if (coming.Count > 0)
            {
                Follow(watch, coming, look);
            }
            else
            {
                watch.SizeLeft = null;
                watch.MovedAt = null;
                Blame(watch, refused.LastOrDefault(), look);
            }

            watch.IsInTrouble = watch.TroubleSince <= look.Now - ReplaceWithin;

            return watch;
        }

        private static void Follow(PartWatch watch, IReadOnlyList<QueueEntry> coming, Look look)
        {
            var left = coming.Sum(q => q.SizeLeft);

            if (watch.SizeLeft != left)
            {
                watch.MovedAt = watch.SizeLeft == null ? look.QueueMovedAt : look.Now;
                watch.SizeLeft = left;
            }

            // One that waits for its turn behind the request's other downloads moves as long as they do.
            var movedAt = coming.All(IsWaitingItsTurn) && look.QueueMovedAt > watch.MovedAt ? look.QueueMovedAt : watch.MovedAt;
            var hasStopped = left > 0 && movedAt <= look.Now - StallAfter;

            watch.TroubleSince = hasStopped ? movedAt : null;
            watch.HasFailed = false;
            watch.Reason = hasStopped ? DiscordText.NoProgressFor((int)StallAfter.TotalHours) : null;
        }

        // Nothing is on its way. What the queue still shows says why, or the app's history, as a failed download leaves the
        // queue between two looks. Without either the app is still searching.
        private static void Blame(PartWatch watch, QueueEntry refused, Look look)
        {
            if (refused != null)
            {
                watch.TroubleSince ??= look.WasInTroubleAlready ? look.Now - ReplaceWithin : look.Now;
                watch.HasFailed = HasFailed(refused);
                watch.Reason = Clean(refused.Message) ?? watch.Reason;
            }
            else if (watch.TroubleSince == null && LastFailure(watch.Id, look) is { } failure)
            {
                watch.TroubleSince = failure.Date ?? look.Now;
                watch.HasFailed = true;
                watch.Reason = Clean(failure.Message);
            }
        }

        // The failure of the part's last download since the request was sent; null when that one didn't fail.
        private static EpisodeHistoryEvent LastFailure(int partId, Look look)
        {
            var last = look.History.Where(e => e.EpisodeId == partId && (IsEvent(e, EpisodeHistoryEvents.Grabbed) || IsEvent(e, EpisodeHistoryEvents.Failed))).MaxBy(e => e.Id);
            var sent = look.Request.Decided ?? look.Request.Requested;

            return last != null && IsEvent(last, EpisodeHistoryEvents.Failed) && !(last.Date < sent) ? last : null;
        }

        // An app that looks at a refused download again forgets for a moment that it refused it. It's the same download, so
        // it counts as new only once it gets more of its files.
        private static bool IsRefusedStill(QueueEntry entry, PartWatch watch) =>
            watch.Refused.Exists(r => r.Download == KeyOf(entry) && r.SizeLeft == entry.SizeLeft);

        // An entry that names no episode or album is for its season, or for everything.
        private static bool IsFor(QueueEntry entry, MissingPart part) => entry.PartId is { } id ? id == part.Id : entry.SeasonNumber == null || part.Season == null || entry.SeasonNumber == part.Season;

        private static PartWatch BeforeOf(Request request, MissingPart part) => request.Watched?.Find(w => w.Id == part.Id);

        private static PartWatch Copy(PartWatch watch) => new()
        {
            Id = watch.Id,
            SizeLeft = watch.SizeLeft,
            MovedAt = watch.MovedAt,
            TroubleSince = watch.TroubleSince,
            HasFailed = watch.HasFailed,
            Reason = watch.Reason,
            Refused = watch.Refused.ToList()
        };

        private static string KeyOf(QueueEntry entry) => entry.DownloadId ?? entry.Title ?? string.Empty;

        // Lidarr's own names for these start with "download".
        private static bool HasFailed(QueueEntry entry) =>
            Is(entry.Status, "failed") || Is(entry.TrackedState, "failed") || Is(entry.TrackedState, "failedPending") || Is(entry.TrackedState, "downloadFailed") || Is(entry.TrackedState, "downloadFailedPending");

        private static bool IsFlagged(QueueEntry entry) =>
            Is(entry.TrackedStatus, "warning") || Is(entry.TrackedStatus, "error") || Is(entry.Status, "warning") || Is(entry.TrackedState, "importBlocked") || Is(entry.TrackedState, "importFailed");

        private static bool IsWaitingItsTurn(QueueEntry entry) => Is(entry.Status, "queued") || Is(entry.Status, "delay");

        private static bool IsEvent(EpisodeHistoryEvent historyEvent, string type) => Is(historyEvent.EventType, type);

        private static bool Is(string value, string expected) => string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);

        private static string Clean(string message) => string.IsNullOrWhiteSpace(message) ? null : DiscordLimits.Truncate(message.Trim(), LongestReason);

        // What one check knows. QueueMovedAt: when anything the request downloads last moved.
        private record Look(Request Request, IReadOnlyList<QueueEntry> Queue, IReadOnlyList<EpisodeHistoryEvent> History, DateTime Now, DateTime QueueMovedAt)
        {
            // Before the parts were watched one by one, or before an import: nobody waits another half hour for that, and
            // nobody hears of it again.
            public bool WasInTroubleAlready { get; } = Request.FirstCheckDue || (Request.Watched == null && Request.Progress is DownloadProgress.Stalled or DownloadProgress.Failed);
        }
    }
}
