using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NzbDrone.Common.EnvironmentInfo;
using Requestarr.Core.Announcements;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Qa;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.SeriesFixes
{
    // A request whose title has its fix now, for the link beside the fix.
    public record SeriesFixUse(int RequestId, string Label);

    // One fix on the Series Fixes page, read-only: what it is, the app and title it's for (by ID), its terms, whether an
    // admin added it here before fixes shipped, and the requests using it.
    public record SeriesFixEntry(string Name, string Description, string App, string Title, string IdName, int ExternalId,
                                 IReadOnlyList<string> MustContain, IReadOnlyList<string> MustNotContain, bool Added, IReadOnlyList<SeriesFixUse> Uses);

    // A Sonarr or Radarr connection a fix can be submitted from.
    public record SeriesFixConnection(int Id, string Name, string App);

    // The page: every fix, the connections to submit one from, and whether a submission can be filed here (the GitHub
    // issues token is set) or only copied.
    public record SeriesFixPageModel(IReadOnlyList<SeriesFixEntry> Fixes, IReadOnlyList<SeriesFixConnection> Connections, bool CanFile);

    // A title in a connection's library, by the ID a fix is tied to (TheTVDB's for a show, TMDB's for a movie).
    public record SeriesFixTitle(int ExternalId, string Title);

    public record SeriesFixTerms(IReadOnlyList<string> MustContain, IReadOnlyList<string> MustNotContain);

    // What an admin submits: the title (by connection and ID), the terms, and the fix's name, description and why.
    public record SeriesFixSubmission(int ConnectionId, int ExternalId, string Name, string Description, string Why, List<string> MustContain, List<string> MustNotContain);

    // The issue exactly as it would be filed, or why it can't be.
    public record SeriesFixIssue(string Title, string Body, IReadOnlyList<string> Labels);

    public interface ISeriesFixPage
    {
        SeriesFixPageModel Get();

        Task<IReadOnlyList<SeriesFixTitle>> LibraryAsync(int connectionId);

        // What the title's app already holds for it: the terms of the release profiles on the title's tags, except
        // Requestarr's anime language ones.
        Task<SeriesFixTerms> PrefillAsync(int connectionId, int externalId);

        Task<(SeriesFixIssue Issue, string Problem)> PreviewAsync(SeriesFixSubmission submission);

        // Files it as a GitHub issue for review; the issue's address, or why it wasn't filed.
        Task<ServiceResult> SubmitAsync(SeriesFixSubmission submission, Actor admin);
    }

    // Settings, Series Fixes: the fixes Requestarr comes with (and those added here before they shipped), and a fix for
    // another title submitted for review as a GitHub issue, as Report a problem files bug reports. The issue holds only
    // what the admin typed and the title's app, title, ID and terms, with Requestarr's version: never an address, key or
    // username. Nothing in the install changes: an accepted fix ships in a later build.
    public class SeriesFixPage : ISeriesFixPage
    {
        public const string Label = "series-fix";

        private const string AnimeProfilePrefix = "Requestarr: ";
        private const string NotAConnection = "Choose a Sonarr or Radarr connection.";

        private readonly ISeriesFixCatalog _catalog;
        private readonly IRequestRepository _requests;
        private readonly IBackendService _backends;
        private readonly ISonarrApi _sonarr;
        private readonly IRadarrApi _radarr;
        private readonly IBugReportSettings _github;
        private readonly IGitHubIssues _issues;
        private readonly IReleaseEnvironment _environment;
        private readonly IAuditService _audit;

        public SeriesFixPage(ISeriesFixCatalog catalog,
                             IRequestRepository requests,
                             IBackendService backends,
                             ISonarrApi sonarr,
                             IRadarrApi radarr,
                             IBugReportSettings github,
                             IGitHubIssues issues,
                             IReleaseEnvironment environment,
                             IAuditService audit)
        {
            _catalog = catalog;
            _requests = requests;
            _backends = backends;
            _sonarr = sonarr;
            _radarr = radarr;
            _github = github;
            _issues = issues;
            _environment = environment;
            _audit = audit;
        }

        public SeriesFixPageModel Get() =>
            new(_catalog.All().Select(Entry).ToList(),
                Connections().Select(c => new SeriesFixConnection(c.Id, c.Name, c.Implementation)).ToList(),
                _github.Token != null);

        public async Task<IReadOnlyList<SeriesFixTitle>> LibraryAsync(int connectionId)
        {
            if (Connection(connectionId) is not { } instance)
            {
                return Array.Empty<SeriesFixTitle>();
            }

            var library = await LibraryApi(instance).GetLibraryAsync(instance.Config);

            return library
                .Where(t => ExternalIdOf(instance, t).HasValue)
                .Select(t => new SeriesFixTitle(ExternalIdOf(instance, t).Value, Titles.WithYear(t.Title, t.Year)))
                .OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public async Task<SeriesFixTerms> PrefillAsync(int connectionId, int externalId)
        {
            if (Connection(connectionId) is not { } instance)
            {
                return new SeriesFixTerms(Array.Empty<string>(), Array.Empty<string>());
            }

            var api = ApiFor(instance);

            if (await api.FindTaggedAsync(instance.Config, externalId) is not { } item)
            {
                return new SeriesFixTerms(Array.Empty<string>(), Array.Empty<string>());
            }

            var profiles = (await api.GetReleaseProfilesAsync(instance.Config))
                .Where(p => p.Enabled && p.Tags.Intersect(item.Tags).Any() && !p.Name.StartsWith(AnimeProfilePrefix, StringComparison.OrdinalIgnoreCase))
                .ToList();

            return new SeriesFixTerms(Distinct(profiles.SelectMany(p => p.Required)), Distinct(profiles.SelectMany(p => p.Ignored)));
        }

        public async Task<(SeriesFixIssue Issue, string Problem)> PreviewAsync(SeriesFixSubmission submission)
        {
            if (Missing(submission) is { } missing)
            {
                return (null, missing);
            }

            if (Connection(submission.ConnectionId) is not { } instance)
            {
                return (null, NotAConnection);
            }

            var title = (await LibraryAsync(instance.Id)).FirstOrDefault(t => t.ExternalId == submission.ExternalId);

            return title == null
                ? (null, $"{instance.Name} doesn't have that title any more. Choose it again.")
                : (SeriesFixText.Issue(instance.Implementation, title.Title, submission, _environment.Shown(BuildInfo.Version), _environment.IconSet), null);
        }

        public async Task<ServiceResult> SubmitAsync(SeriesFixSubmission submission, Actor admin)
        {
            var (issue, problem) = await PreviewAsync(submission);

            if (problem != null)
            {
                return ServiceResult.Fail(problem);
            }

            if (_github.Token == null)
            {
                return ServiceResult.Fail(SeriesFixText.NoToken);
            }

            var filed = await _issues.CreateAsync(_github.Repository, _github.Token, issue.Title, issue.Body, issue.Labels, CancellationToken.None);

            if (filed.Issue == null)
            {
                return ServiceResult.Fail($"It wasn't filed: {filed.Problem}. Copy the text and file it by hand.");
            }

            _audit.Record(admin, "seriesfix.submitted", "title", submission.ExternalId.ToString(), $"{submission.Name.Trim()}: filed for review as issue #{filed.Issue.Number}");

            return ServiceResult.Ok($"Filed for review: {filed.Issue.Url}");
        }

        private SeriesFixEntry Entry(TitleFix fix) =>
            new(fix.Name,
                fix.Description,
                BackendImplementations.ForContentType(fix.ContentType),
                fix.Title,
                fix.ContentType == ContentType.Movie ? "TMDB" : "TheTVDB",
                fix.ExternalId,
                fix.MustContain,
                fix.MustNotContain,
                fix.AddedId.HasValue,
                _requests.ForTitle(fix.ContentType, fix.ExternalId)
                    .Where(r => r.IsActive && r.AppliedFix != null)
                    .OrderBy(r => r.Id)
                    .Select(r => new SeriesFixUse(r.Id, r.Label))
                    .ToList());

        // The enabled Sonarr and Radarr connections, by name.
        private IReadOnlyList<BackendInstance> Connections() =>
            _backends.All()
                .Where(b => b.Enable && (b.Implementation == BackendImplementations.Sonarr || b.Implementation == BackendImplementations.Radarr))
                .OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

        private BackendInstance Connection(int id) => Connections().FirstOrDefault(c => c.Id == id);

        private IReleaseProfileApi ApiFor(BackendInstance instance) =>
            instance.Implementation == BackendImplementations.Radarr ? _radarr : _sonarr;

        private IBackendApi LibraryApi(BackendInstance instance) =>
            instance.Implementation == BackendImplementations.Radarr ? _radarr : _sonarr;

        private static int? ExternalIdOf(BackendInstance instance, LibraryTitle title) =>
            instance.Implementation == BackendImplementations.Radarr ? title.TmdbId : title.TvdbId;

        private static IReadOnlyList<string> Distinct(IEnumerable<string> terms) =>
            terms.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        private static string Missing(SeriesFixSubmission submission)
        {
            if (submission == null || submission.ExternalId <= 0)
            {
                return "Choose the title the fix is for.";
            }

            if (new[] { submission.Name, submission.Description, submission.Why }.Any(string.IsNullOrWhiteSpace))
            {
                return "Give the fix a name, a description and why it's needed.";
            }

            return Distinct(submission.MustContain ?? new List<string>()).Any() || Distinct(submission.MustNotContain ?? new List<string>()).Any()
                ? null
                : "Add what its releases must contain or must not contain.";
        }
    }

    // The issue a submitted fix becomes.
    public static class SeriesFixText
    {
        public const string NoToken = "Requestarr has no GitHub issues token here, so it can't file this. Copy the text and file it as a new issue on Requestarr's GitHub.";

        public static SeriesFixIssue Issue(string app, string title, SeriesFixSubmission submission, string version, string environment)
        {
            var idName = app == BackendImplementations.Radarr ? "TMDB" : "TheTVDB";
            var labels = new List<string> { SeriesFixPage.Label };

            // The dev server tries the feature out: its issues are marked as tests, as bug reports are.
            if (environment == "dev")
            {
                labels.Add("test");
            }

            var body =
                $"**{Clean(submission.Name)}**\n\n{Clean(submission.Description)}\n\n" +
                $"**Why**\n\n{Clean(submission.Why)}\n\n" +
                "| | |\n|---|---|\n" +
                $"| App | {app} |\n" +
                $"| Title | {QaText.NoPings(title)} |\n" +
                $"| {idName} ID | {submission.ExternalId} |\n" +
                $"| Must contain | {Terms(submission.MustContain)} |\n" +
                $"| Must not contain | {Terms(submission.MustNotContain)} |\n" +
                $"| Requestarr | {version} |\n\n" +
                "_Sent with Requestarr's Submit a fix button._";

            return new SeriesFixIssue($"Series fix: {Clean(submission.Name)} ({idName} {submission.ExternalId})", body, labels);
        }

        private static string Clean(string text) => QaText.NoPings(text?.Trim());

        private static string Terms(IEnumerable<string> terms)
        {
            var list = (terms ?? Enumerable.Empty<string>()).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => QaText.NoPings(t.Trim().Replace("|", "\\|"))).ToList();
            return list.Any() ? string.Join(", ", list) : "nothing";
        }
    }
}
