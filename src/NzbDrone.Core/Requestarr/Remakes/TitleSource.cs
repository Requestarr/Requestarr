using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NLog;
using NzbDrone.Common.Cache;
using NzbDrone.Common.Http;
using Requestarr.Core.Backends;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Users;

namespace Requestarr.Core.Remakes
{
    // What's known of a title no app here has to have: a show's episodes and an artist's albums where the apps themselves
    // look them up, a movie from its app. Only the title's ID is sent.
    public interface ITitleSource
    {
        // By its IDs, as a media server gives them. What can't be read is left out: its name and year always stand.
        Task<TitleFacts> FactsAsync(BackendInstance instance, ContentType type, MediaServerTitle title);
    }

    public class TitleSource : ITitleSource
    {
        private const string Shows = "https://skyhook.sonarr.tv/v1/tvdb/shows/en/";
        private const string Artists = "https://api.lidarr.audio/api/v0.4/artist/";

        private static readonly TimeSpan KeptFor = TimeSpan.FromDays(1);
        private static readonly TimeSpan AnswersWithin = TimeSpan.FromSeconds(20);

        private readonly IHttpClient _http;
        private readonly IRadarrApi _radarr;
        private readonly ICached<TitleFacts> _known;
        private readonly Logger _logger;

        public TitleSource(IHttpClient http, IRadarrApi radarr, ICacheManager caches, Logger logger)
        {
            _http = http;
            _radarr = radarr;
            _known = caches.GetCache<TitleFacts>(GetType());
            _logger = logger;
        }

        public async Task<TitleFacts> FactsAsync(BackendInstance instance, ContentType type, MediaServerTitle title)
        {
            var bare = new TitleFacts(title.Title, title.Year) { Ids = title.Ids };

            if (SiteOf(type) is not { } site || title.Ids.FirstOrDefault(i => i.StartsWith(site, StringComparison.Ordinal))?[site.Length..] is not { Length: > 0 } id)
            {
                return bare;
            }

            if (_known.Find($"{site}{id}") is { } known)
            {
                return known;
            }

            try
            {
                if (await ReadAsync(instance, type, id) is not { } facts)
                {
                    return bare;
                }

                _known.Set($"{site}{id}", facts, KeptFor);
                return facts;
            }
            catch (Exception ex) when (ex is HttpException or BackendException or System.Net.Http.HttpRequestException or System.Net.WebException or Newtonsoft.Json.JsonException or TaskCanceledException)
            {
                _logger.Debug(ex, "What's known of '{0}' can't be read now", title.Title);
                return bare with { IsUnread = true };
            }
        }

        private async Task<TitleFacts> ReadAsync(BackendInstance instance, ContentType type, string id) => type switch
        {
            ContentType.Tv => ShowOf(await GetAsync(Shows + Uri.EscapeDataString(id))),
            ContentType.Music => ArtistOf(await GetAsync(Artists + Uri.EscapeDataString(id))),
            _ => int.TryParse(id, out var tmdb) && await _radarr.LookupTmdbAsync(instance.Config, tmdb) is { } movie ? MovieOf(movie) : null
        };

        private async Task<JObject> GetAsync(string url)
        {
            var request = new HttpRequestBuilder(url).Accept(HttpAccept.Json).Build();
            request.RequestTimeout = AnswersWithin;
            request.AllowAutoRedirect = true;

            return JObject.Parse((await _http.GetAsync(request)).Content);
        }

        public static TitleFacts MovieOf(MediaLookupResult movie) => new(movie.Title, movie.Year)
        {
            Ids = new[] { $"tmdb://{movie.TmdbId}" },
            OtherTitles = movie.OtherTitles,
            Runtime = movie.Runtime is > 0 ? TimeSpan.FromMinutes(movie.Runtime.Value) : null
        };

        private static TitleFacts ShowOf(JObject show) => new((string)show["title"], YearOf((string)show["firstAired"]))
        {
            Ids = new[] { $"tvdb://{show["tvdbId"]}" },
            OtherTitles = Items(show["alternativeTitles"]).Select(t => (string)t["title"]).Where(t => t != null).ToList(),
            Runtime = Minutes(show["runtime"]),
            Episodes = Items(show["episodes"]).Select(e => new ListedEpisode((int?)e["seasonNumber"] ?? 0, (int?)e["episodeNumber"] ?? 0, (string)e["title"]) { Runtime = Minutes(e["runtime"]) }).ToList()
        };

        // An artist listed under another ID since is answered under the one they have now.
        private static TitleFacts ArtistOf(JObject artist) => new((string)artist["artistname"], null)
        {
            Ids = Items(artist["oldids"]).Select(i => (string)i).Prepend((string)artist["id"]).Select(i => $"mbid://{i}").ToList(),
            OtherTitles = Items(artist["artistaliases"]).Select(a => (string)a).Where(a => a != null).ToList(),
            Albums = Items(artist["Albums"]).Select(a => (string)a["Title"]).Where(t => t != null).ToList(),
            About = string.IsNullOrWhiteSpace((string)artist["disambiguation"]) ? null : (string)artist["disambiguation"]
        };

        private static IEnumerable<JToken> Items(JToken list) => list as JArray ?? new JArray();

        private static TimeSpan? Minutes(JToken count) => (int?)count is { } minutes and > 0 ? TimeSpan.FromMinutes(minutes) : null;

        private static int? YearOf(string date) => date?.Length >= 4 && int.TryParse(date[..4], out var year) ? year : null;

        private static string SiteOf(ContentType type) => type switch
        {
            ContentType.Tv => "tvdb://",
            ContentType.Movie => "tmdb://",
            ContentType.Music => "mbid://",
            _ => null
        };
    }
}
