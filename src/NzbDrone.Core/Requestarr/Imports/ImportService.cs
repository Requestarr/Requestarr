using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Audit;
using Requestarr.Core.Availability;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Music;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Imports
{
    public enum ImportJobState
    {
        Reading,
        Ready,

        // Confirmed, written by its command (ImportRequestrrCommand) in System, then Tasks.
        Importing,

        // Everything's written; what each request's title has downloaded is being looked up.
        Checking,
        Failed,
        Imported
    }

    public record ImportProgress([property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] ulong ChannelId, string Name, int Read, bool Done);

    // A chosen role: how many people hold it, once they've been read.
    public record ImportRoleProgress([property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] ulong RoleId, int Members, bool Done);

    // NotInLibrary: of the requests, those kept as history only. Linked: earlier ones the library has now.
    public record ImportResult(int Requests, int NotInLibrary, int Followers, int People, int Linked);

    // An import as the page follows it: reading the channels (with how far each has got) and who holds the roles, then the
    // preview, then what was written. Problem: why it stopped, in words. Warning: something the preview may be missing
    // because of it.
    public record ImportJobView(Guid Id, ImportJobState State, IReadOnlyList<ImportProgress> Channels, IReadOnlyList<ImportRoleProgress> Roles, string Problem, string Warning, ImportPlan Plan,
                                ImportResult Result);

    public interface IImportService
    {
        Task<ImportAccess> AccessAsync();
        Task<IReadOnlyList<ImportChannel>> ReadableChannelsAsync();
        Task<IReadOnlyList<ImportRole>> RolesAsync();

        // Checks every channel and role, then reads them in the background. Each channel is read once and kept for the
        // next preview; a role's members are read each time. Nothing is written until ConfirmAsync.
        Task<ImportJobView> StartPreviewAsync(IReadOnlyList<ulong> channelIds, IReadOnlyList<ulong> roleIds = null);
        ImportJobView Job(Guid id);

        // Writes the preview, worked out again against what Requestarr has now (an earlier run, a request made since).
        Task<ImportJobView> ConfirmAsync(Guid id, Actor admin);
    }

    // Imports past requests from another request bot's channels (Requestrr): who asked for what, when, and how it ended,
    // matched to Sonarr and Radarr by ID. Discord is only read; nothing is posted anywhere, here or there.
    public class ImportService : IImportService, IExecute<ImportRequestrrCommand>
    {
        public const string ImportAction = "import.requestrr";
        public const string ImportedAction = "request.imported";
        public const string LinkedAction = "request.linked";

        // Up to this many people are looked up in Requestarr's server one at a time; more (a big role), and its member list
        // is read once instead, a thousand to a page.
        private const int OneByOne = 100;

        private readonly ConcurrentDictionary<Guid, PreviewJob> _jobs = new();

        // Each channel's history, read once and kept until Requestarr restarts (ChannelRead).
        private readonly ConcurrentDictionary<ulong, Lazy<ChannelRead>> _reads = new();

        // Whether each channel has Requestrr's replies (HasSourceRepliesAsync).
        private readonly ConcurrentDictionary<ulong, Lazy<Task<bool>>> _probes = new();

        // How long an import's history waits for the first check: a Sonarr or Radarr that doesn't answer doesn't hold it up.
        private static readonly TimeSpan FirstCheckWait = TimeSpan.FromMinutes(10);

        // One import writes at a time, whichever preview it confirms: each plans again inside, so a second confirm (a
        // double click, two tabs, two previews of the same channels) finds the first one's messages already imported.
        private readonly SemaphoreSlim _writing = new(1, 1);
        private readonly IChannelHistory _history;
        private readonly IImportSource _source;
        private readonly IBackendService _backends;
        private readonly IRequestRepository _requests;
        private readonly IRequestSubscriberRepository _subscribers;
        private readonly IRemovalProposalRepository _removals;
        private readonly IUserIdentityRepository _identities;
        private readonly IUserManagementService _users;
        private readonly IImportedMessageRepository _imported;
        private readonly IAuditRepository _auditLog;
        private readonly IAuditService _audit;
        private readonly IRequestarrUserRepository _records;
        private readonly IDiscordGuildGateway _discord;
        private readonly IRequestMediaService _media;
        private readonly IMemberNameService _names;
        private readonly IManageCommandQueue _commands;
        private readonly IEventAggregator _events;
        private readonly IAvailabilityService _availability;
        private readonly IMusicKeyService _musicKeys;
        private readonly Logger _logger;

        public ImportService(IChannelHistory history,
                             IBackendService backends,
                             IRequestRepository requests,
                             IRequestSubscriberRepository subscribers,
                             IRemovalProposalRepository removals,
                             IUserIdentityRepository identities,
                             IUserManagementService users,
                             IImportedMessageRepository imported,
                             IAuditRepository auditLog,
                             IAuditService audit,
                             IRequestarrUserRepository records,
                             IDiscordGuildGateway discord,
                             IRequestMediaService media,
                             IMemberNameService names,
                             IManageCommandQueue commands,
                             IEventAggregator events,
                             IAvailabilityService availability,
                             IMusicKeyService musicKeys,
                             Logger logger)
        {
            _history = history;
            _source = new RequestrrSource();
            _backends = backends;
            _requests = requests;
            _subscribers = subscribers;
            _removals = removals;
            _identities = identities;
            _users = users;
            _imported = imported;
            _auditLog = auditLog;
            _audit = audit;
            _records = records;
            _discord = discord;
            _media = media;
            _names = names;
            _commands = commands;
            _events = events;
            _availability = availability;
            _musicKeys = musicKeys;
            _logger = logger;
        }

        public Task<ImportAccess> AccessAsync() => _history.AccessAsync();

        // Every channel the bot can read, each marked when Requestrr answered there, so the page can list those first.
        public async Task<IReadOnlyList<ImportChannel>> ReadableChannelsAsync()
        {
            var channels = await _history.ReadableChannelsAsync();
            var found = await Task.WhenAll(channels.Select(c => HasSourceRepliesAsync(c.Id)));

            return channels.Select((c, i) => c with { HasSourceReplies = found[i] }).ToList();
        }

        // Whether the channel's newest page has one of Requestrr's replies: one read of Discord per channel, kept until
        // Requestarr restarts. A channel that couldn't be read counts as no, and is asked again next time.
        private Task<bool> HasSourceRepliesAsync(ulong channelId) =>
            _probes.GetOrAdd(channelId, id => new Lazy<Task<bool>>(() => ProbeAsync(id))).Value;

        private async Task<bool> ProbeAsync(ulong channelId)
        {
            try
            {
                var newest = await _history.ReadAsync(channelId, null);
                return newest.Any(m => _source.Read(m).Kind != SourceMessageKind.Other);
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Couldn't look for Requestrr's replies in channel {0}", channelId);
                _probes.TryRemove(channelId, out _);
                return false;
            }
        }

        public Task<IReadOnlyList<ImportRole>> RolesAsync() => _history.RolesAsync();

        public async Task<ImportJobView> StartPreviewAsync(IReadOnlyList<ulong> channelIds, IReadOnlyList<ulong> roleIds = null)
        {
            var channels = new List<ImportChannel>();
            var roles = new List<ImportRole>();

            foreach (var id in channelIds.Distinct())
            {
                channels.Add(await _history.DescribeAsync(id));
            }

            foreach (var id in (roleIds ?? Array.Empty<ulong>()).Distinct())
            {
                roles.Add(await _history.DescribeRoleAsync(id));
            }

            var job = new PreviewJob(Guid.NewGuid(), channels, roles);
            _jobs[job.Id] = job;

            var problem = channels.Count + roles.Count == 0
                ? ImportText.NoChannels
                : channels.FirstOrDefault(c => !c.CanRead)?.Problem ?? roles.FirstOrDefault(r => !r.CanRead)?.Problem;

            if (problem != null)
            {
                job.Fail(problem);
                return job.View();
            }

            job.Reads = channels.Select(ReadOf).ToList();
            _ = Task.Run(() => PlanAsync(job));
            return job.View();
        }

        public ImportJobView Job(Guid id) => _jobs.TryGetValue(id, out var job) ? job.View() : null;

        // A ready preview is written by its command, once however often it's confirmed; the page follows the job until
        // it's imported.
        public Task<ImportJobView> ConfirmAsync(Guid id, Actor admin)
        {
            if (!_jobs.TryGetValue(id, out var job))
            {
                return Task.FromResult<ImportJobView>(null);
            }

            if (job.Confirm())
            {
                _commands.Push(new ImportRequestrrCommand { JobId = id, ConfirmedBy = admin.Description, ConfirmedById = admin.UserId }, trigger: CommandTrigger.Manual);
            }

            return Task.FromResult(job.View());
        }

        public void Execute(ImportRequestrrCommand message) => WriteAsync(message).GetAwaiter().GetResult();

        private async Task WriteAsync(ImportRequestrrCommand message)
        {
            if (!_jobs.TryGetValue(message.JobId, out var job))
            {
                return;
            }

            await _writing.WaitAsync();

            try
            {
                if (job.State == ImportJobState.Importing)
                {
                    _logger.ProgressInfo("Importing {0} Requestrr messages", job.Messages.Count);
                    var plan = PlanOf(job);
                    var members = await MembersAsync(plan);
                    var lastBefore = _requests.All().Select(r => r.Id).DefaultIfEmpty().Max();
                    job.Written(plan, Write(plan, job, members, lastBefore, new Actor(message.ConfirmedBy, message.ConfirmedById)));

                    // Before anything is posted, so the cards say how each request stands.
                    await FirstCheckAsync();
                    job.Done();

                    // This import's new requests are anyone's to bring over.
                    _events.PublishEvent(new ImportedHistoryChangedEvent(null));

                    // A later import reads these channels afresh, for anything said in them since.
                    foreach (var read in job.Reads)
                    {
                        Forget(read);
                    }

                    // What the imported titles are, and who the people are (@handles, pictures), in the background.
                    _media.FillInBackground();
                    _ = Task.Run(CatchUpNamesAsync);
                }
            }
            finally
            {
                _writing.Release();
            }
        }

        // What isn't answered now is checked by the next poll, as quietly.
        private async Task FirstCheckAsync()
        {
            try
            {
                await _availability.CheckAllAsync().WaitAsync(FirstCheckWait);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "The imported requests' downloads aren't all checked yet; the next check carries on");
            }
        }

        private async Task CatchUpNamesAsync()
        {
            try
            {
                await _names.CatchUpAsync();
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Reading imported people's names and pictures stopped; the next start carries on");
            }
        }

        // Waits for the channels' reads (each started or kept by ReadOf) and the roles' members, then plans against the
        // library as it is now.
        private async Task PlanAsync(PreviewJob job)
        {
            try
            {
                var holders = job.Roles.Select(r => ReadRoleAsync(job, r)).ToList();
                await Task.WhenAll(job.Reads.Select(r => r.Reading).Concat(holders));

                job.Library = await LibraryAsync();
                job.Ready(PlanOf(job));
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Import preview failed");
                job.Fail($"Reading stopped: {ex.Message}");
            }
        }

        private async Task ReadRoleAsync(PreviewJob job, ImportRole role) => job.Holding(role.Id, await _history.RoleMembersAsync(role.Id));

        // The requests the channels hold, and everyone the roles bring in besides their requesters and followers: each
        // person once, under the first role named that has them.
        private ImportPlan PlanOf(PreviewJob job)
        {
            var context = Context(job.Library);
            var plan = ImportPlanner.Plan(job.Messages, context);
            var named = PlannedPeople(plan).Select(p => p.DiscordId).ToHashSet();
            var people = job.Roles
                .SelectMany(role => job.HoldersOf(role.Id).Select(p => new RolePerson(WithRecord(p), Source(role))))
                .Where(p => named.Add(p.Person.DiscordId))
                .ToList();

            return plan with { People = people };

            // The holder with the ID of their Requestarr record, when they have one.
            ImportPerson WithRecord(ImportPerson person) => person with { UserId = context.Known.TryGetValue(person.DiscordId, out var id) ? id : null };
        }

        private static IEnumerable<ImportPerson> PlannedPeople(ImportPlan plan) =>
            plan.Requests.SelectMany(r => r.Followers.Select(f => f.Person).Prepend(r.Requester))
                .Concat(plan.Follows.SelectMany(follow => follow.Followers.Select(f => f.Person)));

        // The channel's read: the one kept from earlier, or one started now. It starts only once it's in the cache, so a
        // read that fails at once can still be found there and dropped.
        private ChannelRead ReadOf(ImportChannel channel)
        {
            var read = _reads.GetOrAdd(channel.Id, _ => new Lazy<ChannelRead>(() => new ChannelRead(channel))).Value;
            read.StartOnce(() => ReadChannelAsync(read));
            return read;
        }

        // Drops this read from the cache, and only this one: a newer read of the same channel stays.
        private void Forget(ChannelRead read)
        {
            var id = read.Channel.Id;

            if (_reads.TryGetValue(id, out var kept) && kept.IsValueCreated && kept.Value == read)
            {
                _reads.TryRemove(new KeyValuePair<ulong, Lazy<ChannelRead>>(id, kept));
            }
        }

        // Page by page, newest first, until the channel's start; Discord.Net waits out Discord's rate limits. A read
        // that stops part way isn't kept, so picking the channel again reads it afresh.
        private async Task ReadChannelAsync(ChannelRead read)
        {
            try
            {
                ulong? before = null;

                while (await _history.ReadAsync(read.Channel.Id, before) is { Count: > 0 } page)
                {
                    read.Add(page.Select(m => Keyed(_source.Read(m))).ToList(), page.Any(m => m.LooksWithheld));
                    before = page.Min(m => m.Id);
                }

                read.Finish();
            }
            catch
            {
                Forget(read);
                throw;
            }
        }

        // An artist on a card is matched and recorded by Requestarr's number for it, as music requests are.
        private SourceMessage Keyed(SourceMessage message) =>
            message.MusicBrainzId == null ? message : message with { ArtistKey = _musicKeys.KeyFor(message.MusicBrainzId) };

        private LibraryTitle Keyed(LibraryTitle title) =>
            title.MusicBrainzId == null ? title : title with { ArtistKey = _musicKeys.KeyFor(title.MusicBrainzId) };

        private async Task<IReadOnlyList<LibraryEntry>> LibraryAsync()
        {
            var entries = new List<LibraryEntry>();

            foreach (var instance in _backends.All().Where(i => i.Enable && i.Implementation is BackendImplementations.Radarr or BackendImplementations.Sonarr or BackendImplementations.Lidarr))
            {
                var type = Discord.DiscordText.TypeOf(instance);

                try
                {
                    entries.AddRange((await _backends.ApiFor(instance).GetLibraryAsync(instance.Config)).Select(t => new LibraryEntry(instance.Id, instance.Name, type, Keyed(t))));
                }
                catch (BackendException ex)
                {
                    throw new BackendException($"couldn't read {instance.Name}'s library ({ex.Message})");
                }
            }

            return entries;
        }

        private ImportContext Context(IReadOnlyList<LibraryEntry> library) => new(
            _imported.MessageIds(),
            library,
            _requests.All().ToList(),
            _removals.All().Where(p => p.IsOpen && p.RequestId.HasValue).Select(p => p.RequestId.Value).ToHashSet(),
            _subscribers.All().ToLookup(s => s.RequestId, s => s.UserId),
            _identities.All().Where(i => i.Provider == UserIdentity.DiscordProvider && ulong.TryParse(i.ExternalId, out _))
                .GroupBy(i => ulong.Parse(i.ExternalId)).ToDictionary(g => g.Key, g => g.First().UserId),
            _records.All().ToDictionary(u => u.Id, u => u.DisplayName));

        // Everyone the import names, as Requestarr's server has them now: a member's current name, or null when they
        // aren't in it. Empty while the bot isn't connected, so nobody is marked as gone on a guess.
        private async Task<IReadOnlyDictionary<ulong, GuildMember>> MembersAsync(ImportPlan plan)
        {
            var members = new Dictionary<ulong, GuildMember>();

            if (!_discord.IsConnected)
            {
                return members;
            }

            var people = PlannedPeople(plan).Concat(plan.People.Select(p => p.Person)).Select(p => p.DiscordId).ToHashSet();

            if (people.Count > OneByOne)
            {
                return (await _discord.GetMembersAsync()).Where(m => people.Contains(m.Id)).ToDictionary(m => m.Id);
            }

            foreach (var id in people)
            {
                try
                {
                    members[id] = await _discord.GetMemberAsync(id);
                }
                catch (Exception ex)
                {
                    // Unknown is fine: their record stays as it is, and the import goes on.
                    _logger.Debug(ex, "Couldn't look up {0} in the server; their record stays as it is", id);
                }
            }

            return members;
        }

        private ImportResult Write(ImportPlan plan, PreviewJob job, IReadOnlyDictionary<ulong, GuildMember> members, int lastBefore, Actor admin)
        {
            var channels = job.Channels;
            var sources = FirstChannels(plan, channels);

            foreach (var person in plan.People)
            {
                sources.TryAdd(person.Person.DiscordId, person.Source);
            }

            var people = new PeopleRecords(_users, members, sources);
            var names = channels.ToDictionary(c => c.Id, c => c.Name);
            var followers = 0;

            foreach (var planned in plan.Requests)
            {
                var owner = people.For(planned.Requester);
                var request = TakeOverRecord(planned, owner) ?? _requests.Insert(NewRequest(planned, owner));
                History(planned.Requester, owner, ImportedAction, request.Id, planned.Requested, $"From {_source.Name}, #{names.GetValueOrDefault(planned.ChannelId)}");

                foreach (var follower in planned.Followers)
                {
                    Follow(request.Id, follower, people);
                    followers++;
                }

                if (planned.Available is { } available)
                {
                    _auditLog.Insert(new AuditEntry { Actor = Actor.System.Description, Action = "request.fulfilled", TargetType = "request", TargetId = request.Id.ToString(), Timestamp = available, Detail = $"Finished downloading, as {_source.Name} announced" });
                }
            }

            foreach (var follow in plan.Follows)
            {
                foreach (var follower in follow.Followers)
                {
                    Follow(follow.RequestId, follower, people);
                    followers++;
                }
            }

            // Everyone the roles bring in, listed like anyone else the import names; nothing more is written for them.
            foreach (var person in plan.People)
            {
                people.For(person.Person);
            }

            var linked = plan.Links.Where(Link).Select(l => l.RequestId).ToList();
            AwaitSummary(linked, lastBefore);

            var now = DateTime.UtcNow;
            _imported.InsertMany(plan.Recorded.Select(m => new ImportedMessage { MessageId = m.MessageId.ToString(), ChannelId = m.ChannelId.ToString(), Source = _source.Name, Imported = now }).ToList());

            var result = new ImportResult(plan.Requests.Count, plan.Requests.Count(r => !r.InLibrary), followers, people.Created, linked.Count);
            var detail = $"{result.Requests} requests ({result.NotInLibrary} not in the library) and {result.Followers} followers from {_source.Name} " +
                         $"({string.Join(", ", channels.Select(c => "#" + c.Name).Concat(job.Roles.Select(r => "@" + r.Name)))}); {plan.NotRequests} searches that weren't requests, " +
                         $"{result.Linked} earlier requests now in the library, {result.People} people not members yet";
            _audit.Record(admin, ImportAction, "import", null, detail);
            _logger.Info("Imported {0} requests and {1} followers from {2}", result.Requests, result.Followers, _source.Name);

            return result;
        }

        // Where each person first asked, "#media-requests in The CheaZiest", as the channel was named when it was read.
        private static Dictionary<ulong, string> FirstChannels(ImportPlan plan, IReadOnlyList<ImportChannel> channels)
        {
            var asked = plan.Requests
                .SelectMany(r => r.Followers.Select(f => (f.Person.DiscordId, f.Asked, f.Channel))
                    .Prepend((DiscordId: r.Requester.DiscordId, Asked: r.Requested, Channel: r.ChannelId)))
                .Concat(plan.Follows.SelectMany(follow => follow.Followers.Select(f => (f.Person.DiscordId, f.Asked, f.Channel))));

            return asked
                .GroupBy(a => a.DiscordId)
                .ToDictionary(g => g.Key, g => Source(channels.FirstOrDefault(c => c.Id == g.MinBy(a => a.Asked).Channel)));
        }

        private static string Source(ImportRole role) => role.Server != null ? $"@{role.Name} in {role.Server}" : $"@{role.Name}";

        private static string Source(ImportChannel channel)
        {
            if (channel?.Name == null)
            {
                return null;
            }

            return channel.Server != null ? $"#{channel.Name} in {channel.Server}" : $"#{channel.Name}";
        }

        // A library show recorded with no requester (a member flagged one of its episodes) becomes the importer's request:
        // the same record, so its followers and the flags that follow it stay with it.
        private Request TakeOverRecord(PlannedRequest planned, RequestarrUser owner)
        {
            var id = planned.Type switch
            {
                ContentType.Tv => planned.TvdbId,
                ContentType.Music => planned.ArtistKey,
                _ => planned.TmdbId
            };

            if (!planned.InLibrary || id is not { } externalId)
            {
                return null;
            }

            var record = _requests.ForTitle(planned.Type, externalId).FirstOrDefault(r => !r.HasRequester && r.IsActive && r.BackendId == planned.InstanceId);

            if (record == null)
            {
                return null;
            }

            var request = NewRequest(planned, owner);
            request.Id = record.Id;
            request.PosterUrl = record.PosterUrl;
            request.Media = record.Media;
            _requests.Update(request);

            return request;
        }

        // A title no Sonarr or Radarr has is kept as history: Not in library, sent nowhere. One the library has is linked
        // to its item, as if it had been sent then.
        private static Request NewRequest(PlannedRequest planned, RequestarrUser owner)
        {
            // An artist is all its albums and new releases: the old bot's reply names none.
            var everySeason = planned.Type == ContentType.Music || (planned.Type == ContentType.Tv && planned.Seasons.Count == 0);
            var seasons = everySeason && planned.InLibrary ? planned.LibrarySeasons : planned.Seasons;
            var request = new Request
            {
                OwnerUserId = owner.Id,
                ContentType = planned.Type,
                Title = planned.Title,
                Year = planned.Year,
                TmdbId = planned.TmdbId,
                TvdbId = planned.TvdbId,
                ArtistKey = planned.ArtistKey,
                MusicBrainzId = planned.MusicBrainzId,
                Seasons = planned.Type == ContentType.Tv ? seasons.ToList() : new List<int>(),
                MonitorFutureSeasons = everySeason,
                AllSeasons = everySeason,
                Status = RequestStatus.NotInLibrary,
                Requested = planned.Requested,
                Imported = true
            };

            if (!planned.InLibrary)
            {
                return request;
            }

            var available = planned.Available.HasValue || planned.HasFiles;
            request.BackendId = planned.InstanceId;
            request.ExternalItemId = planned.ItemId;
            request.Status = available ? RequestStatus.Available : RequestStatus.Approved;
            request.Progress = available ? DownloadProgress.Imported : DownloadProgress.None;
            request.Decided = planned.Requested;
            request.Fulfilled = available ? planned.Available ?? planned.Requested : null;
            request.FirstCheckDue = request.IsTracked;

            return request;
        }

        // An earlier import's Not in library request whose title the library has now: linked to it, as if it had been
        // sent then. False when it changed since the preview (someone linked it, or it was removed).
        private bool Link(PlannedLink link)
        {
            var request = _requests.Get(link.RequestId);

            if (request.Status != RequestStatus.NotInLibrary)
            {
                return false;
            }

            var now = DateTime.UtcNow;
            request.BackendId = link.InstanceId;
            request.ExternalItemId = link.ItemId;
            request.TmdbId ??= link.TmdbId;
            request.TvdbId ??= link.TvdbId;

            // A show asked for with every season takes the seasons the library has, as a new request does.
            if (request.ContentType == ContentType.Tv && request.Seasons.Count == 0)
            {
                request.Seasons = link.LibrarySeasons.ToList();
            }

            request.Status = link.HasFiles ? RequestStatus.Available : RequestStatus.Approved;
            request.Progress = link.HasFiles ? DownloadProgress.Imported : DownloadProgress.None;
            request.Decided ??= now;
            request.Fulfilled = link.HasFiles ? now : null;
            request.FirstCheckDue = request.IsTracked;
            _requests.Update(request);
            _audit.Record(Actor.System, LinkedAction, "request", request.Id.ToString(), $"Found in {link.Instance} by a later import");

            return true;
        }

        // Once everything is written, so a poll that checks some of it meanwhile doesn't sum those up alone.
        private void AwaitSummary(IReadOnlyCollection<int> linked, int lastBefore)
        {
            var followed = _requests.All().Where(r => (r.Id > lastBefore && r.Imported && r.IsTracked) || linked.Contains(r.Id)).ToList();
            followed.ForEach(r => r.SummaryDue = true);
            _requests.SetFields(followed, r => r.SummaryDue);
        }

        private void Follow(int requestId, ImportFollower follower, PeopleRecords people)
        {
            var user = people.For(follower.Person);
            _subscribers.Insert(new RequestSubscriber { RequestId = requestId, UserId = user.Id, Added = follower.Asked });
            History(follower.Person, user, "request.subscribe", requestId, follower.Asked, $"From {_source.Name}");
        }

        // The request's history, dated when it happened in the old channel and by whoever did it.
        private void History(ImportPerson person, RequestarrUser user, string action, int requestId, DateTime at, string detail) =>
            _auditLog.Insert(new AuditEntry { ActorUserId = user.Id, Actor = Actor.Discord(person.DiscordId, person.Name, user.Id).Description, Action = action, TargetType = "request", TargetId = requestId.ToString(), Timestamp = at, Detail = detail });

        // Members as they are; anyone else recorded once as Imported, by their current Discord name, who becomes a member
        // (with these requests) if an admin onboards them. Members: the server's answer for each person, when there was one.
        private sealed class PeopleRecords
        {
            private readonly IUserManagementService _users;
            private readonly IReadOnlyDictionary<ulong, GuildMember> _members;
            private readonly IReadOnlyDictionary<ulong, string> _sources;
            private readonly Dictionary<ulong, RequestarrUser> _seen = new();

            // Sources: where each person first asked, for the line on their page.
            public PeopleRecords(IUserManagementService users, IReadOnlyDictionary<ulong, GuildMember> members, IReadOnlyDictionary<ulong, string> sources)
            {
                _users = users;
                _members = members;
                _sources = sources;
            }

            public int Created { get; private set; }

            public RequestarrUser For(ImportPerson person)
            {
                if (_seen.TryGetValue(person.DiscordId, out var user))
                {
                    return user;
                }

                bool? inServer = _members.TryGetValue(person.DiscordId, out var member) ? member != null : null;
                var existed = _users.FindByDiscordId(person.DiscordId) != null;

                user = _users.EnsureImported(person.DiscordId, member?.DisplayName ?? person.Name, inServer, _sources.GetValueOrDefault(person.DiscordId));

                if (!existed)
                {
                    Created++;
                }

                _seen[person.DiscordId] = user;
                return user;
            }
        }

        private sealed class PreviewJob
        {
            private readonly object _lock = new();

            // Who holds each role, once read.
            private readonly ConcurrentDictionary<ulong, IReadOnlyList<ImportPerson>> _holders = new();
            private string _problem;
            private ImportPlan _plan;
            private ImportResult _result;

            public PreviewJob(Guid id, IReadOnlyList<ImportChannel> channels, IReadOnlyList<ImportRole> roles)
            {
                Id = id;
                Channels = channels;
                Roles = roles;
            }

            public Guid Id { get; }
            public IReadOnlyList<ImportChannel> Channels { get; }
            public IReadOnlyList<ImportRole> Roles { get; }
            public ImportJobState State { get; private set; } = ImportJobState.Reading;
            public IReadOnlyList<LibraryEntry> Library { get; set; } = Array.Empty<LibraryEntry>();

            // Each channel's read, in the order the channels were named; none when a channel can't be read.
            public IReadOnlyList<ChannelRead> Reads { get; set; } = Array.Empty<ChannelRead>();

            public IReadOnlyList<SourceMessage> Messages => Reads.SelectMany(r => r.Messages).ToList();

            public void Holding(ulong roleId, IReadOnlyList<ImportPerson> people) => _holders[roleId] = people;

            public IReadOnlyList<ImportPerson> HoldersOf(ulong roleId) => _holders.TryGetValue(roleId, out var people) ? people : Array.Empty<ImportPerson>();

            public void Ready(ImportPlan plan) => Set(ImportJobState.Ready, plan, null, null);

            // Ready to write, the first time it's confirmed: true when this confirmation should queue the write.
            public bool Confirm()
            {
                lock (_lock)
                {
                    if (State != ImportJobState.Ready)
                    {
                        return false;
                    }

                    State = ImportJobState.Importing;
                    return true;
                }
            }

            public void Written(ImportPlan plan, ImportResult result) => Set(ImportJobState.Checking, plan, result, null);

            public void Done() => Set(ImportJobState.Imported, null, _result, null);

            public void Fail(string problem) => Set(ImportJobState.Failed, null, null, problem);

            public ImportJobView View()
            {
                var progress = Reads.Count > 0
                    ? Reads.Select(r => r.Progress).ToList()
                    : Channels.Select(c => new ImportProgress(c.Id, c.Name, 0, false)).ToList();
                var warning = Reads.Any(r => r.Withheld) ? ImportText.NoMessageContent : null;
                var roles = Roles.Select(r => new ImportRoleProgress(r.Id, HoldersOf(r.Id).Count, _holders.ContainsKey(r.Id))).ToList();

                lock (_lock)
                {
                    return new ImportJobView(Id, State, progress, roles, _problem, warning, _plan, _result);
                }
            }

            private void Set(ImportJobState state, ImportPlan plan, ImportResult result, string problem)
            {
                lock (_lock)
                {
                    State = state;
                    _plan = plan ?? _plan;
                    _result = result;
                    _problem = problem;
                }
            }
        }
    }
}
