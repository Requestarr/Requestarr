using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Requestarr.Core.Access;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Library;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Portal
{
    // One line of Requestarr's audit log as the portal shows it: what happened and who did it, and what it was about,
    // with the request, member or library page it opens.
    public record PortalAuditEntry(DateTime At, string What, string Who, string Detail, string About, int? RequestId, int? MemberId)
    {
        // A title nobody requested that's still in the library.
        public PortalLibraryRef Library { get; init; }
    }

    // Each filter is optional: words the member, the title or the action contains, and when it starts and ends (the
    // web app sends the admin's own days, from midnight to midnight where they are). Kind is History's Filter menu pick:
    // PortalAuditLog.SettingsChanges, or everything.
    public record PortalAuditFilter(string Member, string Title, string Action, DateTime? From, DateTime? To, string Kind = null);

    public record PortalSearchResults(IReadOnlyList<PortalRequest> Requests, IReadOnlyList<PortalMember> Members);

    public interface IPortalAuditLog
    {
        // Newest first, at most a page.
        IReadOnlyList<PortalAuditEntry> Find(PortalAuditFilter filter);

        // The header search: requests by title, members by name or Discord username.
        PortalSearchResults Search(string term);
    }

    public class PortalAuditLog : IPortalAuditLog
    {
        // As many lines as the log answers without paging; a narrower filter finds older ones. Paged, it finds them all.
        public const int PageSize = 500;

        // Results per kind in the header search.
        public const int SearchLimit = 8;

        // History's Settings changes filter: the changes to Requestarr's settings and to its media manager connections.
        public const string SettingsChanges = "settings";

        private static readonly string[] SettingsChangeTargets = { "settings", "instance" };

        private readonly IAuditRepository _audit;
        private readonly IRequestRepository _requests;
        private readonly IRequestarrUserRepository _users;
        private readonly IUserIdentityRepository _identities;
        private readonly IRemovalProposalRepository _removals;
        private readonly IAccessRequestRepository _accessRequests;
        private readonly IBackendRepository _backends;
        private readonly ILibraryTitles _titles;
        private readonly IPortalQueries _queries;

        public PortalAuditLog(IAuditRepository audit,
                              IRequestRepository requests,
                              IRequestarrUserRepository users,
                              IUserIdentityRepository identities,
                              IRemovalProposalRepository removals,
                              IAccessRequestRepository accessRequests,
                              IBackendRepository backends,
                              ILibraryTitles titles,
                              IPortalQueries queries)
        {
            _audit = audit;
            _requests = requests;
            _users = users;
            _identities = identities;
            _removals = removals;
            _accessRequests = accessRequests;
            _backends = backends;
            _titles = titles;
            _queries = queries;
        }

        public IReadOnlyList<PortalAuditEntry> Find(PortalAuditFilter filter)
        {
            var users = _users.All();
            var instances = _backends.Known();
            var library = _titles.KnownAsync(instances.Where(i => i.Enable).ToList()).GetAwaiter().GetResult();
            var about = new Subjects(_requests.All(), users, _removals.All(), _accessRequests.All(), instances, library, _audit.ForAction(RequestService.DeleteRecordAction));
            var names = users.ToDictionary(u => u.Id, u => u.DisplayName);
            var discordNames = PortalText.DiscordNames(_identities.All(), names);

            return _audit.All()
                .Where(e => filter.Kind != SettingsChanges || SettingsChangeTargets.Contains(e.TargetType))
                .Where(e => (filter.From == null || e.Timestamp >= filter.From.Value.ToUniversalTime()) && (filter.To == null || e.Timestamp < filter.To.Value.ToUniversalTime()))
                .OrderByDescending(e => e.Id)
                .Select(e => about.Line(e, PortalText.Event(e, names, discordNames)))
                .Where(l => Contains(l.Entry.Who, filter.Member) || (l.Entry.MemberId.HasValue && Contains(l.Entry.About, filter.Member)))
                .Where(l => l.IsTitle ? Contains(l.Entry.About, filter.Title) : string.IsNullOrWhiteSpace(filter.Title))
                .Where(l => Contains(l.Entry.What, filter.Action))
                .Select(l => l.Entry)
                .ToList();
        }

        public PortalSearchResults Search(string term)
        {
            if (string.IsNullOrWhiteSpace(term))
            {
                return new PortalSearchResults(new List<PortalRequest>(), new List<PortalMember>());
            }

            var requests = _queries.Requests().Where(r => Contains(r.Title, term)).Take(SearchLimit).ToList();
            var formerNames = _audit.ForAction(MemberNameService.RenameAction).ToLookup(e => e.TargetId, e => MemberNameService.FormerNames(e.Detail));
            var members = _queries.Members().Where(m => IsMember(m, term, formerNames[m.Id.ToString()].SelectMany(n => n))).Take(SearchLimit).ToList();

            return new PortalSearchResults(requests, members);
        }

        // A member is found by their names now, a name they had before, or their Discord ID.
        private static bool IsMember(PortalMember member, string term, IEnumerable<string> formerNames) =>
            Contains(member.Name, term) || Contains(member.DiscordName, term) || member.DiscordId == term.Trim() || formerNames.Any(n => Contains(n, term));

        // An empty filter matches everything.
        private static bool Contains(string value, string filter) =>
            string.IsNullOrWhiteSpace(filter) || (value ?? string.Empty).Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase);

        // What each kind of entry is about, by the target it recorded.
        private sealed class Subjects
        {
            // What /replace recorded before it named the title it was about.
            private const string OldReplaceTarget = "episode";

            // "Mission: Impossible (1996)", and not "Radiohead: moved back from another (2020)".
            private static readonly Regex NameWithYear = new(@"^[^:]+?(: [^:a-z][^:]*?)? \(\d{4}\)");

            // "Man on Fire on Radarr: …" is "Man on Fire".
            private static readonly Regex NameAlone = new(@"^[^:]+(?= on [^:]+: )|^.+?(?= on |: |$)");

            private readonly Dictionary<int, Request> _requests;
            private readonly Dictionary<int, RequestarrUser> _users;
            private readonly Dictionary<int, RemovalProposal> _removals;
            private readonly Dictionary<int, AccessRequest> _accessRequests;
            private readonly Dictionary<int, BackendInstance> _instances;
            private readonly Dictionary<PortalLibraryRef, Request> _requested;

            // What the library has now, by its name.
            private readonly Dictionary<PortalLibraryRef, string> _library;

            // Someone who isn't a member (a paused person, by their Discord account): the name they last asked to join with.
            private readonly Dictionary<string, string> _askedAs;
            private readonly Dictionary<string, string> _deleted;

            // deleted: the entries for history records that left with their removal, whose detail is the title it had.
            public Subjects(
                IEnumerable<Request> requests,
                IEnumerable<RequestarrUser> users,
                IEnumerable<RemovalProposal> removals,
                IEnumerable<AccessRequest> accessRequests,
                IEnumerable<BackendInstance> instances,
                IEnumerable<KnownLibrary> library,
                IEnumerable<AuditEntry> deleted)
            {
                _deleted = deleted.GroupBy(e => e.TargetId).ToDictionary(g => g.Key, g => g.Last().Detail);
                _requests = requests.ToDictionary(r => r.Id);
                _requested = _requests.Values.Select(r => (Ref: PortalLibraryRef.Of(r.BackendId, r.ExternalItemId), Request: r)).Where(r => r.Ref != null)
                    .GroupBy(r => r.Ref).ToDictionary(g => g.Key, g => g.Last().Request);
                _library = library.SelectMany(l => l.Titles.Select(t => (Ref: new PortalLibraryRef(l.Instance.Id, t.Id), Name: Titles.WithYear(t.Title, t.Year))))
                    .DistinctBy(t => t.Ref).ToDictionary(t => t.Ref, t => t.Name);
                _users = users.ToDictionary(u => u.Id);
                _removals = removals.ToDictionary(r => r.Id);
                _accessRequests = accessRequests.ToDictionary(r => r.Id);
                _askedAs = _accessRequests.Values.OrderBy(r => r.Requested).GroupBy(r => r.DiscordUserId ?? string.Empty).ToDictionary(g => g.Key, g => g.Last().DisplayName ?? g.Last().Username);
                _instances = instances.ToDictionary(i => i.Id);
            }

            // IsTitle: the entry is about a title (a request or a removal), which the title filter searches.
            public (PortalAuditEntry Entry, bool IsTitle) Line(AuditEntry entry, PortalEvent shown)
            {
                var id = int.TryParse(entry.TargetId, out var parsed) ? parsed : (int?)null;
                var isTitle = entry.TargetType is "request" or "removal" or "title" or OldReplaceTarget;
                var line = new PortalAuditEntry(shown.At, shown.What, shown.Who, shown.Detail, null, null, null);

                if (LibraryRefOf(entry, id) is { } title)
                {
                    return (AboutTitle(line, entry, title), isTitle);
                }

                var (about, requestId, memberId) = entry.TargetType == OldReplaceTarget
                    ? (NameIn(entry.Detail), null, null)
                    : About(entry.TargetType, id, entry.TargetId);

                return (line with { About = about, RequestId = requestId, MemberId = memberId }, isTitle);
            }

            // A title in an app: recorded as "{instance}:{title}", or the title of a removal nobody requested.
            private PortalLibraryRef LibraryRefOf(AuditEntry entry, int? id)
            {
                if (entry.TargetType == "removal" && id.HasValue && _removals.TryGetValue(id.Value, out var removal) && removal.RequestId == null)
                {
                    return PortalLibraryRef.Of(removal.BackendId, removal.ExternalItemId);
                }

                var parts = (entry.TargetId ?? string.Empty).Split(':');

                return entry.TargetType == "title" && parts.Length == 2 && int.TryParse(parts[0], out var instance) && int.TryParse(parts[1], out var item)
                    ? PortalLibraryRef.Of(instance, item)
                    : null;
            }

            private PortalAuditEntry AboutTitle(PortalAuditEntry line, AuditEntry entry, PortalLibraryRef title)
            {
                if (_requested.TryGetValue(title, out var request))
                {
                    return line with { About = request.Label, RequestId = request.Id };
                }

                var isThere = _library.TryGetValue(title, out var name);
                name ??= entry.TargetType == "removal" ? _removals[int.Parse(entry.TargetId)].Label : NameIn(entry.Detail);

                return line with { About = name, Library = isThere ? title : null };
            }

            // A title that's gone is still named in what was recorded: "Severance (2022) S1E2 on Sonarr: picture problem".
            private static string NameIn(string detail)
            {
                var recorded = detail ?? string.Empty;

                return NameWithYear.Match(recorded) is { Success: true } withYear ? withYear.Value : NameAlone.Match(recorded).Value;
            }

            private (string About, int? RequestId, int? MemberId) About(string type, int? id, string raw) => type switch
            {
                "request" when id.HasValue && _requests.TryGetValue(id.Value, out var request) => (request.Label, request.Id, null),
                "request" when _deleted.TryGetValue(raw, out var title) => (title, null, null),
                "removal" when id.HasValue && _removals.TryGetValue(id.Value, out var removal) => (removal.Label, removal.RequestId, null),
                "user" when id.HasValue && _users.TryGetValue(id.Value, out var user) => (user.DisplayName, null, user.Id),
                "access-request" when id.HasValue && _accessRequests.TryGetValue(id.Value, out var asked) => (asked.DisplayName ?? asked.Username, null, null),
                "member" => (_askedAs.GetValueOrDefault(raw, raw), null, null),
                "instance" when id.HasValue && _instances.TryGetValue(id.Value, out var instance) => (instance.Name, null, null),
                "settings" => ("Settings", null, null),
                _ => (raw, null, null)
            };
        }
    }
}
