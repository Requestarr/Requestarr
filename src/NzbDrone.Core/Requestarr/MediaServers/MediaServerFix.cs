using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        LeftOut = 16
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

        public static MediaServerFixStep Doing(MediaServerFixActions action) => new(MediaServerFixState.Working) { Did = action };
    }

    // What's to be put right: the title, its folder as the app has it, and its files from that folder down.
    public record MediaServerFixOrder(MediaServerTitle Title, string Folder, IReadOnlyList<string> Files, MediaServerFixActions Done)
    {
        // One episode, movie or track, rather than everything the title has.
        public bool IsOnePiece { get; init; }

        public string FolderName => Folder[(Folder.LastIndexOf('/') + 1)..];

        public bool Has(MediaServerFixActions action) => Done.HasFlag(action);
    }

    // Who a fix is for: they hear how it went.
    public enum MediaServerFixFor
    {
        // UserId asked with /replace, and hears in their channel.
        Member,

        // An admin asked on a request's page, and reads it there.
        WebApp,

        // A new copy came in after /replace: only the admins hear, and only when it doesn't show up.
        Replacement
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
        public bool IsOnePiece { get; set; }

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

        public bool IsOpen => Finished == null;

        public MediaServerFixOrder Order => new(new MediaServerTitle(ContentType, Title, Year, Ids), Folder, Files, Done) { IsOnePiece = IsOnePiece };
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
            new (string Site, string Id)[] { ("tvdb", item.TvdbId?.ToString()), ("tmdb", item.TmdbId?.ToString()), ("imdb", item.ImdbId), ("mbid", item.MusicBrainzId) }
                .Where(known => !string.IsNullOrEmpty(known.Id)).Select(known => $"{known.Site}://{known.Id}").ToList());

        // From the title's own folder down: the server can have the library at another place. Null for a file that isn't in
        // it: the app was told of another folder and the file not moved yet.
        public static string InLibrary(string titleFolder, string file)
        {
            var folder = titleFolder.Replace('\\', '/').TrimEnd('/');
            var path = file.Replace('\\', '/');

            return path.StartsWith($"{folder}/", StringComparison.Ordinal) ? $"{Path.GetFileName(folder)}{path[folder.Length..]}" : null;
        }
    }
}
