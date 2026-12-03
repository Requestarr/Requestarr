using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NzbDrone.Common.Http;

namespace Requestarr.Core.MediaServers
{
    // One library on a Plex server: its key there, its name and Plex's kind for it (movie, show, artist, photo).
    public record PlexSection(string Key, string Title, string Kind);

    // The Plex server itself, at its own address: which server answers there, and its libraries.
    public interface IPlexServerApi
    {
        // Plex's identifier for the server answering at url (needs no sign-in).
        string Identity(string url);
        IReadOnlyList<PlexSection> Sections(string url, string token);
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

        // The MediaContainer Plex answers with.
        private JToken Read(string url, string resource, string token)
        {
            var builder = new HttpRequestBuilder($"{url.TrimEnd('/')}/{resource}").Accept(HttpAccept.Json);

            if (token != null)
            {
                builder.SetHeader("X-Plex-Token", token);
            }

            try
            {
                return JObject.Parse(_http.Execute(builder.Build()).Content)["MediaContainer"]
                    ?? throw new MediaServerException(MediaServerText.PlexAnsweredOddly(url));
            }
            catch (HttpException ex)
            {
                throw new MediaServerException(MediaServerText.PlexServerRefused(url, (int)ex.Response.StatusCode), ex);
            }
            catch (Newtonsoft.Json.JsonException ex)
            {
                throw new MediaServerException(MediaServerText.PlexAnsweredOddly(url), ex);
            }
            catch (Exception ex) when (ex is not MediaServerException)
            {
                throw new MediaServerException(MediaServerText.PlexServerUnreachable(url, ex.Message), ex);
            }
        }
    }
}
