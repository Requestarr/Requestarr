using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Library
{
    // A title in a connection's library, as a member picks it for /replace, /upgrade or /repair.
    public record LibraryPick(BackendInstance Instance, LibraryTitle Title)
    {
        public ContentType Type => DiscordText.TypeOf(Instance);

        public LibraryKey Key => new(Type, Instance.Id, Title.Id);

        // As lists and cards name it: "Harry Potter (2026) · show".
        public string Label => DiscordText.TitleAndKind(Titles.WithYear(Title.Title, Title.Year), Type);
    }

    // A picked title: its kind, its connection and its ID there.
    public record LibraryKey(ContentType Type, int BackendId, int ItemId);

    // The title option /replace, /upgrade, /repair and /subtitles share: titles from the whole library, every kind the caller
    // can use, each marked with its kind and picked as "{connection}:{title}". Admins use every kind with a connection; members the
    // kinds their access allows.
    public interface ILibraryPicker
    {
        // Access not off (any kind for an admin), and a connection for the type that has connected at least once, as
        // /request offers types.
        bool CanUse(RequestarrUser user, bool admin, ContentType type);

        // Titles matching what's typed, at most a menu's worth and every kind that matches among them: the ones called exactly
        // that, then the ones that start with it, then the rest. withFiles: only titles that have something downloaded.
        // Of: only these kinds (null: every kind).
        Task<IReadOnlyList<InteractionChoice>> TitleChoicesAsync(RequestarrUser user, bool admin, string typed, bool withFiles, IReadOnlyCollection<ContentType> of = null);

        // The same for a title sent without picking one, from the apps' libraries as they are now.
        Task<IReadOnlyList<InteractionChoice>> TitlesSentAsync(RequestarrUser user, bool admin, string typed, bool withFiles, IReadOnlyCollection<ContentType> of = null);

        // A title option's value as a title on a connection that's there: its kind, connection and ID. Null for anything
        // typed by hand.
        LibraryKey TitleOf(string value);
    }

    public class LibraryPicker : ILibraryPicker
    {
        private readonly IBackendService _backends;
        private readonly IUserMediaAccessRepository _access;
        private readonly ILibraryTitles _titles;

        public LibraryPicker(IBackendService backends, IUserMediaAccessRepository access, ILibraryTitles titles)
        {
            _backends = backends;
            _access = access;
            _titles = titles;
        }

        public bool CanUse(RequestarrUser user, bool admin, ContentType type) =>
            ContentTypes.IsOffered(type) && _backends.EverConnected(type) &&
            (admin || (_access.GetForUser(user.Id).FirstOrDefault(a => a.ContentType == type)?.State ?? _backends.DefaultAccess(type)) != AccessState.Off);

        public async Task<IReadOnlyList<InteractionChoice>> TitleChoicesAsync(RequestarrUser user, bool admin, string typed, bool withFiles, IReadOnlyCollection<ContentType> of = null) =>
            Choices(await _titles.KnownAsync(Usable(user, admin, of)), typed, withFiles);

        public async Task<IReadOnlyList<InteractionChoice>> TitlesSentAsync(RequestarrUser user, bool admin, string typed, bool withFiles, IReadOnlyCollection<ContentType> of = null) =>
            Choices(await _titles.LatestAsync(Usable(user, admin, of)), typed, withFiles);

        private List<BackendInstance> Usable(RequestarrUser user, bool admin, IReadOnlyCollection<ContentType> of)
        {
            var types = ContentTypes.Offered.Where(t => (of == null || of.Contains(t)) && CanUse(user, admin, t)).Select(BackendImplementations.ForContentType).ToHashSet();

            return _backends.All().Where(b => b.Enable && b.EverConnected && types.Contains(b.Implementation)).ToList();
        }

        private static List<InteractionChoice> Choices(IReadOnlyList<KnownLibrary> libraries, string typed, bool withFiles)
        {
            var term = Plain(typed).Trim();
            var found = libraries
                .SelectMany(l => l.Titles.Where(t => t.Title != null && (!withFiles || t.HasFile || t.SeasonsWithFiles.Count > 0)).Select(t => new LibraryPick(l.Instance, t)))
                .Where(p => Plain(p.Label).Contains(term, StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => Rank(p.Title, term))
                .ThenBy(p => p.Label, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Instance.Name)
                .ToList();

            // A kind whose best match comes after a menu's worth of another's still has it in the list.
            var shown = found.DistinctBy(p => p.Type).Concat(found).Select(p => p.Key).Distinct().Take(DiscordLimits.ChoicesPerMenu).ToHashSet();
            var picks = found.Where(p => shown.Contains(p.Key)).ToList();

            // The same kind of title can be on two connections: then each says which.
            var several = picks.GroupBy(p => p.Type).Any(g => g.Select(p => p.Instance.Id).Distinct().Count() > 1);

            return picks.Select(p => new InteractionChoice(NameOf(p, several), $"{p.Instance.Id}:{p.Title.Id}")).ToList();
        }

        private static string NameOf(LibraryPick pick, bool withInstance)
        {
            var name = withInstance ? $"{pick.Label}{DiscordText.Dot}{pick.Instance.Name}" : pick.Label;

            return DiscordLimits.Truncate(name, DiscordLimits.OptionLabelLength);
        }

        // Exactly what was typed, then what starts with it, then the rest.
        private static int Rank(LibraryTitle title, string term)
        {
            var name = Plain(title.Title);

            if (name.Equals(term, StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            return name.StartsWith(term, StringComparison.OrdinalIgnoreCase) ? 1 : 2;
        }

        // Phones type a curly apostrophe where a title has a straight one, or the other way round.
        private static string Plain(string text) => (text ?? string.Empty).Replace('\u2019', '\'');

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
    }
}
