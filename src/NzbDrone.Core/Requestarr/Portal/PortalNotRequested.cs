using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Library;
using Requestarr.Core.Music;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Portal
{
    // A title in an app's library that no active request covers. Downloaded: how much of it there is, in bytes; null for
    // nothing yet, and 0 while the app hasn't said.
    public record PortalNotRequestedTitle(int InstanceId, int ItemId, string Instance, ContentType ContentType, string Title, long? Downloaded, DateTime? Added);

    // StillReading: the connections whose library was never read, by name.
    public record PortalNotRequestedTitles(IReadOnlyList<PortalNotRequestedTitle> Titles, IReadOnlyList<string> StillReading);

    public interface IPortalNotRequested
    {
        // From the lists Requestarr keeps of every library, so thousands of titles are there at once. type: one kind only.
        Task<PortalNotRequestedTitles> TitlesAsync(ContentType? type);
    }

    public class PortalNotRequested : IPortalNotRequested
    {
        private readonly IBackendService _backends;
        private readonly ILibraryTitles _titles;
        private readonly IRequestRepository _requests;
        private readonly IMusicKeyService _musicKeys;

        public PortalNotRequested(IBackendService backends, ILibraryTitles titles, IRequestRepository requests, IMusicKeyService musicKeys)
        {
            _backends = backends;
            _titles = titles;
            _requests = requests;
            _musicKeys = musicKeys;
        }

        public async Task<PortalNotRequestedTitles> TitlesAsync(ContentType? type)
        {
            var instances = _backends.All()
                .Where(b => b.Enable && b.EverConnected && ContentTypes.IsOffered(DiscordText.TypeOf(b)) && (type == null || DiscordText.TypeOf(b) == type))
                .ToList();
            var libraries = await _titles.KnownAsync(instances);
            var requested = Requested();

            var unread = libraries.Where(l => !l.IsRead).Select(l => l.Instance.Name).ToList();
            var titles = libraries
                .SelectMany(l => l.Titles
                    .Where(t => !requested.Contains((l.Instance.Id, IdOf(l.Instance, t))))
                    .Select(t => Row(l.Instance, t)))
                .ToList();

            return new PortalNotRequestedTitles(titles, unread);
        }

        // Every active request's title on its app, read once: a library is thousands of titles.
        private HashSet<(int InstanceId, string TitleId)> Requested() =>
            _requests.All()
                .Where(r => r.IsActive && r.BackendId != null)
                .Select(r => (InstanceId: r.BackendId.Value, TitleId: IdOf(r)))
                .Where(r => r.TitleId != null)
                .ToHashSet();

        // Music has text for an ID, so every kind's is compared as text.
        private string IdOf(Request request) => request.ContentType switch
        {
            ContentType.Tv => request.TvdbId?.ToString(),
            ContentType.Music => request.ArtistKey is { } key ? _musicKeys.ForeignIdOf(key) : null,
            _ => request.TmdbId?.ToString()
        };

        private static string IdOf(BackendInstance instance, LibraryTitle title) => DiscordText.TypeOf(instance) switch
        {
            ContentType.Tv => title.TvdbId?.ToString(),
            ContentType.Music => title.MusicBrainzId?.ToLowerInvariant(),
            _ => title.TmdbId?.ToString()
        };

        private static PortalNotRequestedTitle Row(BackendInstance instance, LibraryTitle title) => new(
            instance.Id,
            title.Id,
            instance.Name,
            DiscordText.TypeOf(instance),
            Titles.WithYear(title.Title, title.Year),
            title.HasFile ? title.Size : null,
            title.Added);
    }
}
