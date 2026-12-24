using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NzbDrone.Common.Http;

namespace Requestarr.Core.Backends
{
    // What looking for a title's versions and getting the one picked need from Sonarr and Radarr (Editions), which keep
    // these alike.
    public interface IEditionApi : IReleaseProfileApi
    {
        // Adds a title only so its releases can be searched: unmonitored, nothing searched for, under the tag given. Until
        // it's taken out again, every lookup and list here says the library doesn't have it.
        Task<int> AddForSearchAsync(BackendSettings settings, MediaLookupResult item, int qualityProfileId, string rootFolder, int tagId);

        // Takes such a title out again. Files already in its folder are never deleted.
        Task RemoveSearchedAsync(BackendSettings settings, int itemId);

        // The names of the releases the app's indexers have for a library title now (a show's: one season's), without the
        // ones of another title or a quality its profile doesn't take.
        Task<List<string>> SearchReleasesAsync(BackendSettings settings, int itemId, int? season);

        // The library titles with a tag.
        Task<List<int>> TaggedAsync(BackendSettings settings, int tagId);

        // The custom format of this name, made or brought in line: it matches releases whose name has the pattern.
        Task<int> EnsureCustomFormatAsync(BackendSettings settings, string name, string pattern);

        // Saves a quality profile that's there already.
        Task SaveQualityProfileAsync(BackendSettings settings, JObject profile);
    }

    public abstract class EditionApiBase : ReleaseProfileApiBase, IEditionApi
    {
        // A release search asks every indexer and answers when the last one has, so it gets longer than other calls.
        private static readonly TimeSpan SearchTimeout = TimeSpan.FromMinutes(3);

        // The app's reasons to turn a release down that also mean it can't bring the title: it's for another one, or in a
        // quality the profile doesn't take. The others (the library's copy is as good, say) are about now.
        private static readonly string[] NotForIt = { "unknown", "wrong", "not wanted in profile", "unable to parse" };

        private readonly ConcurrentDictionary<(string Url, int Id), bool> _searched = new();

        protected EditionApiBase(IHttpClient httpClient)
            : base(httpClient)
        {
        }

        public async Task<int> AddForSearchAsync(BackendSettings settings, MediaLookupResult item, int qualityProfileId, string rootFolder, int tagId)
        {
            var body = JObject.Parse(item.Raw);
            body["qualityProfileId"] = qualityProfileId;
            body["rootFolderPath"] = rootFolder;
            body["monitored"] = false;
            body["tags"] = new JArray(tagId);
            body["addOptions"] = NoSearch;

            var id = (int)JObject.Parse(await PostAsync(settings, ItemResource, body))["id"];
            _searched[(settings.Url, id)] = true;
            await AddedItemAsync(settings, id);

            return id;
        }

        // The app's add options for a title it shouldn't search for.
        protected abstract JObject NoSearch { get; }

        public async Task RemoveSearchedAsync(BackendSettings settings, int itemId)
        {
            await SendAsync(settings, $"{ItemResource}/{itemId}", null, System.Net.Http.HttpMethod.Delete, ("deleteFiles", "false"), (ExclusionParameter, "false"));
            _searched.TryRemove((settings.Url, itemId), out _);
        }

        protected override bool IsHidden(BackendSettings settings, int itemId) => _searched.ContainsKey((settings.Url, itemId));

        // A lookup's title as the rest of Requestarr sees it: one that's only there for its search isn't in the library.
        protected MediaLookupResult Seen(BackendSettings settings, MediaLookupResult item)
        {
            if (item.LibraryId is { } id && IsHidden(settings, id))
            {
                item.LibraryId = null;
            }

            return item;
        }

        public async Task<List<string>> SearchReleasesAsync(BackendSettings settings, int itemId, int? season)
        {
            var query = new List<(string Key, object Value)> { (QueueItemParameter, itemId) };

            if (season.HasValue)
            {
                query.Add(("seasonNumber", season.Value));
            }

            var releases = await GetAsync<List<JObject>>(settings, "release", SearchTimeout, query.ToArray());

            return (releases ?? new List<JObject>()).Where(r => !IsForAnother(r)).Select(r => Text(r["title"])).Where(t => t != null).ToList();
        }

        private static bool IsForAnother(JObject release) =>
            (release["rejections"] as JArray ?? new JArray()).Any(reason => NotForIt.Any(words => reason.ToString().Contains(words, StringComparison.OrdinalIgnoreCase)));

        public async Task<List<int>> TaggedAsync(BackendSettings settings, int tagId) =>
            (await GetAsync<List<JObject>>(settings, ItemResource) ?? new List<JObject>())
            .Where(i => i["tags"]?.Any(t => (int)t == tagId) == true).Select(i => (int)i["id"]).ToList();

        public async Task<int> EnsureCustomFormatAsync(BackendSettings settings, string name, string pattern)
        {
            var existing = (await GetAsync<List<JObject>>(settings, "customformat") ?? new List<JObject>())
                .FirstOrDefault(f => string.Equals((string)f["name"], name, StringComparison.OrdinalIgnoreCase));

            if (existing != null && PatternsOf(existing).SequenceEqual(new[] { pattern }))
            {
                return (int)existing["id"];
            }

            var format = new
            {
                id = (int?)existing?["id"] ?? 0,
                name,
                includeCustomFormatWhenRenaming = false,
                specifications = new[]
                {
                    new { name, implementation = "ReleaseTitleSpecification", negate = false, required = true, fields = new[] { new { name = "value", value = pattern } } }
                }
            };
            var saved = existing == null ? await PostAsync(settings, "customformat", format) : await PutAsync(settings, $"customformat/{format.id}", format);

            return (int)JObject.Parse(saved)["id"];
        }

        private static IEnumerable<string> PatternsOf(JObject format) =>
            (format["specifications"] ?? new JArray()).Select(s => (string)s["fields"]?.FirstOrDefault(f => (string)f["name"] == "value")?["value"]);

        public Task SaveQualityProfileAsync(BackendSettings settings, JObject profile) => PutAsync(settings, $"qualityprofile/{(int)profile["id"]}", profile);
    }
}
