using System;
using System.Collections.Generic;
using NzbDrone.Core.Datastore;
using Requestarr.Core.Backends;

namespace Requestarr.Core.Requests
{
    // A library show whose episodes a request for another version replaces: how the show was, which cancelling puts back,
    // and when each season asked for was sent to be searched, as files from before that aren't the version.
    public class ReplacedShow : IEmbeddedDocument
    {
        public ShowMonitoring Before { get; set; }
        public Dictionary<int, DateTime> Searched { get; set; } = new();

        public void Search(IEnumerable<int> seasons, DateTime at)
        {
            foreach (var season in seasons)
            {
                Searched[season] = at;
            }
        }

        // A stored document's times are read back in local time.
        public DateTime? SearchedAt(int season) => Searched.TryGetValue(season, out var at) ? at.ToUniversalTime() : null;
    }
}
