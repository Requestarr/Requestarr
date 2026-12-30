using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NzbDrone.Common.Http;

namespace Requestarr.Core.Announcements
{
    // The newest version of a kind that has been out for a day, and every change up to it.
    public record PublishedChangelog(DateTime Published, ChangelogSource Changes);

    public interface IReleaseFeed
    {
        // Null when this server doesn't look (dev and QA), or none has been out long enough. Throws when it can't be read.
        Task<PublishedChangelog> ReadAsync();
    }

    // What GitHub shows anyone of Requestarr's releases: when each finished publishing (the Image workflow's runs) and the
    // changelog of the commit it was made from. Servers of every age read these, so neither can move or change shape
    // (docs/development.md#new-versions).
    public class ReleaseFeed : IReleaseFeed
    {
        // Dev and QA only: a changelog read as what's published, to see the notice without a release.
        public const string StandInVariable = "REQUESTARR_NEW_VERSION_STAND_IN";

        // Long enough for a server that updates itself to have done so.
        public static readonly TimeSpan OutFor = TimeSpan.FromDays(1);

        private const string Runs = "https://api.github.com/repos/Requestarr/Requestarr/actions/workflows/image.yml/runs";
        private const string Files = "https://raw.githubusercontent.com/Requestarr/Requestarr";
        private const int RunsRead = 30;

        private static readonly TimeSpan AnswersWithin = TimeSpan.FromSeconds(20);
        private static readonly Regex Commit = new("^[0-9a-f]{40}$");

        private readonly IHttpClient _http;
        private readonly IReleaseEnvironment _environment;

        public ReleaseFeed(IHttpClient http, IReleaseEnvironment environment)
        {
            _http = http;
            _environment = environment;
        }

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;
        public Func<string, string> Variable { get; set; } = Environment.GetEnvironmentVariable;

        // The branch each kind is published from; null for a server that doesn't look.
        private string Branch => _environment.IconSet switch
        {
            ReleaseEnvironment.Production => "main",
            ReleaseEnvironment.Beta => "staging",
            _ => null
        };

        public async Task<PublishedChangelog> ReadAsync()
        {
            if (Branch is not { } branch)
            {
                return StandIn();
            }

            var url = $"{Runs}?branch={branch}&event=push&status=success&per_page={RunsRead}";
            var runs = (JArray)JObject.Parse(await GetAsync(url))["workflow_runs"];
            var run = runs.FirstOrDefault(r => (DateTime)r["updated_at"] <= Clock() - OutFor);

            if (run == null)
            {
                return null;
            }

            var commit = (string)run["head_sha"] ?? string.Empty;

            if (!Commit.IsMatch(commit))
            {
                throw new InvalidDataException("GitHub named no commit for the newest version");
            }

            return new PublishedChangelog((DateTime)run["updated_at"], ChangelogSource.FromMarkdown(await GetAsync($"{Files}/{commit}/CHANGELOG.md")));
        }

        private PublishedChangelog StandIn() =>
            Variable(StandInVariable) is { Length: > 0 } changelog
                ? new PublishedChangelog(Clock() - OutFor, ChangelogSource.FromMarkdown(changelog))
                : null;

        // Says nothing of the server: Servarr's own user agent has its version and system in it.
        private async Task<string> GetAsync(string url)
        {
            var request = new HttpRequestBuilder(url).SetHeader("User-Agent", "Requestarr").Build();
            request.RequestTimeout = AnswersWithin;
            request.LogHttpError = false;

            return (await _http.GetAsync(request)).Content;
        }
    }
}
