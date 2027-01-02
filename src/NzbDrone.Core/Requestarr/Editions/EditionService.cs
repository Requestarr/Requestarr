using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Requests;
using Requestarr.Core.Upgrades;
using Requestarr.Core.Users;

namespace Requestarr.Core.Editions
{
    // What a request goes in with for its version: a profile that prefers it, a tag that allows nothing else, and what
    // its folder's name ends in. All null for the standard cut.
    public record EditionSetup(int? QualityProfileId = null, int? TagId = null, string FolderEnding = null);

    // Movie and show versions: which connection a version picked on a card goes to, and what's set up there for it.
    //
    // A connection for Special editions keeps the cuts apart from the standard copies: a title there is only ever that
    // cut (a tag and a release profile, as a series fix's) and its name carries Plex's edition tag. Anywhere else a
    // version is a preference (EditionProfiles), so a title without it still arrives.
    public interface IEditionService
    {
        // Where the version goes when the title's requests go to home: null when there's nowhere for it.
        BackendInstance Route(ContentType type, BackendInstance home, Edition edition);

        // Sets up the instance for the request's version, or its own default when the request has none. basis: the
        // quality profile the title goes in with otherwise.
        Task<EditionSetup> PrepareAsync(BackendInstance instance, Request request, int basis, Actor actor);
    }

    public class EditionService : IEditionService
    {
        private const string TagPrefix = "requestarr-edition-";

        // Radarr's own naming for Plex's edition tag: the cut each file's release said it was.
        private const string RadarrEditionToken = "{edition-{Edition Tags}}";

        private readonly IBackendService _backends;
        private readonly IRadarrApi _radarr;
        private readonly ISonarrApi _sonarr;
        private readonly IAuditService _audit;

        public EditionService(IBackendService backends, IRadarrApi radarr, ISonarrApi sonarr, IAuditService audit)
        {
            _backends = backends;
            _radarr = radarr;
            _sonarr = sonarr;
            _audit = audit;
        }

        public BackendInstance Route(ContentType type, BackendInstance home, Edition edition)
        {
            var isDefault = edition == EditionList.DefaultFor(home.Implementation, home.Config.DefaultVersion);
            var replaces = type == ContentType.Tv && !ExtendedEpisodes.IsSeparate(home.Config.ExtendedEpisodes);

            return edition.IsStandard || isDefault || replaces ? home : _backends.SpecialEditions(type);
        }

        public async Task<EditionSetup> PrepareAsync(BackendInstance instance, Request request, int basis, Actor actor)
        {
            var edition = EditionList.Find(request.Edition) ?? EditionList.DefaultFor(instance.Implementation, instance.Config.DefaultVersion);

            if (edition.IsStandard)
            {
                return new EditionSetup();
            }

            return instance.Config.Purpose == InstancePurpose.SpecialEditions
                ? await OnlyAsync(instance, edition, actor)
                : new EditionSetup(QualityProfileId: await PreferringAsync(instance, edition, basis));
        }

        // The version's tag, its release profile (the release's name must say it's that cut), and Plex's edition tag in
        // the name: Radarr puts it in each file's, a show has it on its folder.
        private async Task<EditionSetup> OnlyAsync(BackendInstance instance, Edition edition, Actor actor)
        {
            var api = ApiFor(instance);
            var tagId = await api.EnsureTagAsync(instance.Config, TagPrefix + edition.Key);
            var name = NameFor(edition);
            var required = $"/{edition.Pattern}/i";
            var profile = (await api.GetReleaseProfilesAsync(instance.Config)).FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? new ReleaseProfile { Name = name };

            if (profile.Id == 0 || !profile.Enabled || !profile.Required.SequenceEqual(new[] { required }) || !profile.Tags.SequenceEqual(new[] { tagId }))
            {
                profile.Enabled = true;
                profile.Required = new List<string> { required };
                profile.Tags = new List<int> { tagId };
                await api.SaveReleaseProfileAsync(instance.Config, profile);
            }

            if (instance.Implementation == BackendImplementations.Sonarr)
            {
                return new EditionSetup(TagId: tagId, FolderEnding: $"{{edition-{edition.Name}}}");
            }

            if (await _radarr.NameFilesWithAsync(instance.Config, RadarrEditionToken))
            {
                _audit.Record(actor, "edition.naming", "backend", instance.Id.ToString(), $"{instance.Name} now names each movie file with its edition");
            }

            return new EditionSetup(TagId: tagId);
        }

        // The profile that prefers the version over the basis, made or brought back in line with it.
        private async Task<int> PreferringAsync(BackendInstance instance, Edition edition, int basisId)
        {
            var api = ApiFor(instance);

            // The format first: the app lists it in every profile from then on.
            var formatId = await api.EnsureCustomFormatAsync(instance.Config, NameFor(edition), edition.Pattern);
            var profiles = await _backends.ApiFor(instance).GetQualityProfileDetailsAsync(instance.Config);
            var basis = profiles.First(p => (int)p["id"] == basisId);

            if (EditionProfiles.Prefers((string)basis["name"], edition))
            {
                return basisId;
            }

            var wanted = EditionProfiles.Preferring(instance.Implementation, basis, edition, formatId);
            var existing = profiles.FirstOrDefault(p => string.Equals((string)p["name"], (string)wanted["name"], StringComparison.OrdinalIgnoreCase));

            if (existing == null)
            {
                return await _backends.ApiFor(instance).CreateQualityProfileAsync(instance.Config, wanted);
            }

            wanted["id"] = existing["id"];

            if (!JToken.DeepEquals(wanted, existing))
            {
                await api.SaveQualityProfileAsync(instance.Config, wanted);
            }

            return (int)existing["id"];
        }

        // What the version's release profile and custom format are called in the app.
        private static string NameFor(Edition edition) => RequestarrProfiles.PermanentName(edition.Name);

        private IEditionApi ApiFor(BackendInstance instance) =>
            instance.Implementation == BackendImplementations.Radarr ? _radarr : _sonarr;
    }

    // A version picked for a show that takes the place of its standard episodes (Extended episodes, Replace standard): a
    // library that has the show doesn't have what was asked for yet.
    public static class EditionReplacement
    {
        public static bool IsAsked(BackendInstance instance, ContentType type, string edition) =>
            type == ContentType.Tv && EditionList.Find(edition) is { IsStandard: false } && instance != null && instance.Config.Purpose != InstancePurpose.SpecialEditions;

        // The standard episodes of a season stay until it arrives: one of its files says it's that version, or all of them
        // came after it was searched for.
        public static bool HasArrived(Request request, int season, IReadOnlyList<LibraryFile> files)
        {
            var there = files.Where(f => f.SeasonNumber == season).ToList();

            return there.Any(f => IsInVersion(request, f)) || (there.Any() && there.All(f => IsNew(request, season, f)));
        }

        // Whether this episode's file came with the version, while others of its season are still to come.
        public static bool HasArrived(Request request, EpisodeInfo episode, IReadOnlyList<LibraryFile> files) =>
            files.Any(f => f.Id == episode.EpisodeFileId && (IsInVersion(request, f) || IsNew(request, episode.SeasonNumber, f)));

        private static bool IsInVersion(Request request, LibraryFile file) => file.Release != null && EditionList.Find(request.Edition).IsIn(file.Release);

        private static bool IsNew(Request request, int season, LibraryFile file) => file.Added > (request.Replaced?.SearchedAt(season) ?? request.Requested);
    }
}
