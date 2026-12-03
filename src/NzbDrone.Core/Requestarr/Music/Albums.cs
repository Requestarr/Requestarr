using System;
using System.Collections.Generic;
using NzbDrone.Core.Datastore;

namespace Requestarr.Core.Music
{
    // An album in an artist's discography as MusicBrainz lists it (through Lidarr's metadata server): its MusicBrainz ID,
    // title, release date and kind (Lidarr's primary type, secondary types and release statuses).
    public record MusicAlbum(string ForeignId, string Title, DateTime? Released, string PrimaryType, IReadOnlyList<string> SecondaryTypes, IReadOnlyList<string> Statuses)
    {
        public int? Year => Released?.Year;

        public string Label => Year.HasValue ? $"{Title} ({Year})" : Title;
    }

    // An album a music request asked for: its number (MusicKeys), MusicBrainz ID, title, year and kind in words, and whether
    // its kind is outside the server's default kinds (so it needed an admin's approval). Kept on the request so its cards
    // can name it without asking Lidarr.
    public class RequestAlbum : IEmbeddedDocument
    {
        public int Key { get; set; }
        public string ForeignId { get; set; }
        public string Title { get; set; }
        public int? Year { get; set; }
        public string Kind { get; set; }
        public bool Extra { get; set; }

        public string Label => Year.HasValue ? $"{Title} ({Year})" : Title;
    }
}
