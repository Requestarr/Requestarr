using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using NLog;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Lookalikes;
using Requestarr.Core.Remakes;
using Requestarr.Core.Requests;

namespace Requestarr.Core.MediaServers
{
    // The other title a file is of, and the app that has it: none for one that only the name of its folder tells.
    public record FileOwner(MediaServerTitle Title, int BackendId = 0, int ItemId = 0)
    {
        // An app can't be asked now, so it can be anyone's.
        public static readonly FileOwner Unknown = new((MediaServerTitle)null);

        // Its folder, as the app has it.
        public string Folder { get; init; }

        public bool IsAnApps => BackendId > 0;

        public string Name => Title == null ? null : Titles.WithYear(Title.Title, Title.Year);
    }

    // Files a media server has under a title can be another one's. Whose they are is asked of the apps, by the folders they
    // keep their titles in.
    public interface IFileOwners
    {
        // The order, with all that's known of other titles' files. The apps are only asked once it matters.
        MediaServerFixOrder Knowing(MediaServerFixOrder order);
    }

    public class FileOwners : IFileOwners
    {
        // Two titles this close together can be one, listed a year apart.
        private const int YearsApart = 2;

        // "Harry Potter (2026)", with anything an app adds after it.
        private static readonly Regex NamedWithYear = new(@"^(?<title>.+?) \((?<year>(?:19|20)\d\d)\)", RegexOptions.Compiled);

        private readonly IBackendService _backends;
        private readonly IRemakeCheck _remakes;
        private readonly Logger _logger;

        public FileOwners(IBackendService backends, IRemakeCheck remakes, Logger logger)
        {
            _backends = backends;
            _remakes = remakes;
            _logger = logger;
        }

        public MediaServerFixOrder Knowing(MediaServerFixOrder order)
        {
            var folders = new Lazy<ILookup<string, FileOwner>>(() => FoldersOfOthers(order.Title));

            return order with
            {
                OwnerOf = file => folders.Value == null ? FileOwner.Unknown : AppsOwner(folders.Value, file) ?? NamedOwner(order.Title, file),
                MayGiveBack = (owner, files) => IsTheOwners(owner, order.Title, files)
            };
        }

        // Null when an app can't be asked.
        private ILookup<string, FileOwner> FoldersOfOthers(MediaServerTitle title)
        {
            try
            {
                return _backends.All().Where(b => b.Enable && DiscordText.TypeOf(b) == title.Type)
                    .SelectMany(b => _backends.ApiFor(b).GetPlacesAsync(b.Config).GetAwaiter().GetResult().Where(p => p.Path != null)
                        .Select(p => new FileOwner(MediaServerTitles.Of(title.Type, p.Title), b.Id, p.Title.Id) { Folder = MediaServerTitles.FolderOf(p.Path) }))
                    .Where(o => !IsSameTitle(o.Title, title))
                    .ToLookup(o => PlexShelf.NameOf(o.Folder), SamePath.Comparer);
            }
            catch (BackendException ex)
            {
                _logger.Debug(ex, "Whose files are whose can't be told now");
                return null;
            }
        }

        // The app's title whose folder is most like where the file is. Two as much like it can't be told apart.
        private static FileOwner AppsOwner(ILookup<string, FileOwner> folders, string file)
        {
            var owners = file.Split('/').SelectMany(name => folders[name]).Select(o => (Owner: o, Alike: AlikeTo(file, o.Folder))).ToList();

            if (owners.Count == 0)
            {
                return null;
            }

            var most = owners.Max(o => o.Alike);
            var best = owners.Where(o => o.Alike == most).Select(o => o.Owner).ToList();

            return best.TrueForAll(o => IsSameTitle(o.Title, best[0].Title)) ? best[0] : FileOwner.Unknown;
        }

        // How many folders are named as the app's own, from the title's up.
        private static int AlikeTo(string file, string folder)
        {
            var name = PlexShelf.NameOf(folder);
            var above = file.Split('/').Reverse().SkipWhile(part => !SamePath.Is(part, name));

            return above.Zip(folder.Split('/').Reverse()).TakeWhile(p => SamePath.Is(p.First, p.Second)).Count();
        }

        // For a file no app has: its folder is named with a year that's plainly not this title's, or the file itself is named
        // as another title whose name begins the same.
        public static FileOwner NamedOwner(MediaServerTitle title, string file) => (ByFolder(title, file) ?? ByName(title, PlexShelf.NameOf(file))) is { } named
            ? new FileOwner(new MediaServerTitle(title.Type, named.Title, named.Year, Array.Empty<string>()))
            : null;

        private static (string Title, int? Year)? ByFolder(MediaServerTitle title, string file) => file.Split('/')[..^1].Reverse().Select(name => NamedWithYear.Match(name))
            .Where(m => m.Success).Select(m => (Title: m.Groups["title"].Value, Year: int.Parse(m.Groups["year"].Value, CultureInfo.InvariantCulture)))
            .Where(named => TitleNames.YearOf(title.Title, title.Year) is { } year && Math.Abs(named.Year - year) >= YearsApart)
            .Select(named => ((string Title, int? Year)?)(named.Title, named.Year)).FirstOrDefault();

        private static (string Title, int? Year)? ByName(MediaServerTitle title, string name) =>
            TitleNames.OtherIn(name, title.Title, title.Year, out var year) is { } other ? (CultureInfo.InvariantCulture.TextInfo.ToTitleCase(other), year) : null;

        private static bool IsSameTitle(MediaServerTitle one, MediaServerTitle other) => one.Ids.Intersect(other.Ids).Any();

        // The files themselves have to agree that they're what their folder says.
        private bool IsTheOwners(FileOwner owner, MediaServerTitle shown, IReadOnlyList<string> files) =>
            owner.IsAnApps && _backends.Find(owner.BackendId) is { } instance &&
            _remakes.IsAppsAsync(instance, shown.Type, owner.ItemId, shown, files.Select(f => InFolder(owner, f)).ToList()).GetAwaiter().GetResult();

        // From the title's own folder down, as the app names it.
        private static string InFolder(FileOwner owner, string file)
        {
            var parts = file.Split('/');
            var name = PlexShelf.NameOf(owner.Folder);

            return string.Join('/', parts.Skip(Array.FindLastIndex(parts, p => SamePath.Is(p, name)) + 1).Prepend(name));
        }
    }
}
