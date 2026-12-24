using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Library
{
    // A title in a connection's library, as a member picks it for /replace or /upgrade.
    public record LibraryPick(BackendInstance Instance, LibraryTitle Title)
    {
        public string Label => Titles.WithYear(Title.Title, Title.Year);
    }

    // A picked title: its kind, its connection and its ID there.
    public record LibraryKey(ContentType Type, int BackendId, int ItemId);

    // The title option /replace, /upgrade and /subtitles share: titles from the whole library, every kind the caller can use, each
    // marked with its kind and picked as "{connection}:{title}". Admins use every kind with a connection; members the
    // kinds their access allows.
    public interface ILibraryPicker
    {
        // Access not off (any kind for an admin), and a connection for the type that has connected at least once, as
        // /request offers types.
        bool CanUse(RequestarrUser user, bool admin, ContentType type);

        // Titles matching what's typed, at most a menu's worth; withFiles: only titles that have something downloaded. Of: only these
        // kinds (null: every kind).
        Task<IReadOnlyList<InteractionChoice>> TitleChoicesAsync(RequestarrUser user, bool admin, string typed, bool withFiles, IReadOnlyCollection<ContentType> of = null);

        // A title option's value as a title on a connection that's there: its kind, connection and ID. Null for anything
        // typed by hand.
        LibraryKey TitleOf(string value);
    }

    public class LibraryPicker : ILibraryPicker
    {
        private readonly IBackendService _backends;
        private readonly IUserMediaAccessRepository _access;
        private readonly Logger _logger;

        public LibraryPicker(IBackendService backends, IUserMediaAccessRepository access, Logger logger)
        {
            _backends = backends;
            _access = access;
            _logger = logger;
        }

        public bool CanUse(RequestarrUser user, bool admin, ContentType type) =>
            ContentTypes.IsOffered(type) && _backends.EverConnected(type) &&
            (admin || (_access.GetForUser(user.Id).FirstOrDefault(a => a.ContentType == type)?.State ?? _backends.DefaultAccess(type)) != AccessState.Off);

        public async Task<IReadOnlyList<InteractionChoice>> TitleChoicesAsync(RequestarrUser user, bool admin, string typed, bool withFiles, IReadOnlyCollection<ContentType> of = null)
        {
            var term = (typed ?? string.Empty).Trim();
            var found = new List<LibraryPick>();
            var types = ContentTypes.Offered.Where(t => (of == null || of.Contains(t)) && CanUse(user, admin, t)).Select(BackendImplementations.ForContentType).ToHashSet();

            foreach (var instance in _backends.All().Where(b => b.Enable && b.EverConnected && types.Contains(b.Implementation)))
            {
                try
                {
                    var library = await _backends.ApiFor(instance).GetLibraryAsync(instance.Config);
                    found.AddRange(library.Where(t => (!withFiles || t.HasFile || t.SeasonsWithFiles.Any()) && t.Title?.Contains(term, StringComparison.OrdinalIgnoreCase) == true)
                        .Select(t => new LibraryPick(instance, t)));
                }
                catch (BackendException ex)
                {
                    _logger.Debug(ex, "Searching {0}'s library failed", instance.Name);
                }
            }

            var picks = found.OrderBy(p => p.Label, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Instance.Name).Take(DiscordLimits.ChoicesPerMenu).ToList();

            // The same kind of title can be on two connections: then each says which.
            var several = picks.GroupBy(p => p.Instance.Implementation).Any(g => g.Select(p => p.Instance.Id).Distinct().Count() > 1);

            return picks.Select(p => new InteractionChoice(DiscordLimits.Truncate(Name(p, several), DiscordLimits.OptionLabelLength), $"{p.Instance.Id}:{p.Title.Id}")).ToList();
        }

        public LibraryKey TitleOf(string value)
        {
            var parts = value?.Split(':');

            if (parts is not { Length: 2 } || !int.TryParse(parts[0], out var backendId) || !int.TryParse(parts[1], out var itemId))
            {
                return null;
            }

            if (_backends.Find(backendId) is not { Enable: true } instance)
            {
                return null;
            }

            var type = DiscordText.TypeOf(instance);
            return BackendImplementations.ForContentType(type) == instance.Implementation ? new LibraryKey(type, backendId, itemId) : null;
        }

        private static string Name(LibraryPick pick, bool several) =>
            $"{pick.Label}{DiscordText.Dot}{DiscordText.KindWord(DiscordText.TypeOf(pick.Instance))}{(several ? DiscordText.Dot + pick.Instance.Name : string.Empty)}";
    }
}
