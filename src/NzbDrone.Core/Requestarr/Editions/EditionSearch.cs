using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Backends;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Editions
{
    // The versions of a title there are releases of, found by the release search of the Sonarr or Radarr it's asked for on.
    public interface IEditionSearch
    {
        // The versions a title's card offers, from the last search: none until there's more than one to choose from.
        // Whether any version but the default could be offered for the type at all, wherever its requests go.
        bool CanOffer(ContentType type);

        // home: where the title's requests go; item: the title as it is there.
        IReadOnlyList<Edition> Offered(ContentType type, BackendInstance home, MediaLookupResult item);

        // Searches for the title's releases, unless that was done lately or no other version could be offered. True when
        // its card has versions to offer that it didn't have before. Never throws: a search that fails offers nothing.
        Task<bool> LookAsync(ContentType type, BackendInstance home, MediaLookupResult item);

        // Before a request adds the title: takes it out again if it's only there for a search. A BackendException when the
        // app couldn't.
        Task MakeWayAsync(ContentType type, int externalId);
    }

    // Runs on a schedule: titles an app wouldn't let go after a search are taken out.
    public class VersionSearchTidyCommand : Command
    {
        public override string CompletionMessage => null;
    }

    // Both apps search only for titles they hold. One that isn't in the library is added for the search (unmonitored,
    // with nothing searched for, tagged as Requestarr's) and taken out again after it.
    public class EditionSearch : IEditionSearch, IHandleAsync<BackendsCheckedEvent>, IExecute<VersionSearchTidyCommand>
    {
        private const string SearchTag = "requestarr-version-search";

        // Extended seasons of a show usually come early; this many are searched before it counts as having none.
        private const int MaxSeasons = 5;

        // How long a search's answer holds: a card opened again shows its versions at once.
        private static readonly TimeSpan Lifetime = TimeSpan.FromHours(6);

        // How long after a request takes a title's place no search adds the title: the request does.
        private static readonly TimeSpan RequestTime = TimeSpan.FromMinutes(1);

        private readonly IBackendService _backends;
        private readonly IEditionService _editions;
        private readonly IMediaServerConnections _mediaServers;
        private readonly IRequestRepository _requests;
        private readonly IRadarrApi _radarr;
        private readonly ISonarrApi _sonarr;
        private readonly Logger _logger;

        private readonly ConcurrentDictionary<(ContentType, int), (DateTime At, IReadOnlyList<Edition> Versions)> _found = new();
        private readonly ConcurrentDictionary<(ContentType, int), Lazy<Task>> _searches = new();

        // Titles in an app only for a search, from before they're added until they're surely out, and those on their way out.
        private readonly ConcurrentDictionary<(ContentType, int), Lazy<Task<Visitor>>> _visitors = new();
        private readonly ConcurrentDictionary<(ContentType, int), Lazy<Task>> _leaving = new();
        private readonly ConcurrentDictionary<(ContentType, int), DateTime> _requested = new();
        private readonly ConcurrentDictionary<int, bool> _tidied = new();

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        public EditionSearch(IBackendService backends,
                             IEditionService editions,
                             IMediaServerConnections mediaServers,
                             IRequestRepository requests,
                             IRadarrApi radarr,
                             ISonarrApi sonarr,
                             Logger logger)
        {
            _backends = backends;
            _editions = editions;
            _mediaServers = mediaServers;
            _requests = requests;
            _radarr = radarr;
            _sonarr = sonarr;
            _logger = logger;
        }

        // A title that's in an app only while its releases are searched for.
        private record Visitor(BackendInstance Instance, int ItemId, int TagId);

        public bool CanOffer(ContentType type) =>
            new[] { false, true }.Select(isAnime => _backends.ForRequest(type, isAnime)).Any(home => home != null && CanOffer(type, home));

        public IReadOnlyList<Edition> Offered(ContentType type, BackendInstance home, MediaLookupResult item)
        {
            if (!CanOffer(type, home) || item.ExternalId(type) is not { } externalId || Known(type, externalId) is not { } known)
            {
                return Array.Empty<Edition>();
            }

            // The copy already in the library is a version too, whatever there are releases of now.
            var found = EditionList.For(home.Implementation).Where(e => known.Contains(e) || (e.IsStandard && item.LibraryId.HasValue)).ToList();
            var offered = found.Where(e => IsOpen(type, home, externalId, e)).ToList();

            return found.Count > 1 && offered.Any(e => e != DefaultOf(home)) ? offered : Array.Empty<Edition>();
        }

        public async Task<bool> LookAsync(ContentType type, BackendInstance home, MediaLookupResult item)
        {
            if (!CanOffer(type, home) || item.ExternalId(type) is not { } externalId || Known(type, externalId) != null)
            {
                return false;
            }

            var key = (type, externalId);

            try
            {
                // Two people with the same card open wait for one search.
                await _searches.GetOrAdd(key, _ => new Lazy<Task>(() => SearchAsync(type, home, item, externalId))).Value;
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Looking for versions of {0} failed", item.Title);
            }
            finally
            {
                _searches.TryRemove(key, out _);
            }

            return Offered(type, home, item).Any();
        }

        public Task MakeWayAsync(ContentType type, int externalId)
        {
            // Before looking for a visitor, as a search puts its visitor down before looking here: one always sees the other.
            _requested[(type, externalId)] = Clock();

            return TakeOutAsync((type, externalId));
        }

        // The title out of the app again, if a search put it there. Two who need it out wait for one removal; one that
        // fails leaves it noted, for whoever needs it out next.
        private async Task TakeOutAsync((ContentType Type, int ExternalId) title)
        {
            if (_visitors.TryGetValue(title, out var arriving))
            {
                await _leaving.GetOrAdd(title, _ => new Lazy<Task>(() => RemoveAsync(title, arriving))).Value;
            }
        }

        private async Task RemoveAsync((ContentType Type, int ExternalId) title, Lazy<Task<Visitor>> arriving)
        {
            try
            {
                if (await ArrivedAsync(arriving) is { } visitor)
                {
                    await ApiFor(visitor.Instance).RemoveSearchedAsync(visitor.Instance.Config, visitor.ItemId, visitor.TagId);
                }

                _visitors.TryRemove(new KeyValuePair<(ContentType, int), Lazy<Task<Visitor>>>(title, arriving));
            }
            finally
            {
                _leaving.TryRemove(title, out _);
            }
        }

        // Null when it never got in; the search says why. The app may have added it without managing to answer, so its next
        // check looks for titles left behind.
        private async Task<Visitor> ArrivedAsync(Lazy<Task<Visitor>> arriving)
        {
            try
            {
                return await arriving.Value;
            }
            catch (BackendException)
            {
                _tidied.Clear();
                return null;
            }
        }

        private async Task TryTakeOutAsync((ContentType Type, int ExternalId) title)
        {
            try
            {
                await TakeOutAsync(title);
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "A title added to look for its versions couldn't be taken out again; the next check does it");
            }
        }

        // What a search left behind: titles an app wouldn't let go, and, once for each connection, those from when Requestarr
        // stopped in the middle of a search.
        public void HandleAsync(BackendsCheckedEvent message) => TidyAsync().GetAwaiter().GetResult();

        public void Execute(VersionSearchTidyCommand message) => TidyAsync().GetAwaiter().GetResult();

        private async Task TidyAsync()
        {
            foreach (var title in _visitors.Keys.Where(t => !_searches.ContainsKey(t)).ToList())
            {
                await TryTakeOutAsync(title);
            }

            foreach (var instance in _backends.All().Where(b => b.Enable && EditionList.For(b.Implementation).Any() && !_tidied.ContainsKey(b.Id)))
            {
                // Not while a search is running: its own title has the tag too.
                if (!_visitors.IsEmpty)
                {
                    return;
                }

                try
                {
                    await TidyAsync(instance);
                    _tidied[instance.Id] = true;
                }
                catch (BackendException ex)
                {
                    _logger.Debug(ex, "{0} couldn't be checked for titles left by a version search; the next check does it", instance.Name);
                }
            }
        }

        private async Task TidyAsync(BackendInstance instance)
        {
            var api = ApiFor(instance);

            if ((await api.GetTagsAsync(instance.Config)).FirstOrDefault(IsSearchTag) is not { } tag)
            {
                return;
            }

            foreach (var itemId in await api.TaggedAsync(instance.Config, tag.Id))
            {
                await api.RemoveSearchedAsync(instance.Config, itemId, tag.Id);
                _logger.Info("Took out a title left on {0} by a version search", instance.Name);
            }
        }

        // Whether any version but the default could be offered for the type at all.
        private bool CanOffer(ContentType type, BackendInstance home) =>
            type != ContentType.Music && _mediaServers.ShowEditions() &&
            EditionList.For(home.Implementation).Any(e => e != DefaultOf(home) && _editions.Route(type, home, e) != null);

        // Whether the version can be asked for. The Special editions connection holds one cut of a title: once one is asked
        // for there, the others have no place.
        private bool IsOpen(ContentType type, BackendInstance home, int externalId, Edition edition)
        {
            var target = _editions.Route(type, home, edition);

            if (target == null)
            {
                return false;
            }

            if (target.Id == home.Id)
            {
                return true;
            }

            var held = _requests.ActiveOn(target.Id, type, externalId);

            return held == null || held.Edition == edition.Key;
        }

        private static Edition DefaultOf(BackendInstance home) => EditionList.DefaultFor(home.Implementation, home.Config.DefaultVersion);

        private IReadOnlyList<Edition> Known(ContentType type, int externalId) =>
            _found.TryGetValue((type, externalId), out var found) && Clock() - found.At < Lifetime ? found.Versions : null;

        private async Task SearchAsync(ContentType type, BackendInstance home, MediaLookupResult item, int externalId)
        {
            foreach (var old in _found.Where(f => Clock() - f.Value.At >= Lifetime).ToList())
            {
                _found.TryRemove(old);
            }

            try
            {
                var (instance, itemId) = await PlaceAsync(type, home, item, externalId);
                _found[(type, externalId)] = (Clock(), await VersionsAsync(type, instance, itemId, item));
            }
            finally
            {
                await TryTakeOutAsync((type, externalId));
            }
        }

        // Where the title can be searched for: the library that has it, or else added for now, on the Special editions
        // connection when there is one.
        private async Task<(BackendInstance Instance, int ItemId)> PlaceAsync(ContentType type, BackendInstance home, MediaLookupResult item, int externalId)
        {
            if (item.LibraryId is { } atHome)
            {
                return (home, atHome);
            }

            var special = _backends.SpecialEditions(type);

            if (special != null && await ApiFor(special).FindTaggedAsync(special.Config, externalId) is { } there)
            {
                return (special, there.Id);
            }

            var visitor = await _visitors.GetOrAdd((type, externalId), _ => new Lazy<Task<Visitor>>(() => InviteAsync(type, special ?? home, item))).Value;

            return (visitor.Instance, visitor.ItemId);
        }

        private async Task<Visitor> InviteAsync(ContentType type, BackendInstance instance, MediaLookupResult item)
        {
            if (_requested.TryGetValue((type, item.ExternalId(type).Value), out var at) && Clock() - at < RequestTime)
            {
                throw new BackendException("the title is being requested");
            }

            var api = ApiFor(instance);
            var library = _backends.ApiFor(instance);
            var profile = BackendService.ResolveProfile(await library.GetQualityProfilesAsync(instance.Config), instance.Config.QualityProfile)
                          ?? throw new BackendException($"its quality profile '{instance.Config.QualityProfile}' isn't there any more");
            var root = instance.Config.RootFolder ?? (await library.GetRootFoldersAsync(instance.Config)).FirstOrDefault()
                       ?? throw new BackendException("there's no root folder to add it to");
            var tag = (await api.GetTagsAsync(instance.Config)).FirstOrDefault(IsSearchTag) ?? await api.CreateTagAsync(instance.Config, SearchTag);

            return new Visitor(instance, await api.AddForSearchAsync(instance.Config, item, profile.Id, root, tag.Id), tag.Id);
        }

        private async Task<IReadOnlyList<Edition>> VersionsAsync(ContentType type, BackendInstance instance, int itemId, MediaLookupResult item)
        {
            var api = ApiFor(instance);
            var versions = new HashSet<Edition>();
            var cuts = EditionList.For(instance.Implementation);
            var seasons = type == ContentType.Tv ? item.Seasons.Take(MaxSeasons).Select(s => (int?)s) : new int?[] { null };

            foreach (var season in seasons)
            {
                var releases = await api.SearchReleasesAsync(instance.Config, itemId, season);
                versions.UnionWith(releases.SelectMany(r => EditionList.In(r, item.Title, cuts)));

                // A show's card offers all it can once both have turned up.
                if (EditionList.ForShows.All(versions.Contains))
                {
                    break;
                }
            }

            return versions.ToList();
        }

        private static bool IsSearchTag(NamedItem tag) => string.Equals(tag.Name, SearchTag, StringComparison.OrdinalIgnoreCase);

        private IEditionApi ApiFor(BackendInstance instance) =>
            instance.Implementation == BackendImplementations.Radarr ? _radarr : _sonarr;
    }
}
