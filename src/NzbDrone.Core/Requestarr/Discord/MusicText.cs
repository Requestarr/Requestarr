using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Music;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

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

        // Why a music request waits for an admin when it asks for albums of a kind outside the server's default ones, after
        // the lead given: "Live albums need an admin's approval here." Nothing for any other request.
        public static string OutsideDefaultNote(Request request, string lead)
        {
            var kinds = request.ContentType == ContentType.Music
                ? request.Albums.Where(a => a.Extra && request.Seasons.Contains(a.Key)).Select(a => Plural(a.Kind)).Distinct().ToList()
                : new List<string>();

            return kinds.Any() ? $"{lead}{FirstUpper(Names(kinds))} need an admin's approval here." : string.Empty;
        }

        // Switching an artist's quality: a higher one goes ahead, a lower one waits for an admin and says what it costs.
        public const string SwitchQualityLabel = "Switch quality";
        public const string AskQualityLabel = "Ask an admin";
        public const string QualityGone = "That quality isn't there any more. Pick another.";
        public const string QualityAskNotFound = "That ask to switch an artist's quality is gone.";

        public static string HigherQuality(string name) =>
            $"**{name}** is higher than the artist has now: it switches without approval, its files are replaced with better ones as they're found, and everyone on the artist is told.";

        public static IEnumerable<string> LowerQualityWarnings(string name) => new[]
        {
            $"**{name}** is lower than the artist has now, so an admin has to approve it. If they do:",
            "• everyone who follows this artist gets the lower quality too;",
            "• the artist's current files are deleted to free their space, and downloaded again;",
            "• going back up later means downloading everything again."
        };

        public static string QualityAskWaiting(string name, string by) => $"{by} asked to switch the artist to **{name}**; an admin is deciding.";

        public static string QualityAlreadySet(string artist, string name) => $"{artist} is already **{name}**.";

        public static string QualitySameRank(string artist, string name, string current) =>
            $"**{name}** is the same quality as {artist}'s **{current}**, so nothing changes.";

        public static string NotInLibraryYet(string artist) => $"{artist} isn't in the library yet, so it gets the quality chosen on its request.";

        public static string QualityAsked(string artist, string name) =>
            $"Asked the admins to switch {artist} to **{name}**. You'll hear here when they decide.";

        public static string QualityAskAlreadyWaiting(string artist, string name) =>
            $"An admin is already deciding on switching {artist} to **{name}**.";

        public static string QualityAskAlreadyDecided(QualitySwitch ask) =>
            $"The ask to switch {ask.Title} to **{ask.QualityName}** was already {ask.Status.ToString().ToLowerInvariant()}.";

        // The ask's card in the admin channel, and the walk's line for it.
        public static string QualityAskCard(QualitySwitch ask, string asker, string instance) =>
            $"🎚️ **Quality switch** · {asker} asks to switch {ask.Title} on {instance} from {ask.FromName} to **{ask.QualityName}**, a lower quality. " +
            "If you approve, everyone on the artist gets it, its current files are deleted to free their space and downloaded again, and going back up means downloading everything again.";

        public static string QualityAskDecidedCard(QualitySwitch ask, string asker, string by) => ask.Status switch
        {
            QualitySwitchStatus.Approved => $"✅ **Switched** · {ask.Title} is now **{ask.QualityName}**, as {asker} asked · by {by}",
            QualitySwitchStatus.Denied => $"⛔ **Not switched** · {asker}'s ask to switch {ask.Title} to **{ask.QualityName}** was denied · by {by}",
            _ => $"⏹️ **Closed** · {asker}'s ask to switch {ask.Title} to **{ask.QualityName}** ended with its request"
        };

        public static string QualityAskWaitingSince(QualitySwitch ask, string asker, string instance) =>
            $"{asker} asks to switch {ask.Title} on {instance} from {ask.FromName} to **{ask.QualityName}**, since {DiscordText.DiscordTimestamp(ask.Asked)}.";

        // What whoever switched is told.
        public static string QualitySwitched(string artist, string name, string instance) =>
            $"{artist} on {instance} is now **{name}**. Everyone on it was told.";

        public static string QualityAskDenied(QualitySwitch ask, string asker) =>
            $"{ask.Title} stays {ask.FromName}. {asker} was told their ask to switch it to **{ask.QualityName}** was denied.";

        public static string QualityKept(string artist, string name) => $"{artist} will go in as **{name}** when its request is sent.";

        // What members are told: everyone on the artist, and whoever asked.
        public static string QualityRaisedNote(string name) => $"🎚️ The artist is now **{name}**: its files will be replaced with better ones as they're found.";

        public static string QualityRaisedNotice(string artist, string name) => $"🎚️ {artist} is now **{name}**: its files will be replaced with better ones as they're found.";

        public static string QualityLoweredNote(string name) => $"🎚️ The artist is now **{name}**, a lower quality: its files were deleted and are being downloaded again.";

        public static string QualityLoweredNotice(string artist, string name) =>
            $"🎚️ {artist} is now **{name}**, a lower quality: its files were deleted and are being downloaded again.";

        public static string QualityAskDeniedNotice(string artist, string name) => $"An admin decided {artist} stays as it is, so it won't switch to **{name}**.";

        public static string QualityAskClosedNotice(string artist, string name) =>
            $"Your ask to switch {artist} to **{name}** is closed: its request ended before an admin decided.";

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
