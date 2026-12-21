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

    // The type and title options /replace and /upgrade share: the types the member can use, and titles from the whole
    // library of every connection for the type, picked as "{connection}:{title}".
    public interface ILibraryPicker
    {
        // Access not off, and a connection for the type that has connected at least once, as /request offers types.
        bool CanUse(RequestarrUser user, ContentType type);

        IReadOnlyList<InteractionChoice> TypeChoices(RequestarrUser user, string typed);

        // Titles matching what's typed, at most a menu's worth; withFiles: only titles that have something downloaded.
        Task<IReadOnlyList<InteractionChoice>> TitleChoicesAsync(ContentType type, string typed, bool withFiles);

        // A title option's value as a title on one of the type's connections: its connection and its ID there. Null for
        // anything typed by hand, so a value can't reach another kind's connection.
        (int BackendId, int ItemId)? TitleOf(ContentType type, string value);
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

        public bool CanUse(RequestarrUser user, ContentType type) =>
            ContentTypes.IsOffered(type) && _backends.EverConnected(type) &&
            (_access.GetForUser(user.Id).FirstOrDefault(a => a.ContentType == type)?.State ?? _backends.DefaultAccess(type)) != AccessState.Off;

        public IReadOnlyList<InteractionChoice> TypeChoices(RequestarrUser user, string typed) =>
            ContentTypes.Offered.Where(t => CanUse(user, t))
                .Select(t => new InteractionChoice(DiscordText.Label(t), RequestCards.TypeKey(t)))
                .Where(c => string.IsNullOrWhiteSpace(typed) || c.Name.Contains(typed.Trim(), StringComparison.OrdinalIgnoreCase))
                .ToList();

        public async Task<IReadOnlyList<InteractionChoice>> TitleChoicesAsync(ContentType type, string typed, bool withFiles)
        {
            var term = (typed ?? string.Empty).Trim();
            var found = new List<LibraryPick>();
            var implementation = BackendImplementations.ForContentType(type);

            foreach (var instance in _backends.All().Where(b => b.Enable && b.EverConnected && b.Implementation == implementation))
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

            // The same title can be on two connections: then each says which.
            var several = picks.Select(p => p.Instance.Id).Distinct().Count() > 1;

            return picks.Select(p => new InteractionChoice(several ? $"{p.Label} · {p.Instance.Name}" : p.Label, $"{p.Instance.Id}:{p.Title.Id}")).ToList();
        }

        public (int BackendId, int ItemId)? TitleOf(ContentType type, string value) =>
            KeyOf(value) is { } key && _backends.Find(key.BackendId)?.Implementation == BackendImplementations.ForContentType(type) ? key : null;

        // A title option's value: its connection and its ID there; null for anything typed by hand.
        private static (int BackendId, int ItemId)? KeyOf(string value)
        {
            var parts = value?.Split(':');

            return parts is { Length: 2 } && int.TryParse(parts[0], out var backendId) && int.TryParse(parts[1], out var itemId) ? (backendId, itemId) : null;
        }
    }
}
