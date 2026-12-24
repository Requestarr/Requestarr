using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NzbDrone.Common.Http;
using Requestarr.Core.Users;

namespace Requestarr.Core.Subtitles
{
    // A show or movie as Bazarr has it, by the ID its own app gave it. HasProfile: it has a language profile, without which
    // Bazarr answers every search as done and looks nowhere.
    public record BazarrTitle(string Title, string ExternalId, bool HasProfile);

    // A search or other job in Bazarr's queue. Done: it ended, whatever came of it.
    public record BazarrJob(int Id, string Name, bool Done, bool Failed)
    {
        // One video's search: this while it waits, then "Searching EN for …" and "Searched EN for …". Bazarr's own rounds
        // through everything missing ("Searching for missing …") aren't.
        public const string Waiting = "Searching subtitles";

        private const string Rounds = " for missing ";

        public bool IsSearch => Name != null && Name.StartsWith("Search", StringComparison.Ordinal) && !Name.Contains(Rounds, StringComparison.Ordinal);

        public bool IsUnnamed => Name == Waiting;

        public bool IsFor(string title) => Name.Contains(title, StringComparison.Ordinal);
    }

    // One video to search for: an episode of a show, or a movie (no episode).
    public record BazarrVideo(int TitleId, int? EpisodeId)
    {
        public bool IsMovie => EpisodeId == null;
    }

    // A subtitle file a video got, by Bazarr's history.
    public record BazarrDownload(string Language, bool Sdh, bool Forced)
    {
        // One with the sounds has all the spoken words too, so it does for Full.
        public bool Is(string language, SubtitleKind kind) => Language == language && kind switch
        {
            SubtitleKind.Sdh => Sdh,
            SubtitleKind.Forced => Forced,
            _ => !Forced
        };
    }

    // Bazarr's own API (1.5.3 and up, the first with a job list), at the address and with the key in the connection's settings. Every failure is a
    // SubtitleException that names the address and what went wrong.
    public interface IBazarrApi
    {
        Task<string> VersionAsync(BazarrSettings settings);
        Task<IReadOnlyList<SubtitleLanguage>> LanguagesAsync(BazarrSettings settings);

        // Null when Bazarr doesn't have it.
        Task<BazarrTitle> TitleAsync(BazarrSettings settings, ContentType type, int id);

        // Every one a video ever got, the newest first.
        Task<IReadOnlyList<BazarrDownload>> DownloadsAsync(BazarrSettings settings, BazarrVideo video);
        Task<IReadOnlyList<BazarrJob>> JobsAsync(BazarrSettings settings);

        // Queues a search. Bazarr answers before it has looked, the same for a video it doesn't know.
        Task SearchAsync(BazarrSettings settings, BazarrVideo video, string language, SubtitleKind kind);
    }

    public class BazarrApi : IBazarrApi
    {
        // What Bazarr's history calls a subtitle file that was removed; everything else it records is one that came.
        private const int Removed = 0;

        private readonly IHttpClient _http;

        public BazarrApi(IHttpClient http)
        {
            _http = http;
        }

        public async Task<string> VersionAsync(BazarrSettings settings) =>
            (string)(await ReadAsync(settings, "system/status"))["data"]?["bazarr_version"] ?? throw new SubtitleException(SubtitleText.AnsweredOddly(settings.Url));

        public async Task<IReadOnlyList<SubtitleLanguage>> LanguagesAsync(BazarrSettings settings) =>
            (await ReadAsync(settings, "system/languages")).Select(l => new SubtitleLanguage((string)l["code2"], (string)l["name"], (string)l["code3"]))
                .Where(l => !string.IsNullOrEmpty(l.Code) && !string.IsNullOrEmpty(l.Name)).ToList();

        public async Task<BazarrTitle> TitleAsync(BazarrSettings settings, ContentType type, int id)
        {
            var (resource, idName, externalId) = type == ContentType.Movie ? ("movies", "radarrid[]", "imdbId") : ("series", "seriesid[]", "tvdbId");
            var found = await ReadAsync(settings, resource, (idName, id));

            return found["data"]?.FirstOrDefault() is { } title
                ? new BazarrTitle((string)title["title"], (string)title[externalId], (int?)title["profileId"] != null)
                : null;
        }

        // The answer's own total is every video's, so the entries are counted instead.
        public async Task<IReadOnlyList<BazarrDownload>> DownloadsAsync(BazarrSettings settings, BazarrVideo video)
        {
            var history = await ReadAsync(settings,
                video.IsMovie ? "movies/history" : "episodes/history",
                video.IsMovie ? ("radarrid", video.TitleId) : ("episodeid", video.EpisodeId));

            return (history["data"] ?? new JArray()).Where(e => (int?)e["action"] != Removed).Select(e => e["language"] as JObject)
                .Select(l => new BazarrDownload((string)l?["code2"], (bool?)l?["hi"] ?? false, (bool?)l?["forced"] ?? false)).ToList();
        }

        public async Task<IReadOnlyList<BazarrJob>> JobsAsync(BazarrSettings settings) =>
            ((await ReadAsync(settings, "system/jobs"))["data"] ?? new JArray()).Select(j => new BazarrJob(
                (int)j["job_id"],
                (string)j["job_name"],
                (string)j["status"] is not ("pending" or "running"),
                (string)j["status"] == "failed")).ToList();

        public Task SearchAsync(BazarrSettings settings, BazarrVideo video, string language, SubtitleKind kind)
        {
            var resource = video.IsMovie ? "movies/subtitles" : "episodes/subtitles";
            var ids = video.IsMovie
                ? new (string, object)[] { ("radarrid", video.TitleId) }
                : new (string, object)[] { ("seriesid", video.TitleId), ("episodeid", video.EpisodeId) };
            var options = new (string, object)[] { ("language", language), ("hi", Flag(kind == SubtitleKind.Sdh)), ("forced", Flag(kind == SubtitleKind.Forced)) };

            return SendAsync(settings, HttpMethod.Patch, resource, ids.Concat(options));
        }

        private static string Flag(bool on) => on ? "true" : "false";

        private async Task<JToken> ReadAsync(BazarrSettings settings, string resource, params (string Name, object Value)[] query)
        {
            var content = await SendAsync(settings, HttpMethod.Get, resource, query);

            try
            {
                return JToken.Parse(content);
            }
            catch (Newtonsoft.Json.JsonException ex)
            {
                throw new SubtitleException(SubtitleText.AnsweredOddly(settings.Url), ex);
            }
        }

        private async Task<string> SendAsync(BazarrSettings settings, HttpMethod method, string resource, IEnumerable<(string Name, object Value)> query)
        {
            try
            {
                var builder = new HttpRequestBuilder($"{settings.Url.Trim().TrimEnd('/')}/api/{resource}").SetHeader("X-API-KEY", settings.ApiKey).Accept(HttpAccept.Json);

                foreach (var (name, value) in query)
                {
                    builder.AddQueryParam(name, value);
                }

                var request = builder.Build();
                request.Method = method;

                return (await _http.ExecuteAsync(request)).Content;
            }
            catch (HttpException ex) when (ex.Response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                throw new SubtitleKeyException(ex);
            }
            catch (HttpException ex)
            {
                throw new SubtitleException(SubtitleText.Refused(settings.Url, (int)ex.Response.StatusCode), ex);
            }
            catch (Exception ex) when (ex is not SubtitleException)
            {
                throw new SubtitleException(SubtitleText.Unreachable(settings.Url, ex.GetBaseException().Message), ex);
            }
        }
    }

    // The API key isn't the one the app has.
    public class SubtitleKeyException : SubtitleException
    {
        public SubtitleKeyException(Exception inner)
            : base(SubtitleText.WrongKey, inner)
        {
        }
    }
}
