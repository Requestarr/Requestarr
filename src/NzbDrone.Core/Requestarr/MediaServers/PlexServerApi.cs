using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using Newtonsoft.Json.Linq;
using NzbDrone.Common.Http;

namespace Requestarr.Core.MediaServers
{
    // One library on a Plex server: its key there, its name and Plex's kind for it (movie, show, artist, photo).
    public record PlexSection(string Key, string Title, string Kind);

    // A movie or show on a Plex server: its key there, name and year, and its IDs elsewhere ("tvdb://81189").
    public record PlexItem(string Key, string Title, int? Year, IReadOnlyList<string> Ids)
    {
        // By an ID both have; by name and year when Plex has none for it.
        public bool Is(MediaServerTitle title) =>
            Ids.Count > 0 && title.Ids.Count > 0
                ? Ids.Intersect(title.Ids, StringComparer.OrdinalIgnoreCase).Any()
                : string.Equals(Title, title.Title, StringComparison.OrdinalIgnoreCase) && Year == title.Year;
    }

    // The Plex server itself, at its own address: which server answers there, and its libraries.
    public interface IPlexServerApi
    {
        // Plex's identifier for the server answering at url (needs no sign-in).
        string Identity(string url);
        IReadOnlyList<PlexSection> Sections(string url, string token);

        // The titles in a library whose name has this in it; all of them without one.
        IReadOnlyList<PlexItem> Find(string url, string token, string section, string name = null);

        // Has Plex look at a title's files again, a show's episodes included.
        void Refresh(string url, string token, string itemKey);
    }

    public class PlexServerApi : IPlexServerApi
    {
        private readonly IHttpClient _http;

        public PlexServerApi(IHttpClient http)
        {
            _http = http;
        }

        public string Identity(string url) => (string)Read(url, "identity", null)["machineIdentifier"];

        public IReadOnlyList<PlexSection> Sections(string url, string token) =>
            (Read(url, "library/sections", token)["Directory"] ?? new JArray())
                .Select(d => new PlexSection((string)d["key"], (string)d["title"], (string)d["type"]))
                .ToList();

        public IReadOnlyList<PlexItem> Find(string url, string token, string section, string name = null) =>
            (Read(url, $"library/sections/{section}/all?includeGuids=1{(name == null ? null : $"&title={Uri.EscapeDataString(name)}")}", token)["Metadata"] ?? new JArray())
                .Select(m => new PlexItem((string)m["ratingKey"], (string)m["title"], (int?)m["year"], (m["Guid"] ?? new JArray()).Select(g => (string)g["id"]).ToList()))
                .ToList();

        public void Refresh(string url, string token, string itemKey) => Send(url, $"library/metadata/{itemKey}/refresh", token, HttpMethod.Put);

        // The MediaContainer Plex answers with.
        private JToken Read(string url, string resource, string token)
        {
            try
            {
                return JObject.Parse(Send(url, resource, token, HttpMethod.Get))["MediaContainer"]
                    ?? throw new MediaServerException(MediaServerText.PlexAnsweredOddly(url));
            }
            catch (Newtonsoft.Json.JsonException ex)
            {
                throw new MediaServerException(MediaServerText.PlexAnsweredOddly(url), ex);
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
                throw new MediaServerException(MediaServerText.PlexServerRefused(url, (int)ex.Response.StatusCode), ex);
            }
            catch (Exception ex) when (ex is not MediaServerException)
            {
                throw new MediaServerException(MediaServerText.PlexServerUnreachable(url, ex.Message), ex);
            }
        }
    }
}
