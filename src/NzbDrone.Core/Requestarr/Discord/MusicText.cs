using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Music;
using Requestarr.Core.Requests;

namespace Requestarr.Core.Discord
{
    // What members and admins read about music requests: an artist, and its albums as a show has seasons.
    public static class MusicText
    {
        public const string AllAlbums = "All albums (including new releases)";
        public const string ChooseAlbumsLabel = "Choose albums";
        public const string ChooseAlbums = "Pick at least one album, or choose All albums.";
        public const string StepAlbums = "Choose albums";
        public const string AlbumsPlaceholder = "Pick the albums you want";
        public const string KindsPlaceholder = "Show another kind of release";
        public const string QualityPlaceholder = "Pick a quality";
        public const string PickAlbumsPrompt = "Pick the albums you want, then press Continue. Switch the kind to see the artist's other releases.";
        public const string InLibrary = "Some of this artist's albums are in the library already; you can ask for more.";
        public const string ListChanged = "The artist's album list changed since the card was shown, so nothing was requested. Pick the albums again.";
        public const string TooMany = "That's as many albums as one request can hold. Request these, then the others in a new request.";
        public const string PerArtist = "Quality is set for the whole artist: everyone who asks for this artist gets the same.";

        // A kind in the picker's kinds menu: "Live albums (12)".
        public static string KindOption(string kind, int count) => $"{FirstUpper(Plural(kind))} ({count})";

        // "live album" as "live albums": every kind ends in a word that takes an s.
        public static string Plural(string kind) => kind + "s";

        public static string KindHint(bool needsApproval) => needsApproval ? "Needs an admin's approval" : null;

        public static string QualityOption(string name, bool current) => current ? $"{name} (the artist's quality now)" : name;

        public static string QualityLine(string name) => $"**Quality:** {name}";

        public static string AlbumsLine(string albums) => $"**Albums:** {FirstUpper(albums)}";

        // Only the first letter raised: album titles and "EPs" keep their own capitals.
        private static string FirstUpper(string text) => string.IsNullOrEmpty(text) ? text : char.ToUpperInvariant(text[0]) + text[1..];

        public static string PageHint(int page, int pages) => $"Page {page + 1} of {pages} of this kind.";

        // What a music request asks for: all albums, or the albums by name.
        public static string Albums(Request request) => request.AllSeasons
            ? "all albums, including new releases"
            : Names(request.Albums.Where(a => request.Seasons.Contains(a.Key)).Select(a => a.Label).ToList());

        // The albums of a request that are there so far, by name where the request names them.
        public static string Available(Request request)
        {
            var keys = request.AvailableSeasons ?? new List<int>();
            var named = request.Albums.Where(a => keys.Contains(a.Key)).Select(a => a.Label).ToList();
            var others = keys.Count - named.Count;

            if (others > 0)
            {
                named.Add(DiscordText.Plural(others, named.Any() ? "other album" : "album"));
            }

            return named.Any() ? Names(named) : "nothing yet";
        }

        // Picked albums in the picker and the confirmation: "OK Computer (1997) and Kid A (2000)".
        public static string Picked(IEnumerable<MusicAlbum> albums) => Names(albums.Select(a => a.Label).ToList());

        // An album in the picker's albums menu: its title, and its year and kind under it.
        public static string AlbumHint(MusicAlbum album) => album.Year.HasValue ? $"{album.Year} · {ReleaseKinds.KindOf(album)}" : ReleaseKinds.KindOf(album);

        // At most five names, then how many more.
        private static string Names(IReadOnlyList<string> names)
        {
            const int Shown = 5;

            if (names.Count == 0)
            {
                return "no albums";
            }

            var listed = names.Take(Shown).ToList();

            if (names.Count > Shown)
            {
                listed.Add($"{names.Count - Shown} more");
            }

            return listed.Count == 1 ? listed[0] : $"{string.Join(", ", listed.Take(listed.Count - 1))} and {listed[^1]}";
        }
    }
}
