using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json.Linq;
using NzbDrone.Common.Http;
using Requestarr.Core.Lookalikes;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // One library on a Plex server: its key there, its name and Plex's kind for it (movie, show, artist, photo).
    public record PlexSection(string Key, string Title, string Kind)
    {
        // Plex looks its titles up online. One that doesn't has details for nothing, and none of it is wrong.
        public bool HasInformation { get; init; } = true;

        // Where its files are, as the server sees them.
        public IReadOnlyList<string> Folders { get; init; } = Array.Empty<string>();
    }

    // A file of a title there, with "/" between folders, and the key of the movie, episode or track it is. IsReadable:
    // Plex found something in it to play.
    public record PlexFile(string Key, string Path, bool IsReadable)
    {
        // It was there when Plex last looked, and isn't any more.
        public bool IsGone { get; init; }

        public long Size { get; init; }

        // Which episode it is.
        public int? Season { get; init; }
        public int? Number { get; init; }
    }

    // A movie, show or artist with every file Plex has under it.
    public record PlexEntry(PlexItem Item, IReadOnlyList<PlexFile> Files);

    // A movie or show on a Plex server: its key there, name and year, and its IDs elsewhere ("tvdb://81189").
    public record PlexItem(string Key, string Title, int? Year, IReadOnlyList<string> Ids)
    {
        // Between the names of artists who made something together.
        private static readonly Regex Joined = new(@"\s*[,&+/]\s*|\s+(?:and|with|x|vs\.?|feat\.?|ft\.?|featuring)\s+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Plex found no information for it.
        public bool IsUnmatched { get; init; }

        // Plex's own ID for it, the same for every entry of one title; and the edition it's shown as, each its own entry.
        public string Guid { get; init; }
        public string Edition { get; init; }

        // As it's told: "Harry Potter at Home (2020)".
        public string Name => Titles.WithYear(Title, Year);

        public MediaServerTitle TitleOf(ContentType type) => new(type, Title, Year, Ids);

        // By an ID both have; by name and year when Plex has none for it.
        public bool Is(MediaServerTitle title) =>
            Ids.Count > 0 && title.Ids.Count > 0
                ? IsKnownBy(title.Ids)
                : string.Equals(Title, title.Title, StringComparison.OrdinalIgnoreCase) && Year == title.Year;

        public bool IsKnownBy(IReadOnlyList<string> ids) => Ids.Intersect(ids, StringComparer.OrdinalIgnoreCase).Any();

        // Plainly another title: it has an ID from this site, and shares none.
        public bool IsAnother(IReadOnlyList<string> ids, string site) =>
            Ids.Any(id => id.StartsWith(site, StringComparison.OrdinalIgnoreCase)) && !IsKnownBy(ids);

        // Plainly another title's information, or none. A library whose IDs say nothing either way (one without online
        // information, or read by a plugin) is never wrong, nor are an artist's albums under them and whoever made those too.
        public bool IsWrongFor(MediaServerTitle title) =>
            IsUnmatched || (!IsWithOthers(title) && title.Ids.Any(id => IsAnother(title.Ids, id[..(id.IndexOf("://", StringComparison.Ordinal) + "://".Length)])));

        // "Robert Plant & Alison Krauss" for Robert Plant.
        private bool IsWithOthers(MediaServerTitle title)
        {
            var artists = title.Type == ContentType.Music ? Joined.Split(Title) : Array.Empty<string>();

            return artists.Length > 1 && artists.Any(a => TitleNames.SameWords(a, title.Title));
        }

        // One title there twice. Editions of a movie are rightly apart.
        public bool IsTwinOf(PlexItem other) => Key != other.Key && !IsUnmatched && !string.IsNullOrEmpty(Guid) && Guid == other.Guid && Edition == other.Edition;
    }

    // The Plex server itself, at its own address: which server answers there, and its libraries.
    public interface IPlexServerApi
    {
        // Plex's identifier for the server answering at url (needs no sign-in).
        string Identity(string url);

        // Whose server it is, by their username or their email (it depends on the server's version); null when it doesn't say.
        string Owner(string url, string token);
        IReadOnlyList<PlexSection> Sections(string url, string token);

        // The titles in a library whose name has this in it; all of them without one.
        IReadOnlyList<PlexItem> Find(string url, string token, string section, string name = null);

        // Has Plex look at a title's files again, a show's episodes included.
        void Refresh(string url, string token, string itemKey);

        // The movie, show or artist a file is under, by its path or the end of it; null when the library doesn't have it.
        PlexItem FindFile(string url, string token, PlexSection library, string file);

        // Every file a title has there, gone ones it still lists included.
        IReadOnlyList<PlexFile> Files(string url, string token, PlexItem item);

        // Everything in the library that has, or last had, a file in a folder of this name.
        IReadOnlyList<PlexEntry> InFolder(string url, string token, PlexSection library, string folderName);

        // Everything in the library with this ID of Plex's own.
        IReadOnlyList<PlexItem> WithGuid(string url, string token, PlexSection library, string guid);

        // The whole library, read a part at a time so Plex can go on with its own work.
        IReadOnlyList<PlexEntry> Everything(string url, string token, PlexSection library);

        // One entry as it is now; null when Plex doesn't have it any more.
        PlexItem Entry(string url, string token, string itemKey);

        // The folders and files the server sees in a folder; none when it isn't there.
        IReadOnlyList<string> Browse(string url, string token, string folder);

        // Has Plex look for new, changed and gone files in one folder of a library, or in all of it while Plex has nothing there.
        void Scan(string url, string token, string section, string folder);

        // Whether it's reading a library or a title's information right now.
        bool IsBusy(string url, string token);

        // Takes a title that holds several titles' files apart: one each.
        void Split(string url, string token, string itemKey);

        // Puts everything another entry of the same title has under this one. No file is touched.
        void Merge(string url, string token, string itemKey, string otherKey);

        // Matches a title to the one with this ID ("tmdb-123"). False when Plex doesn't know the ID.
        bool MatchTo(string url, string token, string itemKey, string id);
    }

    public class PlexServerApi : IPlexServerApi
    {
        // Where Plex rightly puts soundtracks and samplers, whichever artist's folder they're in. It's nobody's own entry.
        private const string VariousArtists = "mbid://89ad4ac3-39f7-470e-963a-56509c546377";

        // Entries asked for at a time.
        private const int PageSize = 500;

        // What a listing leaves out: pictures, people and descriptions.
        private const string Lean = "excludeElements=Genre,Country,Director,Writer,Producer,Role,Collection,Image,UltraBlurColors,Rating&excludeFields=summary,tagline";

        // How long Plex is left alone between two parts of a listing.
        private static readonly TimeSpan PageRest = TimeSpan.FromMilliseconds(100);

        // Plex's numbers for what a library's files are: a movie, an episode, a track.
        private static readonly Dictionary<string, int> FileKinds = new() { ["movie"] = 1, ["show"] = 4, ["artist"] = 10 };

        private readonly IHttpClient _http;

        public PlexServerApi(IHttpClient http)
        {
            _http = http;
        }

        public string Identity(string url) => (string)Read(url, "identity", null)["machineIdentifier"];

        public string Owner(string url, string token) => (string)Read(url, string.Empty, token)["myPlexUsername"];

        public IReadOnlyList<PlexSection> Sections(string url, string token) =>
            (Read(url, "library/sections", token)["Directory"] ?? new JArray())
                .Select(d => new PlexSection((string)d["key"], (string)d["title"], (string)d["type"])
                {
                    HasInformation = ((string)d["agent"])?.EndsWith(".none", StringComparison.Ordinal) != true,
                    Folders = (d["Location"] ?? new JArray()).Select(l => (string)l["path"]).ToList()
                })
                .ToList();

        public IReadOnlyList<PlexItem> Find(string url, string token, string section, string name = null) =>
            Entries(url, $"library/sections/{section}/all?includeGuids=1{(name == null ? null : $"&title={Uri.EscapeDataString(name)}")}", token).Select(ItemOf).ToList();

        public void Refresh(string url, string token, string itemKey) => Send(url, $"library/metadata/{itemKey}/refresh", token, HttpMethod.Put);

        public PlexItem FindFile(string url, string token, PlexSection library, string file)
        {
            var plain = file.Normalize();
            var holder = Spellings(file.Split('/')[^1])
                .SelectMany(name => Entries(url, $"library/sections/{library.Key}/all?type={FileKinds[library.Kind]}&file={Uri.EscapeDataString(name)}", token))
                .FirstOrDefault(e => PathsOf(e).Any(p => SamePath.Is(p, plain) || p.Normalize().EndsWith($"/{plain}", StringComparison.OrdinalIgnoreCase)));

            return holder == null ? null : Entry(url, token, TitleKeyOf(holder));
        }

        public IReadOnlyList<PlexFile> Files(string url, string token, PlexItem item)
        {
            var title = Entries(url, $"library/metadata/{item.Key}", token).SelectMany(FilesOf).ToList();

            return title.Count > 0 ? title : Entries(url, $"library/metadata/{item.Key}/allLeaves", token).SelectMany(FilesOf).ToList();
        }

        public IReadOnlyList<PlexEntry> InFolder(string url, string token, PlexSection library, string folderName)
        {
            var within = $"/{folderName.Normalize()}/";
            var listed = Spellings($"/{folderName}/")
                .SelectMany(folder => Paged(url, $"library/sections/{library.Key}/all?type={FileKinds[library.Kind]}&file={Uri.EscapeDataString(folder)}&{Lean}", token));

            // Plex finds the name in the middle of others too, and reads some signs in it as its own.
            return listed.Where(e => PathsOf(e).Any(p => p.Normalize().Contains(within, StringComparison.OrdinalIgnoreCase)))
                .Select(TitleKeyOf).Distinct()
                .Select(key => Entry(url, token, key)).Where(item => item != null)
                .Select(item => new PlexEntry(item, Files(url, token, item)))
                .ToList();
        }

        public IReadOnlyList<PlexItem> WithGuid(string url, string token, PlexSection library, string guid) =>
            Entries(url, $"library/sections/{library.Key}/all?includeGuids=1&guid={Uri.EscapeDataString(guid)}", token).Select(ItemOf).Where(i => i.Guid == guid).ToList();

        public IReadOnlyList<PlexEntry> Everything(string url, string token, PlexSection library)
        {
            var files = Paged(url, $"library/sections/{library.Key}/all?type={FileKinds[library.Kind]}&{Lean}", token)
                .SelectMany(e => FilesOf(e).Select(file => (Title: TitleKeyOf(e), File: file))).ToLookup(f => f.Title, f => f.File);

            var listed = Paged(url, $"library/sections/{library.Key}/all?includeGuids=1&{Lean}", token).Select(ItemOf).ToList();

            // Plex can leave out one that has files all the same: an artist who's only on albums of others.
            var unlisted = files.Select(f => f.Key).Except(listed.Select(i => i.Key)).Select(key => Entry(url, token, key)).Where(item => item != null);

            return listed.Concat(unlisted).Select(item => new PlexEntry(item, files[item.Key].ToList())).ToList();
        }

        public PlexItem Entry(string url, string token, string itemKey)
        {
            try
            {
                return Entries(url, $"library/metadata/{itemKey}?includeGuids=1", token).Select(ItemOf).FirstOrDefault();
            }
            catch (MediaServerException ex) when (ex.InnerException is HttpException { Response.StatusCode: System.Net.HttpStatusCode.NotFound })
            {
                return null;
            }
        }

        // Plex takes the folder as one word: its Base64.
        public IReadOnlyList<string> Browse(string url, string token, string folder)
        {
            var word = Uri.EscapeDataString(Convert.ToBase64String(Encoding.UTF8.GetBytes(folder)));
            var listing = Read(url, $"services/browse/{word}?includeFiles=1", token);

            return (listing["Path"] ?? new JArray()).Concat(listing["File"] ?? new JArray()).Select(f => (string)f["path"]).ToList();
        }

        // Plex passes over a folder of a library that has nothing in it yet, so it looks through all of that one.
        public void Scan(string url, string token, string section, string folder)
        {
            var onlyFolder = IsEmpty(url, token, section) ? string.Empty : $"?path={Uri.EscapeDataString(folder)}";

            Send(url, $"library/sections/{section}/refresh{onlyFolder}", token, HttpMethod.Get);
        }

        public bool IsBusy(string url, string token) =>
            (Read(url, "activities", token)["Activity"] ?? new JArray()).Any(a => ((string)a["type"])?.StartsWith("library.update", StringComparison.Ordinal) == true);

        public void Split(string url, string token, string itemKey) => Send(url, $"library/metadata/{itemKey}/split", token, HttpMethod.Put);

        public void Merge(string url, string token, string itemKey, string otherKey) => Send(url, $"library/metadata/{itemKey}/merge?ids={otherKey}", token, HttpMethod.Put);

        public bool MatchTo(string url, string token, string itemKey, string id)
        {
            var found = (Read(url, $"library/metadata/{itemKey}/matches?manual=1&title={Uri.EscapeDataString(id)}", token)["SearchResult"] ?? new JArray()).ToList();

            // An ID names one title. More would be Plex reading it as words.
            if (found.Count != 1)
            {
                return false;
            }

            Send(url, $"library/metadata/{itemKey}/match?guid={Uri.EscapeDataString((string)found[0]["guid"])}&name={Uri.EscapeDataString((string)found[0]["name"])}", token, HttpMethod.Put);
            return true;
        }

        // Plex compares a name sign by sign, and an accent can be written in two ways.
        private static IEnumerable<string> Spellings(string name) => new[] { name, name.Normalize(NormalizationForm.FormC), name.Normalize(NormalizationForm.FormD) }.Distinct(StringComparer.Ordinal);

        private IEnumerable<JToken> Paged(string url, string resource, string token)
        {
            for (var start = 0; ; start += PageSize)
            {
                var page = Read(url, $"{resource}&X-Plex-Container-Start={start}&X-Plex-Container-Size={PageSize}", token);

                foreach (var entry in page["Metadata"] ?? new JArray())
                {
                    yield return entry;
                }

                if (start + PageSize >= ((int?)page["totalSize"] ?? 0))
                {
                    yield break;
                }

                Thread.Sleep(PageRest);
            }
        }

        private bool IsEmpty(string url, string token, string section) =>
            (int?)Read(url, $"library/sections/{section}/all?X-Plex-Container-Start=0&X-Plex-Container-Size=1", token)["totalSize"] == 0;

        private IEnumerable<JToken> Entries(string url, string resource, string token) => Read(url, resource, token)["Metadata"] ?? new JArray();

        private static PlexItem ItemOf(JToken entry)
        {
            var own = (string)entry["guid"] ?? string.Empty;
            var ids = (entry["Guid"] ?? new JArray()).Select(g => (string)g["id"]).ToList();

            // An artist matched by its ID can have it here only.
            if (ids.Count == 0 && own.StartsWith("mbid://", StringComparison.Ordinal) && own != VariousArtists)
            {
                ids.Add(own);
            }

            return new PlexItem((string)entry["ratingKey"], (string)entry["title"], (int?)entry["year"], ids)
            {
                IsUnmatched = own.StartsWith("local://", StringComparison.Ordinal),
                Guid = own,
                Edition = (string)entry["editionTitle"]
            };
        }

        // An episode or a track is under its show or artist.
        private static string TitleKeyOf(JToken entry) => (string)(entry["grandparentRatingKey"] ?? entry["ratingKey"]);

        // Plex lists a file it can't play too, with nothing about what's in it.
        private static IEnumerable<PlexFile> FilesOf(JToken entry) =>
            (entry["Media"] ?? new JArray()).SelectMany(m => (m["Part"] ?? new JArray())
                .Select(p => new PlexFile((string)entry["ratingKey"], PathOf(p), m["duration"] != null || m["videoCodec"] != null || m["audioCodec"] != null)
                {
                    IsGone = m["deletedAt"] != null,
                    Size = (long?)p["size"] ?? 0,
                    Season = (int?)entry["parentIndex"],
                    Number = (int?)entry["index"]
                }));

        private static string PathOf(JToken part) => ((string)part["file"] ?? string.Empty).Replace('\\', '/');

        private static IEnumerable<string> PathsOf(JToken entry) =>
            (entry["Media"] ?? new JArray()).SelectMany(m => m["Part"] ?? new JArray()).Select(PathOf);

        // The MediaContainer Plex answers with.
        private JToken Read(string url, string resource, string token)
        {
            try
            {
                return JObject.Parse(Send(url, resource, token, HttpMethod.Get))["MediaContainer"]
                    ?? throw new MediaServerException(MediaServerText.AnsweredOddly(PlexText.Name, url));
            }
            catch (Newtonsoft.Json.JsonException ex)
            {
                throw new MediaServerException(MediaServerText.AnsweredOddly(PlexText.Name, url), ex);
            }
        }

        private string Send(string url, string resource, string token, HttpMethod method)
        {
            try
            {
                var builder = new HttpRequestBuilder($"{url.TrimEnd('/')}/{resource}").Accept(HttpAccept.Json);

                if (token != null)
                {
                    builder.SetHeader("X-Plex-Token", token);
                }

                var request = builder.Build();
                request.Method = method;

                return _http.Execute(request).Content;
            }
            catch (HttpException ex)
            {
                throw new MediaServerException(MediaServerText.Refused(PlexText.Name, url, (int)ex.Response.StatusCode), ex);
            }
            catch (Exception ex) when (ex is not MediaServerException)
            {
                throw new MediaServerException(MediaServerText.Unreachable(PlexText.Name, url, ex.Message), ex);
            }
        }
    }
}
