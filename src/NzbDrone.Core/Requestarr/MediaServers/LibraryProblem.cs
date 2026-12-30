using System;
using System.Collections.Generic;
using Requestarr.Core.Discord;
using Requestarr.Core.Lookalikes;
using Requestarr.Core.Remakes;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // A title an app has files of, to be looked for on the media server.
    public record KnownTitle(int BackendId, int ItemId, MediaServerTitle Title, string Folder, int FileCount, long Size)
    {
        // The app's name, as problems call it.
        public string App { get; init; }

        // Each file, read from the app only when it's needed; null when it can't be read now.
        public Func<IReadOnlyList<KnownFile>> Files { get; init; }

        // Every name the app knows it by.
        public IReadOnlyList<string> Names { get; init; } = Array.Empty<string>();

        public string Name => Requests.Titles.WithYear(Title.Title, Title.Year);

        public string FolderName => Folder[(Folder.LastIndexOf('/') + 1)..];

        // The folder the app keeps it in, with its other titles.
        public string Root => Folder[..Math.Max(Folder.LastIndexOf('/'), 0)];
    }

    // One of them, from the title's own folder down.
    public record KnownFile(string Path, long Size, DateTime? Added)
    {
        // The release it came in as, or its own name (LibraryFile.CameAs).
        public string CameAs { get; init; }
    }

    // What pressing the row's button does about a problem.
    public enum ProblemFix
    {
        // Nothing here can: the admin reads what to do.
        None,

        // The title's entry on the server gets this title's information.
        Change,
        Scan,

        // Files under another title go to their own.
        Move,
        Remove,
        Merge,

        // As Change, but nobody can tell whether the app is right: only for an admin who says so.
        ChangeAnyway
    }

    // Something the media server shows wrong, or doesn't show. Title: whose row it is, a title, an entry on the server or a
    // folder. Problem: what's wrong, in a sentence.
    public record LibraryProblem(ContentType Type, string Title, string Problem)
    {
        // What the app and the server each say, or why it's wrong.
        public string Says { get; init; }

        public ProblemFix Fix { get; init; }

        // What the button will do; what the admin can do when there's none.
        public string Plan { get; init; }

        // The app's title that putting it right goes by; 0 for entries that are no app's.
        public int BackendId { get; init; }
        public int ItemId { get; init; }

        // What's wrong is certain, so it can be put right without anyone asking.
        public bool IsCertain { get; init; } = true;

        // Entries that are no app's title: their library and their keys on the server; none when it's the library itself.
        public string Library { get; init; }
        public IReadOnlyList<string> Entries { get; init; } = Array.Empty<string>();

        // The title the server says it is instead: the files are asked which of the two they are.
        public MediaServerTitle Shown { get; init; }

        // The title's folder as the app has it, and the files it's about from there down: none for all of them.
        public string Folder { get; init; }
        public IReadOnlyList<string> Files { get; init; } = Array.Empty<string>();

        // The entry the server has them under: its name and its key there.
        public string ShownAs { get; init; }
        public string ShownKey { get; init; }

        // What the files said when they were asked: the answer, why, and what was found for each side. Null while they weren't.
        public FilesAnswer? Answer { get; init; }
        public string Why { get; init; }
        public IReadOnlyList<string> Sides { get; init; } = Array.Empty<string>();
    }

    // What's wrong, what each side says and what will be done about it, in as few words as say it. Server and app: their
    // names as the admin gave them.
    public class LibraryProblemText
    {
        private readonly string _server;
        private readonly ContentType _type;

        public LibraryProblemText(string server, ContentType type)
        {
            _server = server;
            _type = type;
        }

        public string Kind => KindOf(_type);

        public string StillListed => $"{_server} still lists it, but the file is gone.";

        public string Twice => $"{_server} has it twice.";

        public string WithoutDetails => $"{_server} shows it without any details.";

        public string Missing => $"Missing from {_server}.";

        public string ScanFolder => $"Have {_server} scan its folder.";

        public string RemoveEntry => $"Remove the empty entry from {_server}.";

        public string NotScanned => $"{_server} hasn't scanned its folder.";

        public string CannotSee => $"{_server} can't see its folder.";

        public string CannotRead => $"{_server} can't read the files in its folder.";

        public string DiskAway => $"Files {_server} had are gone. Is a disk away?";

        // An entry whose files are gone, in the folder of a title that's there.
        public string FolderHas(string title) => $"Its folder has {title} now.";

        public string NoAppHas => "No app has it.";

        public string FolderNotShared => $"This folder isn't in any {_server} {LibraryKind} library.";

        // As libraries are called: "your Plex music library".
        private string LibraryKind => _type switch
        {
            ContentType.Movie => "movie",
            ContentType.Music => "music",
            _ => "TV"
        };

        public static string KindOf(ContentType type) => type switch
        {
            ContentType.Movie => "movie",
            ContentType.Music => "artist",
            _ => "show"
        };

        // "Sonarr: MacGyver (1985). Plex: MacGyver (2016)."
        public string BothSay(string app, string appSays, string serverSays) => $"{app}: {appSays}. {_server}: {serverSays}.";

        // Two by one name are told apart by their years, when those differ.
        public string WrongTitle(MediaServerTitle title, MediaServerTitle shown) =>
            TitleNames.SameWords(title.Title, shown.Title) && (title.Year == shown.Year || shown.Year == null)
                ? $"{_server} shows a different {Kind} with the same name."
                : $"{_server} shows the wrong {Kind}.";

        // The server is right about the title, and its files aren't.
        public string AnothersFiles(int count) => _type switch
        {
            ContentType.Movie => "The file is another movie's.",
            ContentType.Music => $"{DiscordText.Plural(count, "album")} {(count == 1 ? "is" : "are")} another artist's.",
            _ => $"{Pieces(count)} {(count == 1 ? "is" : "are")} another show's."
        };

        public string UseReplace(int count) => $"Use /replace to get the right {(count == 1 ? "one" : "ones")}.";

        public string SwapIn(string app, string right, string wrong) => $"Add {right} in {app} and remove {wrong}.";

        public string MoveAlbums(string app, string right) => $"Add {right} in {app} and move those albums there.";

        public string ChangeTo(string title) => $"Change {_server} to {title}.";

        public string Move(int count, string title) => $"Move {Pieces(count)} to {title}.";

        public string Merge(int entries) => $"Put the {entries} entries together.";

        public string UnderAnother(int count) => $"{Pieces(count)} {(count == 1 ? "is" : "are")} under the wrong {Kind}.";

        public string PiecesMissing(int count) => $"{Pieces(count)} {(count == 1 ? "is" : "are")} missing from {_server}.";

        // "Lidarr has 212 tracks. Plex has 194."
        public string Counts(string app, int inApp, int onServer) => $"{app} has {Pieces(inApp)}. {_server} has {onServer}.";

        public string MissingFrom(int titles) => $"{titles} {(titles == 1 ? $"{Kind} is" : $"{Kind}s are")} missing from {_server}.";

        public string AddFolder(string folder) => $"Add {folder} to your {_server} {LibraryKind} library.";

        public string LetRead(string folder) => $"Check that {_server} can read {folder}.";

        public string BringDiskBack => $"Bring the disk back. If the files are really gone, empty the library's trash in {_server}.";

        private string Pieces(int count)
        {
            var piece = _type switch
            {
                ContentType.Movie => "file",
                ContentType.Music => "track",
                _ => "episode"
            };

            return $"{count} {piece}{(count == 1 ? null : "s")}";
        }
    }
}
