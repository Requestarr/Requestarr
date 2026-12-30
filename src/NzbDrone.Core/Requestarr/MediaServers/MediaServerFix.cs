using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Backends;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // What's been done to put a title right, so nothing is done twice while the server works on it.
    [Flags]
    public enum MediaServerFixActions
    {
        None = 0,
        Scanned = 1,
        Split = 2,
        Matched = 4,
        Refreshed = 8,

        // Files that are gone or not taken aren't waited for any more: the others are put right.
        LeftOut = 16,

        // Entries of the title itself, there more than once, were put together.
        Merged = 32,

        // Another title's files under this one's entry: it was split, and they were given back.
        Parted = 64,
        Sent = 128
    }

    public enum ClearedKind
    {
        // Another title's entry that had only this title's files.
        Wrong,

        // Another title's entry that keeps files of its own.
        Shared,

        // A second entry of the title itself.
        Twin,

        // Another title, whose files were under this one's entry and are back under its own.
        Returned
    }

    // An entry on the server that a title's files were wrongly under, by its name there.
    public record ClearedEntry(string Name, ClearedKind Kind)
    {
        // One that keeps files of its own, as it was: split apart, those are put together again.
        public string Library { get; init; }
        public string Guid { get; init; }
        public string Edition { get; init; }
        public IReadOnlyList<string> Files { get; init; } = Array.Empty<string>();
    }

    public enum MediaServerFixState
    {
        // Something was just asked of the server.
        Working,

        // Every file is there, playable, with the title's own information.
        Right,

        // A file is gone, can't be read, or isn't taken.
        BadFile,

        // The same for some of its files; the others are right.
        SomeBad,

        // The server doesn't have the title's folder, or won't show its information.
        NotShown
    }

    // One look at a title being put right. Problem: why it isn't right, in the admin's words.
    public record MediaServerFixStep(MediaServerFixState State, string Problem = null)
    {
        public MediaServerFixActions Did { get; init; }

        // The server is still reading its libraries, so what it shows can change by itself.
        public bool IsBusy { get; init; }

        // A bad file isn't all there is: the others can still be put right.
        public bool HasRest { get; init; }

        // The entries found that have to go, or to let go of the title's files.
        public IReadOnlyList<ClearedEntry> Found { get; init; } = Array.Empty<ClearedEntry>();

        // The names of those still wrong; null when it didn't come to looking at them.
        public IReadOnlyList<string> Left { get; init; }

        public static MediaServerFixStep Doing(MediaServerFixActions action) => new(MediaServerFixState.Working) { Did = action };
    }

    // What the server shows for a title. Shown as another: As is that title's name, null for an entry without details. Holds
    // another's: As is whose, null while that can't be told.
    public record MediaServerLook(ShownState State, string As = null, int Missing = 0)
    {
        // The title's files that are missing or under the other title, from the title's own folder down; the other's, where the
        // server has them.
        [JsonIgnore]
        public IReadOnlyList<string> Files { get; init; } = Array.Empty<string>();
    }

    // What a look at a title settles. Gone: it has left the library, or its files have.
    public enum TitleNow
    {
        Unsure,
        Wrong,
        Right,
        Gone,

        // The server has it right, but its files could be another title's.
        FilesUnsure
    }

    public enum ShownState
    {
        Right,

        // Some of its files, or all of them.
        SomeMissing,
        Missing,
        AsAnother,

        // Its own files are right, and another title's are under it too.
        HoldsAnothers
    }

    // What's to be put right: the title, its folder as the app has it, and its files from that folder down.
    public record MediaServerFixOrder(MediaServerTitle Title, string Folder, IReadOnlyList<string> Files, MediaServerFixActions Done)
    {
        // One episode, movie or track, rather than everything the title has.
        public bool IsOnePiece { get; init; }

        // The title's other files, when only some of them were picked.
        public IReadOnlyList<string> Rest { get; init; } = Array.Empty<string>();

        // Nobody said it's wrong: the server's own look at it is all there is to go by.
        public bool IsUnasked { get; init; }

        // A new copy only has to be scanned in: whatever else is wrong with the title is left as it is.
        public bool IsOnlyScanned { get; init; }

        // What was found on the way so far.
        public IReadOnlyList<ClearedEntry> Found { get; init; } = Array.Empty<ClearedEntry>();

        // The other title a file on the server is of; null when nothing says it's another's.
        public Func<string, FileOwner> OwnerOf { get; init; } = _ => null;

        // Whether those files may go to their owner: only when they are what their folder says.
        public Func<FileOwner, IReadOnlyList<string>, bool> MayGiveBack { get; init; } = (_, _) => false;

        // Whether an entry shown as another title may become this one: that title, and this one's files there. Changing it is
        // only right when the files are this title's.
        public Func<MediaServerTitle, IReadOnlyList<string>, bool> MayChange { get; init; } = (_, _) => true;

        // Entries that are no app's title, to be cleared: their library and their keys there. The title has no files then.
        public string Library { get; init; }
        public IReadOnlyList<string> Entries { get; init; } = Array.Empty<string>();

        public string FolderName => Folder[(Folder.LastIndexOf('/') + 1)..];

        public bool Has(MediaServerFixActions action) => Done.HasFlag(action);
    }

    // Who a fix is for: they hear how it went.
    public enum MediaServerFixFor
    {
        // UserId asked with /repair, and hears in their channel (Repair, RepairEndedEvent).
        Member,

        // An admin asked on a request's page, and reads it there.
        WebApp,

        // A new copy came in after /replace: the server scans its folder until it's there. That's all, and nobody hears of it.
        Replacement,

        // A row of the server's problems: the row says how it went.
        Problem,

        // What a corrected match or a replaced file left behind is cleared. Only the admins hear, and only when it stays wrong.
        Tidy
    }

    // A title being put right on a media server, kept so a restart doesn't lose it.
    public class MediaServerFix : ModelBase
    {
        public int ServerId { get; set; }
        public MediaServerFixFor For { get; set; }
        public int? UserId { get; set; }

        public ContentType ContentType { get; set; }
        public int BackendId { get; set; }
        public int ItemId { get; set; }

        // As it's told: "Harry Potter (2026) S1E1".
        public string Label { get; set; }

        public string Title { get; set; }
        public int? Year { get; set; }
        public List<string> Ids { get; set; } = new();
        public string Folder { get; set; }
        public List<string> Files { get; set; } = new();
        public List<string> Rest { get; set; } = new();
        public bool IsOnePiece { get; set; }

        // For entries that are no app's title (MediaServerFixOrder).
        public string Library { get; set; }
        public List<string> Entries { get; set; } = new();

        // What was under the wrong entry, or there twice: named in the answer.
        public List<ClearedEntry> Found { get; set; } = new();

        // What the member who asked said, and what was wrong then.
        public Repair Repair { get; set; }

        public MediaServerFixActions Done { get; set; }
        public DateTime Asked { get; set; }

        // When the server was last asked for something.
        public DateTime Changed { get; set; }

        // Whoever asked was told it's taking a while.
        public bool Told { get; set; }
        public DateTime? Finished { get; set; }
        public bool Succeeded { get; set; }

        // The last thing said about it.
        public string Message { get; set; }

        // Why it isn't right, in the admins' words.
        public string Reason { get; set; }

        // The server or the app couldn't be asked, so nothing was tried.
        public bool Unreached { get; set; }

        public bool IsOpen => Finished == null;

        // Nobody waits for it: each minute's check takes a look.
        public bool IsUnasked => For is MediaServerFixFor.Replacement or MediaServerFixFor.Tidy;

        public MediaServerFixOrder Order => new(new MediaServerTitle(ContentType, Title, Year, Ids), Folder, Files, Done)
        {
            IsOnePiece = IsOnePiece,
            Rest = Rest,
            IsOnlyScanned = For == MediaServerFixFor.Replacement,
            IsUnasked = IsUnasked || For == MediaServerFixFor.Problem,
            Found = Found,
            Library = Library,
            Entries = Entries
        };
    }

    public interface IMediaServerFixRepository : IBasicRepository<MediaServerFix>
    {
    }

    public class MediaServerFixRepository : BasicRepository<MediaServerFix>, IMediaServerFixRepository
    {
        public MediaServerFixRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }
    }

    // An app's title as a media server is asked about it.
    public static class MediaServerTitles
    {
        public static MediaServerTitle Of(ContentType type, MediaLookupResult item) => new(
            type,
            item.Title,
            item.Year,
            Ids(item.TvdbId, item.TmdbId, item.ImdbId, item.MusicBrainzId));

        public static MediaServerTitle Of(ContentType type, LibraryTitle item) => new(
            type,
            item.Title,
            item.Year,
            Ids(item.TvdbId, item.TmdbId, item.ImdbId, item.MusicBrainzId));

        // An app says 0 for an ID it doesn't know.
        private static List<string> Ids(int? tvdb, int? tmdb, string imdb, string musicBrainz) =>
            new (string Site, string Id)[] { ("tvdb", tvdb is > 0 ? $"{tvdb}" : null), ("tmdb", tmdb is > 0 ? $"{tmdb}" : null), ("imdb", imdb), ("mbid", musicBrainz) }
                .Where(known => !string.IsNullOrEmpty(known.Id)).Select(known => $"{known.Site}://{known.Id}").ToList();

        // With "/" between folders and none at the end.
        public static string FolderOf(string path) => path.Replace('\\', '/').TrimEnd('/');

        public static List<string> InLibrary(string titleFolder, IEnumerable<LibraryFile> files) =>
            files.Where(f => f.Path != null).Select(f => InLibrary(titleFolder, f.Path)).Where(f => f != null).ToList();

        // From the title's own folder down: the server can have the library at another place. Null for a file that isn't in
        // it: the app was told of another folder and the file not moved yet.
        public static string InLibrary(string titleFolder, string file)
        {
            var folder = FolderOf(titleFolder);
            var path = file.Replace('\\', '/');

            return path.StartsWith($"{folder}/", StringComparison.Ordinal) ? $"{Path.GetFileName(folder)}{path[folder.Length..]}" : null;
        }
    }
}
