using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Music;
using Requestarr.Core.Requests;
using Requestarr.Core.Upgrades;
using Requestarr.Core.Users;

namespace Requestarr.Core.Lookalikes
{
    // What a title with lookalikes goes in with: a tag that refuses the others' releases, and its own ID at the end of its
    // folder's name, so two titles never share one and Plex reads which it is. All empty for a title without any.
    public record LookalikeSetup(int? TagId, string FolderEnding, IReadOnlyList<Lookalike> Lookalikes)
    {
        public static readonly LookalikeSetup None = new(null, null, Array.Empty<Lookalike>());
    }

    // Titles that can be mistaken for each other ("Runner" and "The Runner"), told apart where the apps and Plex can't:
    // they match a release, a finished download or a file by its name.
    public interface ILookalikeService
    {
        // Looks for the title's lookalikes and sets the app up against them, before the title is added.
        Task<LookalikeSetup> PrepareAsync(BackendInstance instance, ContentType type, MediaLookupResult item);

        // The title is in the app now: what arrives for it is checked from here on.
        void Watch(Request request, LookalikeSetup setup);

        // Lookalikes in the app's library that nobody had told apart yet: one added by hand, or there since before.
        // library: every title in it.
        Task KeepApartAsync(BackendInstance instance, IReadOnlyList<LibraryTitle> library);
    }

    public class LookalikeService : ILookalikeService
    {
        private const string TagPrefix = "requestarr-only-";

        private readonly ITitleWatchRepository _watches;
        private readonly IRequestRepository _requests;
        private readonly IBackendService _backends;
        private readonly IRadarrApi _radarr;
        private readonly ISonarrApi _sonarr;
        private readonly IMusicKeyService _musicKeys;
        private readonly IAuditService _audit;
        private readonly Logger _logger;

        public LookalikeService(ITitleWatchRepository watches,
                                IRequestRepository requests,
                                IBackendService backends,
                                IRadarrApi radarr,
                                ISonarrApi sonarr,
                                IMusicKeyService musicKeys,
                                IAuditService audit,
                                Logger logger)
        {
            _watches = watches;
            _requests = requests;
            _backends = backends;
            _radarr = radarr;
            _sonarr = sonarr;
            _musicKeys = musicKeys;
            _audit = audit;
            _logger = logger;
        }

        public async Task<LookalikeSetup> PrepareAsync(BackendInstance instance, ContentType type, MediaLookupResult item)
        {
            var title = new NamedTitle(item.Title, item.Year, item.OtherTitles);
            var alike = (await LookUpAsync(instance, type, title))
                .Where(found => ExternalId(type, found) is { } id && id != ExternalId(type, item) && AreAlike(type, title, new NamedTitle(found.Title, found.Year) { IsInLibrary = found.LibraryId.HasValue }))
                .DistinctBy(found => ExternalId(type, found))
                .ToList();

            if (alike.Count == 0)
            {
                return LookalikeSetup.None;
            }

            var lookalikes = alike.Select(found => new Lookalike { ExternalId = ExternalId(type, found).Value, Title = found.Title, Year = found.Year }).ToList();
            _logger.Debug("{0} on {1} can be mistaken for {2}", item.Title, instance.Name, string.Join(", ", lookalikes.Select(a => Titles.WithYear(a.Title, a.Year))));

            // Releases under a name that's the title's own too are only refused when the other is there to take them.
            var refused = alike.Where(found => found.LibraryId.HasValue || !IsAlsoCalled(title, found.Title)).Select(found => new NamedTitle(found.Title, found.Year)).ToList();

            return new LookalikeSetup(await TryGuardAsync(instance, type, title, ExternalId(type, item), refused), FolderEnding(type, item), lookalikes);
        }

        public void Watch(Request request, LookalikeSetup setup)
        {
            if (setup.Lookalikes.Count == 0)
            {
                return;
            }

            // The app can give a number again that a title long gone had.
            if (_watches.Find(request.BackendId.Value, request.ExternalItemId.Value) is { } old)
            {
                _watches.Delete(old.Id);
            }

            _watches.Insert(new TitleWatch
            {
                ContentType = request.ContentType,
                BackendId = request.BackendId.Value,
                ItemId = request.ExternalItemId.Value,
                Lookalikes = setup.Lookalikes.ToList()
            });
        }

        public async Task KeepApartAsync(BackendInstance instance, IReadOnlyList<LibraryTitle> library)
        {
            // Before the requests: one sent since the library was read has its request already when it has a watch.
            var watches = _watches.On(instance.Id);
            var sent = _requests.WithStatus(RequestStatus.Approved).Concat(_requests.WithStatus(RequestStatus.Available))
                .Where(r => r.BackendId == instance.Id && r.ExternalItemId.HasValue).Select(r => r.ExternalItemId.Value).ToHashSet();
            var there = library.Select(t => t.Id).ToHashSet();

            foreach (var gone in watches.Where(w => !there.Contains(w.ItemId) && !sent.Contains(w.ItemId)))
            {
                _watches.Delete(gone.Id);
            }

            foreach (var alike in library.GroupBy(t => TitleNames.Key(t.Title)).Where(g => g.Skip(1).Any()))
            {
                foreach (var title in alike.Where(t => sent.Contains(t.Id)))
                {
                    await TryKeepApartAsync(instance, title, alike.Where(o => o.Id != title.Id).ToList());
                }
            }
        }

        // One title that fails holds up none of the others.
        private async Task TryKeepApartAsync(BackendInstance instance, LibraryTitle title, IReadOnlyList<LibraryTitle> others)
        {
            try
            {
                await KeepApartAsync(instance, title, others);
            }
            catch (BackendException ex)
            {
                _logger.Debug(ex, "Telling {0} on {1} from the titles like it failed; the next check tries again", title.Title, instance.Name);
            }
        }

        private async Task KeepApartAsync(BackendInstance instance, LibraryTitle title, IReadOnlyList<LibraryTitle> others)
        {
            var type = Discord.DiscordText.TypeOf(instance);
            var watch = _watches.Find(instance.Id, title.Id);
            var told = watch?.Lookalikes.Where(l => l.InLibrary).Select(l => l.ExternalId).ToHashSet() ?? new HashSet<int>();
            var untold = others
                .Where(o => ExternalId(type, o) is { } id && !told.Contains(id))
                .Select(o => new Lookalike { ExternalId = ExternalId(type, o).Value, Title = o.Title, Year = o.Year, InLibrary = true })
                .Where(o => AreAlike(type, Named(title), o.Named()))
                .ToList();

            if (untold.Count == 0 || ExternalId(type, title) is not { } externalId)
            {
                return;
            }

            await TagAsync(instance, type, Named(title), externalId, untold.Select(o => o.Named()).ToList());

            foreach (var other in untold)
            {
                await TagAsync(instance, type, other.Named(), other.ExternalId, new[] { Named(title) });
            }

            // What it had before this isn't judged: nothing already in a library is touched.
            watch ??= new TitleWatch
            {
                ContentType = type,
                BackendId = instance.Id,
                ItemId = title.Id,
                KnownFiles = (await _backends.ApiFor(instance).GetFilesAsync(instance.Config, title.Id)).Select(f => f.Id).ToList()
            };
            watch.Lookalikes = untold.Concat(watch.Lookalikes.Where(l => untold.All(u => u.ExternalId != l.ExternalId))).ToList();
            _watches.Upsert(watch);
        }

        // Same words, whatever article they come with. Of titles that aren't in the library, years apart is enough to tell
        // them, except shows: their releases often leave the year out.
        private static bool AreAlike(ContentType type, NamedTitle title, NamedTitle other) =>
            TitleNames.Key(title.Title) == TitleNames.Key(other.Title) &&
            (other.IsInLibrary || TitleNames.SameTime(title, other) || (type == ContentType.Tv && !TitleNames.SameWords(title.Title, other.Title)));

        private async Task<IEnumerable<MediaLookupResult>> LookUpAsync(BackendInstance instance, ContentType type, NamedTitle title)
        {
            var searches = await Task.WhenAll(SearchTerms(type, title).Select(term => LookUpAsync(instance, term)));

            // The title still goes in; KeepApartAsync tells it from the library's own lookalikes later.
            if (searches.Contains(null))
            {
                _logger.Warn("Looking for titles like {0} on {1}: {2} of {3} searches failed", title.Title, instance.Name, searches.Count(found => found == null), searches.Length);
            }

            return searches.OfType<List<MediaLookupResult>>().SelectMany(found => found);
        }

        // Null when the search failed.
        private async Task<List<MediaLookupResult>> LookUpAsync(BackendInstance instance, string term)
        {
            try
            {
                return await _backends.ApiFor(instance).LookupAsync(instance.Config, term);
            }
            catch (BackendException ex)
            {
                _logger.Debug(ex, "Searching {0} for '{1}' failed", instance.Name, term);
                return null;
            }
        }

        // By a name besides its own, which its app can list among the others.
        private static bool IsAlsoCalled(NamedTitle title, string name) =>
            !TitleNames.SameWords(title.Title, name) && title.OtherTitles.Any(own => TitleNames.SameWords(own, name));

        // With an article and without: a search for one doesn't always find the other. A movie's with its year and the ones
        // beside it too, since a search shows only so many of a common name.
        private static IEnumerable<string> SearchTerms(ContentType type, NamedTitle title)
        {
            var name = TitleNames.SearchTerm(title.Title);
            var terms = new[] { name, $"the {name}" };

            return type == ContentType.Movie && title.Year is { } year
                ? terms.Append($"the {name} {year}").Concat(Enumerable.Range(year - 1, 3).Select(near => $"{name} {near}"))
                : terms;
        }

        // Without its guard a title still goes in, in its own folder, and what arrives is checked.
        private async Task<int?> TryGuardAsync(BackendInstance instance, ContentType type, NamedTitle title, int? externalId, IReadOnlyList<NamedTitle> others)
        {
            try
            {
                return await GuardAsync(instance, type, title, externalId, others);
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Making the release profile for {0} on {1} failed", title.Title, instance.Name);
                return null;
            }
        }

        // The title's tag and its release profile, which refuses every release named as one of the others. Null when none
        // of them can be told by name, or the app (music) never takes one for another.
        private async Task<int?> GuardAsync(BackendInstance instance, ContentType type, NamedTitle title, int? externalId, IReadOnlyList<NamedTitle> others)
        {
            var terms = type == ContentType.Music
                ? new List<string>()
                : others.Select(o => TitleNames.TermFor(type, o, title)).Where(t => t != null).ToList();

            if (terms.Count == 0)
            {
                return null;
            }

            var api = ApiFor(type);
            var tagId = await api.EnsureTagAsync(instance.Config, $"{TagPrefix}{externalId}");
            var profile = (await api.GetReleaseProfilesAsync(instance.Config)).FirstOrDefault(p => p.Tags.SequenceEqual(new[] { tagId }))
                          ?? new ReleaseProfile { Name = RequestarrProfiles.PermanentName($"only {Titles.WithYear(title.Title, title.Year)}"), Tags = new List<int> { tagId } };
            var missing = terms.Except(profile.Ignored).ToList();

            if (missing.Count > 0 || !profile.Enabled)
            {
                profile.Enabled = true;
                profile.Ignored.AddRange(missing);
                await api.SaveReleaseProfileAsync(instance.Config, profile);
            }

            return tagId;
        }

        // The same for a title that's in the library already: it gets the tag.
        private async Task TagAsync(BackendInstance instance, ContentType type, NamedTitle title, int externalId, IReadOnlyList<NamedTitle> others)
        {
            if (await GuardAsync(instance, type, title, externalId, others) is not { } tagId)
            {
                return;
            }

            var api = ApiFor(type);

            if (await api.FindTaggedAsync(instance.Config, externalId) is { } item && !item.Tags.Contains(tagId))
            {
                await api.SetTagsAsync(instance.Config, item.Id, item.Tags.Append(tagId).ToList());
                _audit.Record(Actor.System, "lookalike.apart", "backend", instance.Id.ToString(), $"{Titles.WithYear(title.Title, title.Year)} on {instance.Name} no longer takes releases of {string.Join(", ", others.Select(o => Titles.WithYear(o.Title, o.Year)))}");
            }
        }

        // How Plex reads a title's ID from its folder's name. It reads none for music.
        private static string FolderEnding(ContentType type, MediaLookupResult item) => type switch
        {
            ContentType.Movie => $"{{tmdb-{item.TmdbId}}}",
            ContentType.Tv => $"{{tvdb-{item.TvdbId}}}",
            _ => null
        };

        private int? ExternalId(ContentType type, MediaLookupResult item) =>
            type == ContentType.Music ? KeyOf(item.MusicBrainzId) : item.ExternalId(type);

        private int? ExternalId(ContentType type, LibraryTitle title) => type switch
        {
            ContentType.Movie => title.TmdbId,
            ContentType.Music => KeyOf(title.MusicBrainzId),
            _ => title.TvdbId
        };

        private int? KeyOf(string musicBrainzId) => string.IsNullOrWhiteSpace(musicBrainzId) ? null : _musicKeys.KeyFor(musicBrainzId);

        private static NamedTitle Named(LibraryTitle title) => new(title.Title, title.Year);

        private IReleaseProfileApi ApiFor(ContentType type) => type == ContentType.Movie ? _radarr : _sonarr;
    }
}
