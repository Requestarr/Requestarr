using System;
using System.Collections.Generic;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // A title an app has files of, to be looked for on the media server.
    public record KnownTitle(int BackendId, int ItemId, MediaServerTitle Title, string Folder, int FileCount, long Size)
    {
        // Each file, read from the app only when it's needed; null when it can't be read now.
        public Func<IReadOnlyList<KnownFile>> Files { get; init; }

        public string FolderName => Folder[(Folder.LastIndexOf('/') + 1)..];

        // The folder the app keeps it in, with its other titles.
        public string Root => Folder[..Math.Max(Folder.LastIndexOf('/'), 0)];
    }

    // One of them, from the title's own folder down.
    public record KnownFile(string Path, long Size, DateTime? Added);

    // Something the media server shows wrong, or doesn't show. Title: whose row it is, a title or an entry on the server.
    public record LibraryProblem(ContentType Type, string Title, string Problem)
    {
        // The app's title that putting it right goes by; 0 for entries that are no app's.
        public int BackendId { get; init; }
        public int ItemId { get; init; }

        // What's wrong is certain, so it can be put right without anyone asking.
        public bool IsCertain { get; init; } = true;

        // Entries that are no app's title: their library and their keys on the server; none when it's the library itself.
        public string Library { get; init; }
        public IReadOnlyList<string> Entries { get; init; } = Array.Empty<string>();
    }

    // What's wrong, in a few words.
    public static class LibraryProblemText
    {
        public const string NoDetails = "Shown without any details";
        public const string DiskAway = "Files are missing. Is a disk away?";

        public static string ShownAs(string entry) => $"Shown as {entry}";

        public static string Under(string piece, string entry) => $"{piece} is under {entry}";

        public static string ManyUnder(int count, string entry) => $"{count} episodes are under {entry}";

        public static string NotThere(string server) => $"Not in {server}";

        public static string PieceNotThere(string piece, string server) => $"{piece} isn't in {server}";

        public static string ManyNotThere(int count, ContentType type, string server) => $"{count} {(type == ContentType.Music ? "tracks" : "episodes")} aren't in {server}";

        public static string Gone(string server) => $"In {server}, but its file is gone";

        public static string Twice(string server) => $"In {server} twice";

        public static string Episode(int? season, int number, bool isOneSeason) => isOneSeason ? $"Episode {number}" : $"S{season ?? 1}E{number}";

        public static string OnePiece(ContentType type) => type == ContentType.Music ? "1 track" : "1 episode";
    }
}
