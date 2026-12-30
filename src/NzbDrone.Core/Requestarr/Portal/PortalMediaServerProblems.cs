using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using Requestarr.Core.Backends;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Portal
{
    // Something wrong on the media server: what, what each side says and why (Says, Why), and what the button will do or
    // the admin can do (Plan). Button: what it says, null when there's none; Question: what's asked before it's done.
    // AskedBy: the members who asked for it with /repair, and why. Reason: why it couldn't be put right when that was last
    // tried. Library: null for a folder, or a title no app has.
    public record PortalMediaServerProblem(int Id, ContentType ContentType, string Title, string Problem, string Says, string Why, string Plan,
                                           string Button, string Question, string AskedBy, string Reason, DateTime Found, bool IsFixing, bool IsIgnored, PortalLibraryRef Library);

    // The rest of what's known of it. Sides: what the files say for each title. App and AppUrl: whose title it is, and its
    // page there; ServerUrl: the entry the server has it under. A link is null when there's no such page.
    public record PortalMediaServerProblemDetails(PortalMediaServerProblem Row, string Folder, IReadOnlyList<string> Files, string ShownAs, IReadOnlyList<string> Sides,
                                                  string App, string AppUrl, string ServerUrl, DateTime? Tried);

    public interface IPortalMediaServerProblems
    {
        // Those of one type, or of all; the ignored ones on their own.
        IEnumerable<PortalMediaServerProblem> Rows(ContentType? type, bool isIgnored);

        Task<PortalMediaServerProblemDetails> DetailsAsync(int id);
    }

    public class PortalMediaServerProblems : IPortalMediaServerProblems
    {
        private readonly IMediaServerProblems _problems;
        private readonly IMediaServerFactory _servers;
        private readonly IBackendService _backends;
        private readonly Logger _logger;

        public PortalMediaServerProblems(IMediaServerProblems problems, IMediaServerFactory servers, IBackendService backends, Logger logger)
        {
            _problems = problems;
            _servers = servers;
            _backends = backends;
            _logger = logger;
        }

        public IEnumerable<PortalMediaServerProblem> Rows(ContentType? type, bool isIgnored)
        {
            var servers = _servers.All().ToDictionary(s => s.Id, s => s.Kind);

            return (isIgnored ? _problems.Ignored() : _problems.All())
                .Where(p => type == null || p.ContentType == type)
                .Select(p => Row(p, servers.GetValueOrDefault(p.ServerId)));
        }

        public async Task<PortalMediaServerProblemDetails> DetailsAsync(int id)
        {
            if (_problems.Find(id) is not { } problem)
            {
                return null;
            }

            var instance = _backends.Find(problem.BackendId);
            var server = _servers.All().FirstOrDefault(s => s.Id == problem.ServerId);

            return new PortalMediaServerProblemDetails(
                Row(problem, server?.Kind),
                problem.Folder,
                problem.Files,
                problem.ShownAs,
                problem.Sides,
                instance?.Name,
                await AppUrlAsync(instance, problem),
                server != null && problem.ShownKey != null ? _servers.GetInstance(server).PageOf(problem.ShownKey) : null,
                problem.Tried);
        }

        private static PortalMediaServerProblem Row(MediaServerProblem problem, string server) => new(
            problem.Id,
            problem.ContentType,
            problem.Title,
            problem.Problem,
            problem.Says,
            problem.Why,
            problem.Plan,
            MediaServerProblemText.ButtonOf(problem, server),
            MediaServerProblemText.QuestionOf(problem),
            MediaServerProblemText.AskedBy(problem),
            problem.Reason,
            problem.Found,
            problem.IsWaiting,
            problem.State == MediaServerProblemState.Ignored,
            PortalLibraryRef.Of(problem.BackendId, problem.ItemId));

        // Asked of the app now: a title's address there can change.
        private async Task<string> AppUrlAsync(BackendInstance instance, MediaServerProblem problem)
        {
            if (instance == null)
            {
                return null;
            }

            try
            {
                return await _backends.ApiFor(instance).GetItemAsync(instance.Config, problem.ItemId) is { } title ? TitleLinks.Find(instance, title).Url : null;
            }
            catch (BackendException ex)
            {
                _logger.Debug(ex, "{0} couldn't say where {1} is", instance.Name, problem.Title);
                return null;
            }
        }
    }
}
