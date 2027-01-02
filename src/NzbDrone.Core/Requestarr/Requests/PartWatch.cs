using System;
using System.Collections.Generic;
using NzbDrone.Core.Datastore;

namespace Requestarr.Core.Requests
{
    // A movie, episode or album a request still misses, and how its downloads went so far (Availability.DownloadJudge). Kept
    // with the request, so a restart neither forgets a trouble that's due nor tells of one twice.
    public class PartWatch : IEmbeddedDocument
    {
        private DateTime? _movedAt;
        private DateTime? _troubleSince;

        // Its number in its app.
        public int Id { get; set; }

        // What its card calls it: "S1E3", or an album's title.
        public string Label { get; set; }

        // What its downloads on their way still have to get, and since when that hasn't changed. Null with none on its way.
        public long? SizeLeft { get; set; }

        // A stored document's times are read back in local time.
        public DateTime? MovedAt
        {
            get => _movedAt;
            set => _movedAt = value?.ToUniversalTime();
        }

        // Since when nothing that could bring it in is on its way, and what became of the last download.
        public DateTime? TroubleSince
        {
            get => _troubleSince;
            set => _troubleSince = value?.ToUniversalTime();
        }

        public bool HasFailed { get; set; }
        public string Reason { get; set; }

        // It has waited long enough for another download: out of options.
        public bool IsInTrouble { get; set; }

        // The downloads its app refused or called failed.
        public List<RefusedDownload> Refused { get; set; } = new();
    }

    // Download: its ID in the app, or its release's name. SizeLeft: what it still had to get when it was refused. (A list, as
    // a stored dictionary's keys change their case.)
    public class RefusedDownload
    {
        public string Download { get; set; }
        public long SizeLeft { get; set; }
    }
}
