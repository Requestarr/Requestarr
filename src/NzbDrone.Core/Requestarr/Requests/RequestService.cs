using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using Requestarr.Core.Anime;
using Requestarr.Core.Audit;
using Requestarr.Core.Availability;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Editions;
using Requestarr.Core.Lookalikes;
using Requestarr.Core.Metadata;
using Requestarr.Core.Music;
using Requestarr.Core.SeriesFixes;
using Requestarr.Core.TitleSettings;
using Requestarr.Core.Users;

namespace Requestarr.Core.Requests
{
    // Who is requesting: a Requestarr user in their own channel, or an admin in the admin
    // channel (admin requests skip access levels, approval, and quotas).
    public record RequestCaller(RequestarrUser User, bool AsAdmin, Actor Actor, string Name);

    // A title in an app's library, as /replace names it: a show (Seasons: the ones with files), a movie or an artist.
    public record LibraryRecord(ContentType Type, int BackendId, int ItemId, MediaLookupResult Item, IReadOnlyList<int> Seasons)
    {
        // What its requests are matched by (Request.ForTitle): TVDB for TV, Requestarr's artist number for music, TMDB for a movie.
        public int? ExternalId => Type switch
        {
            ContentType.Tv => Item.TvdbId,
            ContentType.Music => Item.ArtistKey,
            _ => Item.TmdbId
        };
    }

    public class TitleState
    {
        public MediaLookupResult Item { get; init; }
        public BackendInstance Instance { get; init; }

        // Where the title's requests go without a version picked, and the title as it is there. The same as the two above
        // unless the version is kept apart, on the Special editions connection.
        public BackendInstance Home { get; init; }
        public MediaLookupResult AtHome { get; init; }
        public Request Active { get; init; }
        public string ActiveOwner { get; init; }
        public bool CallerOwnsActive { get; init; }
        public bool CallerFollows { get; init; }
        public Request LastDenied { get; init; }

        // Anime with sub/dub on: the instance's settings, and the language the series is set to.
        public AnimeConfig Anime { get; init; }
        public AnimeLanguage? Language { get; init; }

        // Anime: the language a new request gets, the one an admin chose for the show (LanguageChoice) or the default.
        public AnimeLanguage NewLanguage => LanguageChoice ?? Anime?.DefaultLanguage ?? AnimeLanguage.Dub;
        public AnimeLanguage? LanguageChoice { get; init; }

        // A member's ask to switch its language, waiting for an admin, and who asked.
        public LanguageSwitch LanguageAsk { get; init; }
        public string LanguageAskBy { get; init; }

        // A library title's fix applied while this request was made: its reason, for the new request's card.
        public string AppliedFix { get; set; }

        // Music: the artist's albums as the album picker lists them, the kinds members get without approval, the
        // instance's quality profiles, and the one the request card starts on (the artist's own when it's in the library).
        public IReadOnlyList<MusicAlbum> Albums { get; init; } = Array.Empty<MusicAlbum>();
        public MetadataProfileInfo DefaultKinds { get; init; }
        public IReadOnlyList<NamedItem> Qualities { get; init; } = Array.Empty<NamedItem>();
        public int? Quality { get; set; }

        // Music: the quality profiles ranked (which way a switch goes), and a member's ask to lower the artist's quality,
        // waiting for an admin, and who asked.
        public IReadOnlyList<QualityRank> QualityRanks { get; init; } = Array.Empty<QualityRank>();
        public QualitySwitch QualityAsk { get; init; }
        public string QualityAskBy { get; init; }

        public bool IsMusic => Item?.ArtistKey.HasValue == true;

        // The version picked on the card (null: the server default), the ones it offers (none: it has no choice to make),
        // and the default of the connection the title's requests go to.
        public Edition Version { get; init; }
        public IReadOnlyList<Edition> Versions { get; init; } = Array.Empty<Edition>();
        public Edition DefaultVersion { get; init; } = EditionList.Standard;

        // The version picked takes the place of what the library has: the title is there, but not as it's asked for.
        public bool Replaces { get; init; }

        // In the library as it's asked for.
        public bool InLibrary => Item.LibraryId.HasValue && !Replaces;
    }

    public record LookupOutcome<T>(T Value, string Error)
    {
        public static LookupOutcome<T> Ok(T value) => new(value, null);

        public static LookupOutcome<T> Fail(string error) => new(default, error);
    }

    // All: every regular season now plus new ones as they air (Future), specials excluded.
    // Otherwise exactly Seasons (0 = specials), plus new seasons when Future is set.
    // Music: All is every album with new releases, otherwise the albums by their numbers (Music.MusicKeys); Quality is
    // the quality profile chosen on the request card.
    public record SeasonChoice(bool All, IReadOnlyCollection<int> Seasons, bool Future)
    {
        public static SeasonChoice Everything => new(true, Array.Empty<int>(), true);

        public int? Quality { get; init; }
    }

    public enum RequestOutcome
    {
        Sent,
        Pending,
        Following,
        AlreadyAvailable,
        Refused,
        Failed
    }

    // A request outcome with the request it created or joined (for Cancel and the final status line).
    public record RequestResult(bool Success, string Message, Request Request, RequestOutcome Outcome) : ServiceResult(Success, Message)
    {
        public static RequestResult Refused(string message) => new(false, message, null, RequestOutcome.Refused);

        // The title as looked up, for the card on the final status (null when the lookup failed).
        public MediaLookupResult Item { get; init; }
    }

    public interface IRequestService
    {
        Task<LookupOutcome<List<MediaLookupResult>>> SearchAsync(RequestCaller caller, ContentType type, string query);

        // version: the one picked on its card, by its key in Editions.EditionList; null for the server default.
        Task<LookupOutcome<TitleState>> DetailAsync(RequestCaller caller, ContentType type, int externalId, string version = null);

        // Whether releases of more than one version of the title turned up now, so its card (as DetailAsync gives it) has
        // a choice to offer that it didn't have.
        Task<bool> LookForVersionsAsync(ContentType type, TitleState state);

        // Anime gets its instance's default language: members don't choose.
        Task<RequestResult> RequestAsync(RequestCaller caller, ContentType type, int externalId, SeasonChoice seasons = null, string version = null);
        Task<ServiceResult> ApproveAsync(int requestId, Actor admin, string adminName);
        Task<ServiceResult> DenyAsync(int requestId, string reason, Actor admin, string adminName);
        Task<ServiceResult> CancelAsync(RequestCaller caller, int requestId);
        Task<ServiceResult> AdminCancelAsync(int requestId, string reason, Actor admin, string adminName);

        // Closes a pending request as already available (the title is already there).
        Task<ServiceResult> MarkAvailableAsync(int requestId, Actor admin, string adminName);

        // A passed removal of a history request (Not in library, usually imported): its record leaves Requestarr's lists,
        // with its follows, and the audit log keeps that it was deleted. Nothing happens when it's gone already or isn't history.
        void DeleteRecord(int requestId, Actor actor);

        // What Sonarr / Radarr now say about a sent request. A change (downloading, stuck, failed,
        // seasons available, all there) reposts its messages and updates its cards; no change does nothing. An imported request's
        // first check only records it.
        Task<bool> ApplyProgressAsync(Request request, ProgressSnapshot snapshot);

        // More seasons for a TV request, by its owner, a follower or an admin: no approval, no quota.
        Task<ServiceResult> AddSeasonsAsync(int requestId, RequestarrUser user, bool asAdmin, Actor actor, SeasonChoice add);

        // Whether the request is one the caller can add seasons to.
        bool CanAddSeasons(Request request, RequestarrUser user, bool asAdmin);

        // A request in trouble: ask its instance to search again (download failed or stuck), or try
        // adding it again (it couldn't be added).
        Task<ServiceResult> SearchAgainAsync(int requestId, Actor admin);
        Task<ServiceResult> RetrySendAsync(int requestId, Actor admin);

        // Everyone on a request (the requester and followers): their access for its type, their limit
        // used, and how many of their requests wait for approval. One line each.
        IReadOnlyList<string> PeopleOn(Request request);

        // Remembers the message a request was made in, so it can be edited after a decision.
        void AttachMessage(int requestId, ulong channelId, ulong messageId);

        // Remembers a follower's own message about a request, reposted when the request changes.
        void AttachFollowerMessage(int requestId, int userId, ulong channelId, ulong messageId);

        // A member who replaces a bad copy follows the title's open request on that instance, as Follow does. A title nobody
        // requested gets a record first: Available, with no requester. The request they now follow, or null when it's
        // theirs, they follow it already, or the title has no ID to match requests by.
        Request FollowTitle(RequestarrUser user, Actor actor, LibraryRecord title);

        // Follow on a card in the members' feed; pressed again, it stops. What to tell them: never whose request it is.
        string FollowFromFeed(int requestId, RequestarrUser user, Actor actor);

        // They stop following it (its notices stop). False when they weren't following it.
        bool Unfollow(int requestId, RequestarrUser user, Actor actor);

        // The request's real state as a request message: status line, card, and a Cancel button
        // only while it can still be cancelled.
        Task<InteractionReply> StatusReplyAsync(Request request, MediaLookupResult item = null);

        // The same for someone viewing their own message: a follower's says whose request it is.
        Task<InteractionReply> StatusReplyForAsync(Request request, RequestarrUser viewer, string note = null);

        // The title as the request's instance has it now (null when it can't be looked up).
        Task<MediaLookupResult> ItemForAsync(Request request);

        // A title as an instance has it now, by its TMDB (movie) or TVDB (TV) ID; null when it can't be looked up.
        Task<MediaLookupResult> LookupItemAsync(BackendInstance instance, ContentType type, int externalId);

        // After a removal: the whole title closes the request as removed; seasons leave the request
        // (and close it once none are left). Its people get their messages reposted with the note; followers who hear of
        // it anyway, only edited. Returns its followers.
        Task<IReadOnlyCollection<int>> ApplyRemovalAsync(Request request, IReadOnlyCollection<int> seasons, string note, IReadOnlyCollection<int> toldAlready);

        // A title deleted from its instance outside Requestarr (or moved by hand to another): the request ends as removed,
        // as a removal through Requestarr ends one, so a later request for it is a new one. Its people are told once.
        Task CloseGoneFromLibraryAsync(Request request, string instanceName);

        // A title's file or download turned out to be another title's, and it's searched for again: the request goes back to
        // downloading, as far as the snapshot says. Its people hear nothing of it.
        Task ReopenAsync(Request request, ProgressSnapshot snapshot);

        // The owner's message edited in place (a removal opened or closed: its Remove button follows).
        Task RefreshOwnerMessageAsync(Request request);

        // An admin switched an anime show's language: every open request for it on the instance takes the language, and
        // its people are told (their messages reposted with the note). Returns everyone told.
        Task<IReadOnlyCollection<int>> ApplyLanguageAsync(BackendInstance instance, int tvdbId, AnimeLanguage language);

        // An artist's quality switched: every open request for it on the instance takes the profile, and its people are
        // told (their messages reposted with the note). Returns everyone told.
        Task<IReadOnlyCollection<int>> ApplyQualityAsync(BackendInstance instance, int artistKey, int qualityId, string notice, string note);

        // A ready title got a better or another copy: a notice for whoever follows it from the feed, except the member
        // who asked for the copy and hears it anyway.
        Task TellFollowersAsync(int backendId, int itemId, int askedBy, string news);

        // A notice for a member in their own channel, mentioning them; nothing for someone without one.
        Task NotifyAsync(int userId, string message);
        List<Request> List(RequestarrUser user, bool all, RequestStatus? status, ContentType? type);
        string OwnerName(Request request);
        string DisplayName(int? userId);

        // The admin who decided a request: the member, or the name of an admin in the web app.
        string DecidedBy(Request request);
        string QuotaSummary(RequestarrUser user);
        Request Find(int id);
    }

    public class RequestService : IRequestService
    {
        // The audit log's action for a history request's record leaving with its removal; its detail is the title it had.
        public const string DeleteRecordAction = "request.deleteRecord";

        // A library show nobody requested, recorded so a member can follow it.
        public const string RecordedAction = "request.record";
        public const string RemovedAction = "request.removed";

        public const int MaxSearchResults = 10;

        // How long a new episode's news waits for the rest of its season to come in.
        public static readonly TimeSpan SeasonWait = TimeSpan.FromHours(6);

        private readonly IRequestRepository _requests;
        private readonly IRequestSubscriberRepository _subscribers;
        private readonly IRequestarrUserRepository _users;
        private readonly IUserMediaAccessRepository _access;
        private readonly IBackendService _backends;
        private readonly IRadarrApi _radarr;
        private readonly ISonarrApi _sonarr;
        private readonly ILidarrApi _lidarr;
        private readonly IMusicCatalog _catalog;
        private readonly IMusicSender _music;
        private readonly IMusicKeyService _musicKeys;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IGuildSetupService _guildSetup;
        private readonly IAuditService _audit;
        private readonly IMetadataService _metadata;
        private readonly IAnimeService _anime;
        private readonly ILanguageSwitchRepository _languageAsks;
        private readonly IQualitySwitchRepository _qualityAsks;
        private readonly ISeriesFixService _fixes;
        private readonly IEditionService _editions;
        private readonly IEditionSearch _editionSearch;
        private readonly ILookalikeService _lookalikes;
        private readonly ITitleSettingRepository _titleSettings;
        private readonly IUserIdentityRepository _identities;
        private readonly IRequestFeed _feed;
        private readonly Admin.IAdminCards _adminCards;
        private readonly Removals.IRemovalProposalRepository _removals;
        private readonly NzbDrone.Core.Messaging.Events.IEventAggregator _events;
        private readonly Logger _logger;

        // Request ID -> since when its new episodes wait for the rest of their season.
        private readonly ConcurrentDictionary<int, DateTime> _seasonsSince = new();

        public RequestService(IRequestRepository requests,
                              IRequestSubscriberRepository subscribers,
                              IRequestarrUserRepository users,
                              IUserMediaAccessRepository access,
                              IBackendService backends,
                              IRadarrApi radarr,
                              ISonarrApi sonarr,
                              ILidarrApi lidarr,
                              IMusicCatalog catalog,
                              IMusicSender music,
                              IMusicKeyService musicKeys,
                              IDiscordGuildGateway gateway,
                              IGuildSetupService guildSetup,
                              IAuditService audit,
                              IMetadataService metadata,
                              IAnimeService anime,
                              ILanguageSwitchRepository languageAsks,
                              IQualitySwitchRepository qualityAsks,
                              ISeriesFixService fixes,
                              IEditionService editions,
                              IEditionSearch editionSearch,
                              ILookalikeService lookalikes,
                              ITitleSettingRepository titleSettings,
                              IUserIdentityRepository identities,
                              IRequestFeed feed,
                              Admin.IAdminCards adminCards,
                              Removals.IRemovalProposalRepository removals,
                              NzbDrone.Core.Messaging.Events.IEventAggregator events,
                              Logger logger)
        {
            _removals = removals;
            _requests = requests;
            _subscribers = subscribers;
            _users = users;
            _access = access;
            _backends = backends;
            _radarr = radarr;
            _sonarr = sonarr;
            _lidarr = lidarr;
            _catalog = catalog;
            _music = music;
            _musicKeys = musicKeys;
            _gateway = gateway;
            _guildSetup = guildSetup;
            _audit = audit;
            _metadata = metadata;
            _anime = anime;
            _languageAsks = languageAsks;
            _qualityAsks = qualityAsks;
            _fixes = fixes;
            _editions = editions;
            _editionSearch = editionSearch;
            _lookalikes = lookalikes;
            _titleSettings = titleSettings;
            _identities = identities;
            _feed = feed;
            _adminCards = adminCards;
            _events = events;
            _logger = logger;
        }

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        public Request Find(int id) => _requests.Find(id);

        public async Task<LookupOutcome<List<MediaLookupResult>>> SearchAsync(RequestCaller caller, ContentType type, string query)
        {
            var (instance, error) = Resolve(caller, type);

            if (instance == null)
            {
                return LookupOutcome<List<MediaLookupResult>>.Fail(error);
            }

            try
            {
                var results = type switch
                {
                    ContentType.Movie => await _radarr.LookupAsync(instance.Config, query),
                    ContentType.Music => Keyed(await _lidarr.LookupAsync(instance.Config, query)),
                    _ => await _sonarr.LookupAsync(instance.Config, query)
                };

                var top = results.Where(r => r.ExternalId(type).HasValue).Take(MaxSearchResults).ToList();

                if (!top.Any())
                {
                    return LookupOutcome<List<MediaLookupResult>>.Fail(DiscordText.NothingFound);
                }

                await _metadata.EnrichAsync(type, top);

                return LookupOutcome<List<MediaLookupResult>>.Ok(top);
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Lookup on {0} failed", instance.Name);
                return LookupOutcome<List<MediaLookupResult>>.Fail(DiscordText.RequestsPaused(type));
            }
        }

        public Task<bool> LookForVersionsAsync(ContentType type, TitleState state) =>
            _editionSearch.LookAsync(type, state.Home, state.AtHome);

        public async Task<LookupOutcome<TitleState>> DetailAsync(RequestCaller caller, ContentType type, int externalId, string version = null)
        {
            var (instance, error) = Resolve(caller, type);

            if (instance == null)
            {
                return LookupOutcome<TitleState>.Fail(error);
            }

            var (home, atHome, problem) = await LookupAtHomeAsync(instance, type, externalId);
            var picked = EditionList.Find(version);

            if (problem != null)
            {
                return LookupOutcome<TitleState>.Fail(problem);
            }

            (instance, var item, problem) = await LookupForVersionAsync(home, atHome, type, picked);

            if (problem != null)
            {
                return LookupOutcome<TitleState>.Fail(problem);
            }

            await _metadata.EnrichAsync(type, new[] { item });

            var replaces = item.LibraryId.HasValue && EditionReplacement.IsAsked(instance, type, picked?.Key);
            var forTitle = Requested(instance, type, externalId, replaces ? picked : null);
            var active = forTitle.FirstOrDefault(r => r.IsActive);
            var spoken = await AnimeStateAsync(instance, item, type, active);

            TitleState music = null;

            try
            {
                music = type == ContentType.Music ? await MusicStateAsync(instance, item) : null;
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Reading {0}'s albums on {1} failed", item.Title, instance.Name);
                return LookupOutcome<TitleState>.Fail(DiscordText.RequestsPaused(type));
            }

            return LookupOutcome<TitleState>.Ok(new TitleState
            {
                Item = item,
                Instance = instance,
                Home = home,
                AtHome = atHome,
                Version = picked,
                Versions = _editionSearch.Offered(type, home, atHome),
                DefaultVersion = EditionList.DefaultFor(home.Implementation, home.Config.DefaultVersion),
                Replaces = replaces && active?.Status != RequestStatus.Available,
                Albums = music?.Albums ?? Array.Empty<MusicAlbum>(),
                DefaultKinds = music?.DefaultKinds,
                Qualities = music?.Qualities ?? Array.Empty<NamedItem>(),
                Quality = music?.Quality,
                QualityRanks = music?.QualityRanks ?? Array.Empty<QualityRank>(),
                QualityAsk = music?.QualityAsk,
                QualityAskBy = music?.QualityAskBy,
                Active = active,
                ActiveOwner = active == null ? null : OwnerName(active),
                CallerOwnsActive = IsOwn(caller, active),
                CallerFollows = Follows(caller, active),
                LastDenied = active == null ? forTitle.FirstOrDefault(r => r.Status == RequestStatus.Denied) : null,
                Anime = spoken.Anime,
                Language = spoken.Language,
                LanguageChoice = spoken.LanguageChoice,
                LanguageAsk = spoken.LanguageAsk,
                LanguageAskBy = spoken.LanguageAsk == null ? null : DisplayName(spoken.LanguageAsk.UserId)
            });
        }

        // The title's requests on the instance, newest first. What came before a version that takes its place doesn't answer
        // the ask for that version.
        private List<Request> Requested(BackendInstance instance, ContentType type, int externalId, Edition replacing) =>
            _requests.ForTitle(type, externalId)
                .Where(r => r.BackendId == instance.Id && (replacing == null || r.Status != RequestStatus.Available || r.Edition == replacing.Key))
                .Newest().ToList();

        private static bool IsOwn(RequestCaller caller, Request active) => active != null && caller.User != null && active.OwnerUserId == caller.User.Id;

        private bool Follows(RequestCaller caller, Request active) =>
            active != null && caller.User != null && _subscribers.ForRequest(active.Id).Any(s => s.UserId == caller.User.Id);

        // An anime show's language: what it's in, what was chosen for it, and a switch somebody asked for. Nothing for any
        // other title, or while its instance doesn't keep subs and dubs apart.
        private async Task<TitleState> AnimeStateAsync(BackendInstance instance, MediaLookupResult item, ContentType type, Request active)
        {
            if (type != ContentType.Tv || !item.IsAnime || _anime.ConfigFor(instance) is not { Enabled: true } anime)
            {
                return new TitleState();
            }

            return new TitleState
            {
                Anime = anime,
                LanguageChoice = _titleSettings.For(type, item.TvdbId.Value).Language,
                Language = active?.Language ?? (item.LibraryId.HasValue ? _anime.LanguageOf(item.TagIds, await _anime.TagsAsync(instance)) : null),
                LanguageAsk = _languageAsks.PendingFor(instance.Id, item.TvdbId.Value)
            };
        }

        // An artist's albums, the server's default kinds and the quality profiles to choose from, the artist's own preselected
        // when it's in the library and the instance's otherwise.
        private async Task<TitleState> MusicStateAsync(BackendInstance instance, MediaLookupResult item)
        {
            // The profiles Requestarr made for /upgrade aren't choices; an artist on one still shows it as theirs.
            var qualities = (await _lidarr.GetQualityProfilesAsync(instance.Config))
                .Where(p => !Upgrades.RequestarrProfiles.IsRequestarrs(p.Name) || p.Id == item.QualityProfileId).ToList();
            var ask = item.ArtistKey is { } key ? _qualityAsks.PendingFor(instance.Id, key) : null;

            return new TitleState
            {
                Albums = await _catalog.AlbumsAsync(instance, item.MusicBrainzId),
                DefaultKinds = await _catalog.DefaultKindsAsync(instance),
                Qualities = qualities,
                QualityRanks = item.LibraryId.HasValue ? await _lidarr.GetQualityRanksAsync(instance.Config) : Array.Empty<QualityRank>(),
                QualityAsk = ask,
                QualityAskBy = ask == null ? null : DisplayName(ask.UserId),
                Quality = item.QualityProfileId ?? BackendService.ResolveProfile(qualities, instance.Config.QualityProfile)?.Id
            };
        }

        // Artists as Lidarr found them, each with Requestarr's number for it.
        private List<MediaLookupResult> Keyed(List<MediaLookupResult> artists)
        {
            foreach (var artist in artists.Where(a => !string.IsNullOrWhiteSpace(a.MusicBrainzId)))
            {
                artist.ArtistKey = _musicKeys.KeyFor(artist.MusicBrainzId);
            }

            return artists;
        }

        // The title as the instance its requests go to has it: looked up, then again there when that's another (anime to
        // the Anime Sonarr). A problem when it isn't found, can't be reached, or its kind is paused (nowhere to go).
        private async Task<(BackendInstance Instance, MediaLookupResult Item, string Problem)> LookupAtHomeAsync(BackendInstance instance, ContentType type, int externalId)
        {
            var at = instance;

            try
            {
                var item = await Lookup(at, type, externalId);
                var home = item == null ? at : Home(type, externalId, item.IsAnime);

                if (home == null)
                {
                    return (at, null, DiscordText.RequestsPausedForNow(type));
                }

                if (home.Id != at.Id)
                {
                    at = home;
                    item = await Lookup(at, type, externalId);
                }

                return (at, item, item == null ? DiscordText.TitleNotFound : null);
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Lookup on {0} failed", at.Name);
                return (at, null, DiscordText.RequestsPaused(type));
            }
        }

        // The title as the connection a picked version goes to has it: home's own, or its Special editions connection's.
        // Home's own with no version picked.
        private async Task<(BackendInstance Instance, MediaLookupResult Item, string Problem)> LookupForVersionAsync(BackendInstance home, MediaLookupResult atHome, ContentType type, Edition version)
        {
            var target = version == null ? home : _editions.Route(type, home, version);

            if (target?.Id == home.Id)
            {
                return (home, atHome, null);
            }

            var externalId = atHome.ExternalId(type).Value;

            // A card open since before another cut was asked for: the Special editions connection holds one.
            if (target == null || _requests.ForTitle(type, externalId).Any(r => r.BackendId == target.Id && r.IsActive && r.Edition != version.Key))
            {
                return (home, atHome, DiscordText.VersionGone);
            }

            try
            {
                var item = await Lookup(target, type, externalId);

                return (target, item, item == null ? DiscordText.TitleNotFound : null);
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Lookup on {0} failed", target.Name);
                return (target, null, DiscordText.RequestsPaused(type));
            }
        }

        // Where a title's requests go: the instance it was last sent to while that one is still in use (its library has
        // it, and anyone else asking follows that request), otherwise the instance for what it is. A removed record's
        // instance no longer has it (removed there, or deleted or moved off it by hand), so it decides nothing. Nor does a
        // special edition's, whatever its connection is for now: it's kept apart from the title itself.
        private BackendInstance Home(ContentType type, int externalId, bool isAnime) =>
            _requests.ForTitle(type, externalId).Newest()
                .Where(r => r.Status != RequestStatus.Removed && !r.KeptApart)
                .Select(r => _backends.Find(r.BackendId ?? 0))
                .FirstOrDefault(b => b is { IsDeleted: false, Enable: true } && b.Config.Purpose != InstancePurpose.SpecialEditions)
            ?? _backends.ForRequest(type, isAnime);

        public async Task<RequestResult> RequestAsync(RequestCaller caller, ContentType type, int externalId, SeasonChoice seasons = null, string version = null)
        {
            var seen = new System.Runtime.CompilerServices.StrongBox<MediaLookupResult>();
            var result = await RequestCoreAsync(caller, type, externalId, seasons, version, seen);

            return result with { Item = seen.Value };
        }

        private async Task<RequestResult> RequestCoreAsync(RequestCaller caller, ContentType type, int externalId, SeasonChoice seasons, string version, System.Runtime.CompilerServices.StrongBox<MediaLookupResult> seen)
        {
            // Null for admins: no access levels, approval or quota.
            var access = caller.AsAdmin ? null : AccessFor(caller.User, type);

            if (access?.State == AccessState.Off)
            {
                _audit.Record(caller.Actor, "request.refused", "title", $"{type}:{externalId}", "access off");
                return RequestResult.Refused(DiscordText.AccessOff(type));
            }

            var detail = await DetailAsync(caller, type, externalId, version);

            if (detail.Error != null)
            {
                return RequestResult.Refused(detail.Error);
            }

            var state = detail.Value;
            seen.Value = state.Item;
            await ApplyFixInLibraryAsync(state, type);

            if (RequestCards.InLibraryAndDone(state))
            {
                return new RequestResult(true, DiscordText.AlreadyInLibrary, null, RequestOutcome.AlreadyAvailable);
            }

            if (state.Active != null)
            {
                return JoinActive(caller, state);
            }

            // Anime: the language an admin chose for the show, else the instance's default, whoever asks (a show already
            // there keeps its own).
            var language = state.Replaces ? state.Language : state.NewLanguage;

            return await NewRequestAsync(caller, access, type, externalId, state, seasons, state.Anime == null ? null : language);
        }

        // A title with a fix already in its app gets the fix too, so it still applies; a request made now shows it.
        private async Task ApplyFixInLibraryAsync(TitleState state, ContentType type)
        {
            if (state.Item.LibraryId is { } itemId)
            {
                state.AppliedFix = (await ApplyFixAsync(state.Instance, type, state.Item, itemId))?.Fix.Description;
            }
        }

        // Adds a library title's fix tag beside its own tags, and keeps the item's tags in step so a language switch after
        // it doesn't drop the fix. A failure there never stops the request.
        private async Task<AppliedFix> ApplyFixAsync(BackendInstance instance, ContentType type, MediaLookupResult item, int itemId)
        {
            var externalId = item.ExternalId(type);

            if (_fixes.For(type, externalId, instance) == null)
            {
                return null;
            }

            try
            {
                var applied = await _fixes.ApplyToLibraryAsync(instance, type, externalId, itemId, item.TagIds?.ToList() ?? new List<int>());

                if (applied != null && !item.TagIds.Contains(applied.TagId))
                {
                    item.TagIds.Add(applied.TagId);
                }

                return applied;
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Applying the series fix for {0} on {1} failed", item.Title, instance.Name);
                return null;
            }
        }

        // Duplicate: attach as subscriber instead of a second request. No quota cost.
        private RequestResult JoinActive(RequestCaller caller, TitleState state)
        {
            if (state.CallerOwnsActive)
            {
                return new RequestResult(false, DiscordText.AlreadyRequestedByYou, state.Active, RequestOutcome.Refused);
            }

            if (state.CallerFollows)
            {
                return new RequestResult(false, DiscordText.AlreadyFollowing, state.Active, RequestOutcome.Following);
            }

            Subscribe(state.Active, caller.User.Id);
            _audit.Record(caller.Actor, "request.subscribe", "request", state.Active.Id.ToString());

            var joined = state.Active.HasRequester
                ? DiscordText.Subscribed(state.Active.Label, state.ActiveOwner, state.Active.Id)
                : DiscordText.SubscribedToRecord(state.Active.Label, state.Active.Id);

            return new RequestResult(true, joined, state.Active, RequestOutcome.Following);
        }

        // A title with no open request: a new one, within the caller's limit. Admin requests and
        // auto-approved access are sent at once; the rest wait for an admin.
        private async Task<RequestResult> NewRequestAsync(RequestCaller caller, UserMediaAccess access, ContentType type, int externalId, TitleState state, SeasonChoice seasons, AnimeLanguage? language)
        {
            var item = state.Item;
            var albums = type == ContentType.Music ? ChosenAlbums(state, seasons) : new List<RequestAlbum>();
            var (chosen, future, all) = Parts(type, item, seasons, albums);

            if (type != ContentType.Movie && !chosen.Any() && !future)
            {
                return RequestResult.Refused(type == ContentType.Music ? MusicText.ChooseAlbums : DiscordText.ChooseSeasons);
            }

            if (QuotaRefusal(caller, access, type, externalId) is { } overQuota)
            {
                return overQuota;
            }

            var request = new Request
            {
                OwnerUserId = caller.User.Id,
                ContentType = type,
                Title = item.Title,
                Year = item.Year,
                TmdbId = type == ContentType.Movie ? externalId : null,
                TvdbId = type == ContentType.Tv ? externalId : null,
                Albums = albums,
                Status = RequestStatus.Pending,
                BackendId = state.Instance.Id,
                Seasons = chosen,
                MonitorFutureSeasons = future,
                AllSeasons = all,
                Language = language,
                AppliedFix = state.AppliedFix,
                Edition = state.Version?.Key,
                KeptApart = state.Instance.Config.Purpose == InstancePurpose.SpecialEditions,
                PosterUrl = item.PosterUrl,
                Media = RequestMedia.From(item, Clock()),
                Requested = Clock()
            };

            // An artist: its number and MusicBrainz ID, and the quality chosen on its card.
            if (type == ContentType.Music)
            {
                request.ArtistKey = externalId;
                request.MusicBrainzId = item.MusicBrainzId;
                request.QualityProfileId = seasons?.Quality ?? state.Quality;
            }

            _requests.Insert(request);

            _audit.Record(caller.Actor, "request.create", "request", request.Id.ToString(), $"{request.Label} on {state.Instance.Name}{AskedFor(request)}");

            // Albums of a kind outside the server's default wait for an admin, whatever the member's access.
            if (caller.AsAdmin || (access.State == AccessState.AutoApprove && !request.Albums.Any(a => a.Extra)))
            {
                return await SendNowAsync(caller, request, state);
            }

            await PostApprovalCard(request, state.Instance, item, caller.Name);
            _events.PublishEvent(new AdminQueueChangedEvent());

            return new RequestResult(true, DiscordText.RequestPendingStatus(request), request, RequestOutcome.Pending);
        }

        // What the request asks for, as the audit log adds it after the title: ", Seasons 1–2, Dub, Extended".
        private static string AskedFor(Request request)
        {
            var parts = new List<string>();

            if (request.ContentType is ContentType.Tv or ContentType.Music)
            {
                parts.Add(DiscordText.Seasons(request));
            }

            if (request.Language.HasValue)
            {
                parts.Add(DiscordText.Label(request.Language.Value));
            }

            if (EditionList.Find(request.Edition) is { } version)
            {
                parts.Add(version.Name);
            }

            return string.Concat(parts.Select(p => $", {p}"));
        }

        // The seasons a TV request asks for: All is every season the series has now, otherwise the
        // chosen ones it has (specials only when it has them). No choice is All, plus new seasons
        // while the series continues.
        private static (List<int> Seasons, bool Future, bool All) ChosenSeasons(MediaLookupResult item, SeasonChoice choice)
        {
            choice ??= new SeasonChoice(true, Array.Empty<int>(), item.Continuing);
            var chosen = (choice.All ? item.Seasons : choice.Seasons.Where(s => item.Seasons.Contains(s) || (s == 0 && item.HasSpecials))).Distinct().OrderBy(s => s).ToList();

            // Remembered as all seasons only with new ones too, as the All seasons button asks: the old menu's "all" alone
            // names its seasons.
            return (chosen, choice.Future, choice.All && choice.Future);
        }

        // What a request asks for: a show's seasons, an artist's albums (by their numbers; all of them with new releases),
        // nothing more for a movie.
        private static (List<int> Parts, bool Future, bool All) Parts(ContentType type, MediaLookupResult item, SeasonChoice choice, IEnumerable<RequestAlbum> albums) => type switch
        {
            ContentType.Tv => ChosenSeasons(item, choice),
            ContentType.Music => (albums.Select(a => a.Key).ToList(), choice?.All ?? true, choice?.All ?? true),
            _ => (new List<int>(), false, false)
        };

        // The albums a music request asks for, from the artist's albums as the card listed them, each by its number; none
        // when it's all albums.
        private List<RequestAlbum> ChosenAlbums(TitleState state, SeasonChoice choice)
        {
            if (choice == null || choice.All)
            {
                return new List<RequestAlbum>();
            }

            var keys = choice.Seasons.ToHashSet();

            return state.Albums
                .Select(a => (Album: a, Key: _musicKeys.KeyFor(a.ForeignId)))
                .Where(a => keys.Contains(a.Key))
                .Select(a => new RequestAlbum
                {
                    Key = a.Key,
                    ForeignId = a.Album.ForeignId,
                    Title = a.Album.Title,
                    Year = a.Album.Year,
                    Kind = ReleaseKinds.KindOf(a.Album),
                    Extra = state.DefaultKinds != null && !ReleaseKinds.Allows(state.DefaultKinds, a.Album)
                })
                .ToList();
        }

        // Over the caller's limit for the type: the refusal (recorded), or null while there's room.
        // Admins have no limit.
        private RequestResult QuotaRefusal(RequestCaller caller, UserMediaAccess access, ContentType type, int externalId)
        {
            if (caller.AsAdmin || !access.QuotaLimit.HasValue)
            {
                return null;
            }

            var window = access.QuotaWindow ?? TimeSpan.FromDays(7);
            var counted = _requests.OwnedBy(caller.User.Id)
                .Where(r => r.ContentType == type && r.IsActive && r.Requested > Clock() - window)
                .OrderBy(r => r.Requested)
                .ToList();

            if (counted.Count < access.QuotaLimit.Value)
            {
                return null;
            }

            var nextSlot = counted[counted.Count - access.QuotaLimit.Value].Requested + window;
            _audit.Record(caller.Actor, "request.refused", "title", $"{type}:{externalId}", $"quota {counted.Count}/{access.QuotaLimit}");
            return RequestResult.Refused(DiscordText.QuotaReached(type, access.QuotaLimit.Value, (int)window.TotalDays, nextSlot));
        }

        // An admin's request, or auto-approved access: straight to the instance.
        private async Task<RequestResult> SendNowAsync(RequestCaller caller, Request request, TitleState state)
        {
            request.DecidedByUserId = caller.AsAdmin ? caller.User.Id : null;
            var (sent, _) = await SendAsync(request, state.Instance, state.Item, caller.AsAdmin ? caller.Actor : Actor.System);

            await UpdateCardsAsync(request, state.Item);

            if (request.Status == RequestStatus.Available)
            {
                return new RequestResult(true, DiscordText.RequestAlreadyAvailableStatus(request.Label), request, RequestOutcome.AlreadyAvailable);
            }

            return sent
                ? new RequestResult(true, DiscordText.RequestAddedStatus(request), request, RequestOutcome.Sent)
                : new RequestResult(false, DiscordText.RequestFailedStatus(request), request, RequestOutcome.Failed);
        }

        public async Task<ServiceResult> ApproveAsync(int requestId, Actor admin, string adminName)
        {
            var request = _requests.Find(requestId);

            if (request == null)
            {
                return ServiceResult.Fail(DiscordText.RequestNotFound);
            }

            if (request.Status != RequestStatus.Pending)
            {
                return ServiceResult.Fail(DiscordText.NotPending(request.Id, request.Status));
            }

            var instance = _backends.Find(request.BackendId ?? 0);

            if (instance == null || !instance.Enable)
            {
                return ServiceResult.Fail(Unavailable(instance, request.ContentType));
            }

            var current = await TryLookup(instance, request);

            if (AlreadyThere(request, current))
            {
                return await CloseAsAvailable(request, admin, adminName, current);
            }

            SetDecider(request, admin, adminName);
            _audit.Record(admin, "request.approve", "request", request.Id.ToString());

            var (sent, item) = await SendAsync(request, instance, current, admin);

            if (request.Status == RequestStatus.Available)
            {
                await RefreshOrNotify(request, item, DiscordText.RequestAlreadyAvailableNotice(request.Label, request.Id));
                return ServiceResult.Ok(DiscordText.AdminMarkedAvailable(request));
            }

            await RefreshOrNotify(request, item, sent
                ? DiscordText.RequestApprovedNotice(request.Label, request.Id)
                : DiscordText.RequestFailedMemberNotice(request.Label, request.Id));

            return sent
                ? ServiceResult.Ok(DiscordText.AdminApproved(request, DiscordText.RequestSent(request.Label, request.Id, instance.Name)))
                : ServiceResult.Fail(DiscordText.RequestFailedNotice(request.Label, request.Id, request.DecisionReason));
        }

        public async Task<ServiceResult> DenyAsync(int requestId, string reason, Actor admin, string adminName)
        {
            var request = _requests.Find(requestId);

            if (request == null)
            {
                return ServiceResult.Fail(DiscordText.RequestNotFound);
            }

            if (request.Status != RequestStatus.Pending)
            {
                return ServiceResult.Fail(DiscordText.NotPending(request.Id, request.Status));
            }

            var inLibrary = await TryLookup(_backends.Find(request.BackendId ?? 0), request);

            if (AlreadyThere(request, inLibrary))
            {
                return await CloseAsAvailable(request, admin, adminName, inLibrary);
            }

            request.Status = RequestStatus.Denied;
            request.DecisionReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
            request.Decided = Clock();
            SetDecider(request, admin, adminName);
            _requests.Update(request);

            _audit.Record(admin, "request.deny", "request", request.Id.ToString(), request.DecisionReason);
            await RefreshOrNotify(request, null, DiscordText.RequestDeniedNotice(request.Label, request.Id, request.DecisionReason));

            return ServiceResult.Ok(DiscordText.AdminDenied(request));
        }

        public async Task<ServiceResult> AdminCancelAsync(int requestId, string reason, Actor admin, string adminName)
        {
            var request = _requests.Find(requestId);

            if (request == null)
            {
                return ServiceResult.Fail(DiscordText.RequestNotFound);
            }

            if (!AdminCanCancel(request))
            {
                return ServiceResult.Fail(request.Status == RequestStatus.Approved ? DiscordText.CannotCancelDownloading(request.Id) : DiscordText.CannotCancel(request.Status));
            }

            var instance = _backends.Find(request.BackendId ?? 0);

            // Sending a request that replaces a show's episodes may have failed halfway, with the show changed already.
            var wasSent = request.ExternalItemId.HasValue && (request.Status == RequestStatus.Approved || request.Replaced != null);

            if (wasSent && !await TryUnmonitorAsync(request, instance))
            {
                return ServiceResult.Fail(DiscordText.CancelNotStopped(request));
            }

            if (!wasSent && await TryLookup(instance, request) is { } available && AlreadyThere(request, available))
            {
                return await CloseAsAvailable(request, admin, adminName, available);
            }

            request.Status = RequestStatus.Cancelled;
            request.DecisionReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
            request.Decided = Clock();
            SetDecider(request, admin, adminName);
            _requests.Update(request);

            var reasonDetail = request.DecisionReason != null ? "; " + request.DecisionReason : string.Empty;
            var stopped = request.Replaced == null ? "unmonitored" : "the show as it was before";
            _audit.Record(admin, "request.cancel", "request", request.Id.ToString(), wasSent ? $"{stopped} on {instance.Name}{reasonDetail}" : request.DecisionReason);
            await RefreshOrNotify(request, null, DiscordText.RequestCancelledByAdminNotice(request.Label, request.Id, request.DecisionReason));

            return ServiceResult.Ok(wasSent ? DiscordText.AdminCancelledSent(request, instance.Name) : DiscordText.AdminCancelled(request));
        }

        // Already in Sonarr / Radarr / Lidarr: stop the search there, delete nothing. False when it couldn't. Albums chosen
        // from an artist stop alone: the artist may have others someone wants. A show from before a request for another
        // version of it goes on as it was.
        private async Task<bool> TryUnmonitorAsync(Request request, BackendInstance instance)
        {
            try
            {
                if (request.ContentType == ContentType.Music && !request.AllSeasons)
                {
                    await _lidarr.UnmonitorAlbumsAsync(instance.Config, await AskedAlbumIdsAsync(request, instance));
                }
                else if (request.Replaced != null)
                {
                    await _sonarr.RestoreMonitoringAsync(instance.Config, request.ExternalItemId.Value, request.Replaced.Before, request.Seasons);
                }
                else
                {
                    await _backends.ApiFor(instance).SetMonitoredAsync(instance.Config, request.ExternalItemId.Value, false);
                }

                return true;
            }
            catch (Exception ex) when (ex is BackendException || ex is InvalidOperationException || ex is NullReferenceException)
            {
                _logger.Warn(ex, "Request {0}: could not unmonitor it on {1}", request.Id, instance?.Name);
                return false;
            }
        }

        public async Task<ServiceResult> MarkAvailableAsync(int requestId, Actor admin, string adminName)
        {
            var request = _requests.Find(requestId);

            if (request == null)
            {
                return ServiceResult.Fail(DiscordText.RequestNotFound);
            }

            if (request.Status != RequestStatus.Pending && !Admin.TroubleSource.InTrouble(request))
            {
                return ServiceResult.Fail(DiscordText.NotPending(request.Id, request.Status));
            }

            return await CloseAsAvailable(request, admin, adminName, null);
        }

        // The title is already there: the request ends as available (never "denied"), the user's
        // message and the approval card say so, and the user is told.
        private async Task<ServiceResult> CloseAsAvailable(Request request, Actor admin, string adminName, MediaLookupResult item)
        {
            request.Status = RequestStatus.Available;
            request.DecisionReason = null;
            request.Decided = Clock();
            request.Fulfilled = Clock();
            SetDecider(request, admin, adminName);
            _requests.Update(request);
            SaveEpisodesSeen(request, null);

            _audit.Record(admin, "request.available", "request", request.Id.ToString(), item?.LibraryId != null ? "already in the library" : "marked by the admin");
            await RefreshOrNotify(request, item, DiscordText.RequestAlreadyAvailableNotice(request.Label, request.Id));

            return ServiceResult.Ok(DiscordText.AdminMarkedAvailable(request));
        }

        // A request waiting for approval whose title is in the library already ends as available. Not an artist: being in
        // the library doesn't mean it has the albums asked for. Nor a version that takes the place of what's there.
        private bool AlreadyThere(Request request, MediaLookupResult item) =>
            item?.LibraryId != null && request.ContentType != ContentType.Music && !Replaces(request, _backends.Find(request.BackendId ?? 0));

        private static bool Replaces(Request request, BackendInstance instance) => EditionReplacement.IsAsked(instance, request.ContentType, request.Edition);

        // The deciding admin: the member, or by name an admin who isn't one (the web app).
        private static void SetDecider(Request request, Actor admin, string adminName)
        {
            request.DecidedByUserId = admin.UserId;
            request.DecidedByName = admin.UserId.HasValue ? null : adminName;
        }

        public void DeleteRecord(int requestId, Actor actor)
        {
            var request = _requests.Find(requestId);

            if (request?.Status != RequestStatus.NotInLibrary)
            {
                return;
            }

            _subscribers.DeleteMany(_subscribers.ForRequest(requestId));
            _requests.Delete(requestId);
            _audit.Record(actor, DeleteRecordAction, "request", requestId.ToString(), request.Label);
        }

        // The admin can cancel while it waits for approval, or once sent while nothing is
        // downloading or there yet (later, removal is the way: task 4).
        public static bool AdminCanCancel(Request request) =>
            request.Status == RequestStatus.Pending ||
            Admin.TroubleSource.InTrouble(request) ||
            (request.Status == RequestStatus.Approved && request.Progress == DownloadProgress.None && !(request.AvailableSeasons?.Any() ?? false));

        public async Task<bool> ApplyProgressAsync(Request request, ProgressSnapshot snapshot)
        {
            if (snapshot != null && request.IsWatchedForEpisodes)
            {
                await TellOfNewEpisodesAsync(request, snapshot);
                return false;
            }

            if (snapshot == null || !request.IsTracked)
            {
                return false;
            }

            var wasSoBeforeImport = request.FirstCheckDue;
            request.FirstCheckDue = false;

            var isCountNew = RecordParts(request, snapshot);
            var change = RecordProgress(request, snapshot);

            if (change == ProgressChange.None)
            {
                if (isCountNew)
                {
                    await _feed.UpdateAsync(request);
                }

                return false;
            }

            if (wasSoBeforeImport)
            {
                _events.PublishEvent(new AdminQueueChangedEvent());
            }
            else if (change == ProgressChange.Quiet)
            {
                await RefreshMessagesAsync(request, ownerRepost: false, toldAlready: _subscribers.ForRequest(request.Id).Select(s => s.UserId).ToList());
            }
            else
            {
                await RefreshOrNotify(request, null, request.Status == RequestStatus.Available
                    ? DiscordText.RequestFulfilledNotice(request)
                    : DiscordText.RequestProgressNotice(request));
            }

            return true;
        }

        // A show that's ready got more episodes, in any season: only news for whoever follows it from the feed, which
        // promised it. An episode once seen stays seen, so one replaced by a better copy isn't new.
        private async Task TellOfNewEpisodesAsync(Request request, ProgressSnapshot snapshot)
        {
            var seen = request.EpisodesSeen;
            var added = snapshot.Episodes.Except(seen ?? snapshot.Episodes).ToList();

            if (seen != null && (added.Count == 0 || WaitsForSeason(request, snapshot, added)))
            {
                return;
            }

            SaveEpisodesSeen(request, snapshot.Episodes.Union(seen ?? new List<int>()));
            _seasonsSince.TryRemove(request.Id, out _);

            if (added.Count > 0)
            {
                var item = await ItemForAsync(request);
                await RefreshFollowers(request, item, DiscordText.NewEpisodes(added.Count), EpisodeFollowers(request), null);
            }
        }

        // Null: whatever is there at the next look is where the news starts.
        private void SaveEpisodesSeen(Request request, IEnumerable<int> episodes)
        {
            request.EpisodesSeen = episodes?.ToList();
            _requests.SetFields(request, r => r.EpisodesSeen);
        }

        // Two requests can be for one show (two versions of it): someone who follows both hears from the older one.
        private IEnumerable<RequestSubscriber> EpisodeFollowers(Request request)
        {
            var older = _requests.ReadyOn(request.BackendId.Value, request.ExternalItemId.Value).Where(r => r.Id < request.Id && r.IsWatchedForEpisodes);
            var told = older.SelectMany(FeedFollowers).Select(f => f.UserId).ToHashSet();

            return FeedFollowers(request).Where(f => !told.Contains(f.UserId));
        }

        // The rest of a new episode's season is still coming in: told of together, once it's there or SeasonWait is over.
        private bool WaitsForSeason(Request request, ProgressSnapshot snapshot, IReadOnlyList<int> added)
        {
            if (!added.Select(Request.SeasonOf).Intersect(snapshot.SeasonsArriving).Any())
            {
                return false;
            }

            var since = _seasonsSince.GetOrAdd(request.Id, _ => Clock());

            return Clock() - since < SeasonWait;
        }

        private IEnumerable<RequestSubscriber> FeedFollowers(Request request) => _subscribers.ForRequest(request.Id).Where(f => f.FromFeed);

        // The count of what's there so far, which only the feed shows; true when it moved. RecordProgress saves it.
        private static bool RecordParts(Request request, ProgressSnapshot snapshot)
        {
            var before = (request.PartsHave, request.PartsTotal);
            request.PartsHave = snapshot.Have;
            request.PartsTotal = snapshot.Total;

            return before != (snapshot.Have, snapshot.Total);
        }

        // What a look at a download brought. Quiet: its messages say so where they are, and nobody is pinged for it: the app is
        // searching again, or the trouble they heard of is about more episodes, or has another reason.
        private enum ProgressChange
        {
            None,
            Quiet,
            News
        }

        // The request saved as the snapshot says, with what changed in its history.
        private ProgressChange RecordProgress(Request request, ProgressSnapshot snapshot)
        {
            request.Watched = snapshot.Complete ? null : snapshot.Watched.ToList();

            if (snapshot.SizeLeft != request.ProgressSizeLeft)
            {
                request.ProgressSizeLeft = snapshot.SizeLeft;
                request.ProgressSince = Clock();
            }

            var seasons = snapshot.AvailableSeasons.Distinct().OrderBy(s => s).ToList();
            var detail = IsTrouble(snapshot.Progress) ? snapshot.Detail : null;
            var isNewState = snapshot.Progress != request.Progress;
            var isStillTrouble = IsTrouble(request.Progress) && IsTrouble(snapshot.Progress);
            var isNews = snapshot.Complete || (isNewState && snapshot.Progress != DownloadProgress.None && !isStillTrouble) || !seasons.SequenceEqual(request.AvailableSeasons ?? new List<int>());

            if (!isNews && !isNewState && detail == request.ProgressDetail)
            {
                _requests.Update(request);
                return ProgressChange.None;
            }

            request.AvailableSeasons = seasons;
            request.ProgressDetail = detail;

            if (snapshot.Complete)
            {
                RecordReady(request, snapshot);
                return ProgressChange.News;
            }

            request.Progress = snapshot.Progress;
            _requests.Update(request);
            _audit.Record(Actor.System, "request.progress", "request", request.Id.ToString(), $"{snapshot.Progress}{(seasons.Any() ? $", {DiscordText.AvailableParts(request)} available" : string.Empty)}{(detail != null ? ": " + detail : string.Empty)}");

            return isNews ? ProgressChange.News : ProgressChange.Quiet;
        }

        private static bool IsTrouble(DownloadProgress progress) => progress is DownloadProgress.Stalled or DownloadProgress.Failed;

        private void RecordReady(Request request, ProgressSnapshot snapshot)
        {
            request.Status = RequestStatus.Available;
            request.Progress = DownloadProgress.Imported;
            request.Fulfilled = Clock();
            request.ProgressSizeLeft = null;
            _requests.Update(request);

            // Ready again, after seasons were added: that news covers the seasons asked for, and others are still to tell.
            var covered = request.EpisodesSeen == null ? snapshot.Episodes : snapshot.Episodes.Where(e => request.Seasons.Contains(Request.SeasonOf(e)));
            SaveEpisodesSeen(request, covered.Union(request.EpisodesSeen ?? new List<int>()));
            _audit.Record(Actor.System, "request.fulfilled", "request", request.Id.ToString(), request.ContentType == ContentType.Movie ? null : DiscordText.AvailableParts(request));
        }

        public bool CanAddSeasons(Request request, RequestarrUser user, bool asAdmin) =>
            request is { ContentType: ContentType.Tv, IsActive: true } &&
            (asAdmin || (user != null && (request.OwnerUserId == user.Id || _subscribers.ForRequest(request.Id).Any(s => s.UserId == user.Id))));

        public async Task<ServiceResult> AddSeasonsAsync(int requestId, RequestarrUser user, bool asAdmin, Actor actor, SeasonChoice add)
        {
            var request = _requests.Find(requestId);

            if (request == null)
            {
                return ServiceResult.Fail(DiscordText.RequestNotFound);
            }

            if (!CanAddSeasons(request, user, asAdmin))
            {
                return ServiceResult.Fail(request.ContentType != ContentType.Tv || request.IsActive ? DiscordText.NotYourRequest : DiscordText.CannotAddSeasons(request.Status));
            }

            var seasons = (add?.Seasons ?? Array.Empty<int>()).Except(request.Seasons).Distinct().OrderBy(s => s).ToList();
            var future = (add?.Future ?? false) && !request.MonitorFutureSeasons;

            if (!seasons.Any() && !future)
            {
                return ServiceResult.Fail(DiscordText.NothingNewToAdd);
            }

            var instance = _backends.Find(request.BackendId ?? 0);

            // Sent already: Sonarr monitors and searches the new seasons now. Pending: they go with it on approval.
            if (request.Status != RequestStatus.Pending && request.ExternalItemId.HasValue && await AddOnSonarrAsync(request, instance, seasons, future) is { } failed)
            {
                return failed;
            }

            request.Seasons = request.Seasons.Concat(seasons).Distinct().OrderBy(s => s).ToList();
            request.MonitorFutureSeasons |= future;

            if (request.Status == RequestStatus.Available)
            {
                // Fulfilled before: the new seasons are on their way, so it's tracked again.
                request.Status = RequestStatus.Approved;
                request.Progress = DownloadProgress.None;
                request.FirstCheckDue = false;
                (request.PartsHave, request.PartsTotal) = (0, 0);
            }

            _requests.Update(request);

            var added = DiscordText.AddedSeasons(seasons, future);
            _audit.Record(actor, "request.seasons.add", "request", request.Id.ToString(), added);
            await RefreshOrNotify(request, null, DiscordText.SeasonsAddedNotice(request.Label, request.Id, added), skipUserId: user?.Id);

            return ServiceResult.Ok(DiscordText.SeasonsAdded(request, added, request.Status == RequestStatus.Pending));
        }

        // Sonarr monitors and searches the new seasons of a sent request: null when it did, else why not.
        private async Task<ServiceResult> AddOnSonarrAsync(Request request, BackendInstance instance, List<int> seasons, bool future)
        {
            if (instance == null || !instance.Enable)
            {
                return ServiceResult.Fail(Unavailable(instance, ContentType.Tv));
            }

            try
            {
                // The library may have the seasons already, but not in the version asked for.
                if (Replaces(request, instance))
                {
                    await _sonarr.SearchSeasonsAsync(instance.Config, request.ExternalItemId.Value, seasons, future);
                    request.Replaced?.Search(seasons, Clock());
                }
                else
                {
                    await _sonarr.AddSeasonsAsync(instance.Config, request.ExternalItemId.Value, seasons, future);
                }

                return null;
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Adding seasons to request {0} on {1} failed", request.Id, instance.Name);
                return ServiceResult.Fail(DiscordText.BackendUnavailable);
            }
        }

        public async Task<ServiceResult> SearchAgainAsync(int requestId, Actor admin)
        {
            var request = _requests.Find(requestId);

            if (request == null)
            {
                return ServiceResult.Fail(DiscordText.RequestNotFound);
            }

            if (request.Status != RequestStatus.Approved || !request.ExternalItemId.HasValue)
            {
                return ServiceResult.Fail(DiscordText.NothingToSearch(request));
            }

            var instance = _backends.Find(request.BackendId ?? 0);

            try
            {
                await SearchAsync(request, instance);
            }
            catch (Exception ex) when (ex is BackendException || ex is NullReferenceException)
            {
                _logger.Warn(ex, "Request {0}: search on {1} failed", request.Id, instance?.Name);
                return ServiceResult.Fail(DiscordText.RequestsPaused(request.ContentType));
            }

            _audit.Record(admin, "request.search", "request", request.Id.ToString(), instance.Name);
            return ServiceResult.Ok(DiscordText.SearchingAgain(request, instance.Name));
        }

        // The title's search, or for albums chosen from an artist, theirs alone.
        private async Task SearchAsync(Request request, BackendInstance instance)
        {
            if (request.ContentType == ContentType.Music && !request.AllSeasons)
            {
                await _lidarr.SearchAlbumsAsync(instance.Config, await AskedAlbumIdsAsync(request, instance));
            }
            else
            {
                await _backends.ApiFor(instance).SearchAsync(instance.Config, request.ExternalItemId.Value);
            }
        }

        // The albums a music request asked for, by their IDs in Lidarr.
        private async Task<List<int>> AskedAlbumIdsAsync(Request request, BackendInstance instance)
        {
            var asked = request.Albums.Select(a => a.ForeignId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var albums = await _lidarr.GetAlbumsAsync(instance.Config, request.ExternalItemId.Value);

            return albums.Where(a => asked.Contains(a.ForeignId)).Select(a => a.Id).ToList();
        }

        public async Task<ServiceResult> RetrySendAsync(int requestId, Actor admin)
        {
            var request = _requests.Find(requestId);

            if (request == null)
            {
                return ServiceResult.Fail(DiscordText.RequestNotFound);
            }

            if (request.Status != RequestStatus.Failed)
            {
                return ServiceResult.Fail(DiscordText.NothingToRetry(request));
            }

            var instance = NewHomeIfDeleted(request) ?? _backends.Find(request.BackendId ?? 0);

            if (instance == null || !instance.Enable)
            {
                return ServiceResult.Fail(Unavailable(instance, request.ContentType));
            }

            _audit.Record(admin, "request.retry", "request", request.Id.ToString());
            request.DecisionReason = null;

            // It may go to another app, where the same numbers are other episodes.
            request.Watched = new List<PartWatch>();
            request.HistoryAsked = null;
            var (sent, item) = await SendAsync(request, instance, null, admin);

            await RefreshOrNotify(request, item, sent
                ? DiscordText.RequestApprovedNotice(request.Label, request.Id)
                : DiscordText.RequestFailedMemberNotice(request.Label, request.Id));

            return sent || request.Status == RequestStatus.Available
                ? ServiceResult.Ok(DiscordText.RequestSent(request.Label, request.Id, instance.Name))
                : ServiceResult.Fail(DiscordText.RequestFailedNotice(request.Label, request.Id, request.DecisionReason));
        }

        // Why a request's instance can't take it: turned off or deleted pauses its requests; none means none was set up.
        private static string Unavailable(BackendInstance instance, ContentType type) =>
            instance == null ? DiscordText.NoBackend(type) : DiscordText.RequestsPausedForNow(type);

        // A request whose instance was deleted goes where its kind goes on Retry (anime, which has a language, to the
        // Anime Sonarr), as a new title there. A version picked goes where that version does.
        private BackendInstance NewHomeIfDeleted(Request request)
        {
            if (_backends.Find(request.BackendId ?? 0) is not { IsDeleted: true } || _backends.ForRequest(request.ContentType, request.Language.HasValue) is not { } home)
            {
                return null;
            }

            var target = EditionList.Find(request.Edition) is { } version ? _editions.Route(request.ContentType, home, version) : home;

            if (target != null)
            {
                request.BackendId = target.Id;
                request.KeptApart = target.Config.Purpose == InstancePurpose.SpecialEditions;
                request.ExternalItemId = null;
            }

            return target;
        }

        public IReadOnlyList<string> PeopleOn(Request request)
        {
            var people = new[] { (UserId: request.OwnerUserId, Role: DiscordText.Requester) }
                .Concat(_subscribers.ForRequest(request.Id).Select(s => (s.UserId, Role: DiscordText.Follower)));
            var lines = new List<string>();

            foreach (var (userId, role) in people)
            {
                var user = _users.Find(userId);

                if (user == null)
                {
                    continue;
                }

                var access = AccessFor(user, request.ContentType);
                var window = access.QuotaWindow ?? TimeSpan.FromDays(7);
                var used = _requests.OwnedBy(user.Id).Count(r => r.ContentType == request.ContentType && r.IsActive && r.Requested > Clock() - window);
                var pending = _requests.OwnedBy(user.Id).Count(r => r.Status == RequestStatus.Pending);

                lines.Add(DiscordText.PersonLine(user.DisplayName, role, request.ContentType, access.State, used, access.QuotaLimit, (int)window.TotalDays, pending));
            }

            return lines;
        }

        // A follower joins: no quota cost.
        private void Subscribe(Request request, int userId) =>
            _subscribers.Insert(new RequestSubscriber { RequestId = request.Id, UserId = userId, Added = Clock() });

        public string FollowFromFeed(int requestId, RequestarrUser user, Actor actor)
        {
            var request = _requests.Find(requestId);

            // A card's number belongs to another request when Requestarr was set up afresh on the same server.
            if (request?.IsActive != true || request.FeedMessageId == null)
            {
                return DiscordText.RequestNotFound;
            }

            if (user.PrivateChannelId == null)
            {
                return DiscordText.NotAUser;
            }

            if (request.OwnerUserId == user.Id)
            {
                return DiscordText.FeedOwnRequest(request.Label);
            }

            var follower = _subscribers.ForRequest(requestId).FirstOrDefault(s => s.UserId == user.Id);

            if (follower is { FromFeed: true } && Unfollow(requestId, user, actor))
            {
                return DiscordText.FeedNotFollowing(request.Label);
            }

            if (AccessFor(user, request.ContentType).State == AccessState.Off)
            {
                return DiscordText.AccessOff(request.ContentType);
            }

            // Someone who followed it another way keeps their message, and stops with the next press.
            follower ??= new RequestSubscriber { RequestId = request.Id, UserId = user.Id, Added = Clock() };
            follower.FromFeed = true;
            _subscribers.Upsert(follower);
            _audit.Record(actor, "request.subscribe", "request", request.Id.ToString(), "from the feed");

            return DiscordText.FeedFollowing(request.Label);
        }

        public Request FollowTitle(RequestarrUser user, Actor actor, LibraryRecord title)
        {
            if (title.ExternalId is not { } externalId)
            {
                return null;
            }

            var request = _requests.ActiveOn(title.BackendId, title.Type, externalId) ?? RecordLibraryTitle(title, actor);

            if (request.OwnerUserId == user.Id || _subscribers.ForRequest(request.Id).Any(s => s.UserId == user.Id))
            {
                return null;
            }

            Subscribe(request, user.Id);
            _audit.Record(actor, "request.subscribe", "request", request.Id.ToString(), "replaced a bad copy");

            return request;
        }

        // As an import records a title already in the library: Available and linked to the title, but with no requester,
        // so it's nobody's request and counts against nobody's limits. Nothing is sent to the app. An artist's record is
        // the whole artist (no albums named), as an import's is.
        private Request RecordLibraryTitle(LibraryRecord title, Actor actor)
        {
            var now = Clock();
            var request = new Request
            {
                OwnerUserId = Request.NoRequester,
                ContentType = title.Type,
                Title = title.Item.Title,
                Year = title.Item.Year,
                TvdbId = title.Type == ContentType.Tv ? title.Item.TvdbId : null,
                TmdbId = title.Type == ContentType.Movie ? title.Item.TmdbId : null,
                MusicBrainzId = title.Type == ContentType.Music ? title.Item.MusicBrainzId : null,
                ArtistKey = title.Type == ContentType.Music ? title.Item.ArtistKey : null,
                BackendId = title.BackendId,
                ExternalItemId = title.ItemId,
                PosterUrl = title.Item.PosterUrl,
                Seasons = title.Seasons.ToList(),
                Status = RequestStatus.Available,
                Progress = DownloadProgress.Imported,
                Requested = now,
                Decided = now,
                Fulfilled = now
            };

            _requests.Insert(request);
            _audit.Record(actor, RecordedAction, "request", request.Id.ToString(), $"{request.Label}: in the library, {DiscordText.NotRequested}");

            return request;
        }

        public bool Unfollow(int requestId, RequestarrUser user, Actor actor)
        {
            var follow = _subscribers.ForRequest(requestId).FirstOrDefault(s => s.UserId == user.Id);

            if (follow == null)
            {
                return false;
            }

            _subscribers.Delete(follow);
            _audit.Record(actor, "request.unsubscribe", "request", requestId.ToString());

            return true;
        }

        public void AttachFollowerMessage(int requestId, int userId, ulong channelId, ulong messageId)
        {
            var subscriber = _subscribers.ForRequest(requestId).FirstOrDefault(s => s.UserId == userId);

            if (subscriber == null)
            {
                return;
            }

            subscriber.MessageChannelId = channelId.ToString();
            subscriber.MessageId = messageId.ToString();
            _subscribers.Update(subscriber);
        }

        public void AttachMessage(int requestId, ulong channelId, ulong messageId)
        {
            var request = _requests.Find(requestId);

            if (request == null)
            {
                return;
            }

            request.MessageChannelId = channelId.ToString();
            request.MessageId = messageId.ToString();
            _requests.Update(request);
        }

        public Task<InteractionReply> StatusReplyAsync(Request request, MediaLookupResult item = null) => StatusReplyAsync(request, item, null);

        public async Task<InteractionReply> StatusReplyForAsync(Request request, RequestarrUser viewer, string note = null)
        {
            if (viewer == null || viewer.Id == request.OwnerUserId)
            {
                return await StatusReplyAsync(request, null, note);
            }

            var follower = _subscribers.ForRequest(request.Id).FirstOrDefault(s => s.UserId == viewer.Id);

            return RequestCards.Status(request, await ItemForAsync(request), null, note, OwnerNameFor(request, follower));
        }

        // Whose request it is, on a follower's message: null for a recorded library show, which has nobody to name, and for
        // someone who followed it from the feed.
        private string OwnerNameFor(Request request, RequestSubscriber follower) => request.HasRequester && follower?.FromFeed != true ? OwnerName(request) : null;

        public Task<MediaLookupResult> ItemForAsync(Request request) => TryLookup(_backends.Find(request.BackendId ?? 0), request);

        public async Task<MediaLookupResult> LookupItemAsync(BackendInstance instance, ContentType type, int externalId)
        {
            try
            {
                var item = await Lookup(instance, type, externalId);

                if (item != null)
                {
                    await _metadata.EnrichAsync(type, new[] { item });
                }

                return item;
            }
            catch (BackendException)
            {
                return null;
            }
        }

        public async Task<IReadOnlyCollection<int>> ApplyRemovalAsync(Request request, IReadOnlyCollection<int> seasons, string note, IReadOnlyCollection<int> toldAlready)
        {
            if (seasons == null || seasons.Count == 0)
            {
                request.Status = RequestStatus.Removed;
            }
            else
            {
                request.Seasons = request.Seasons.Except(seasons).ToList();
                request.AvailableSeasons = (request.AvailableSeasons ?? new List<int>()).Except(seasons).ToList();
                request.Albums?.RemoveAll(a => seasons.Contains(a.Key));
                SaveEpisodesSeen(request, request.EpisodesSeen?.Where(e => !seasons.Contains(Request.SeasonOf(e))));

                if (request.Seasons.Count == 0 && !request.MonitorFutureSeasons)
                {
                    request.Status = RequestStatus.Removed;
                }
            }

            _requests.Update(request);
            _audit.Record(Actor.System, RemovedAction, "request", request.Id.ToString(), RemovedParts(request, seasons));
            await RefreshMessagesAsync(request, null, ownerRepost: true, note, toldAlready: toldAlready);

            return _subscribers.ForRequest(request.Id).Select(f => f.UserId).ToList();
        }

        private static string RemovedParts(Request request, IReadOnlyCollection<int> seasons)
        {
            if (seasons == null || seasons.Count == 0)
            {
                return "whole title";
            }

            return request.ContentType == ContentType.Music ? $"{seasons.Count} of its albums" : DiscordText.PlainSeasons(seasons);
        }

        public async Task CloseGoneFromLibraryAsync(Request request, string instanceName)
        {
            request.Status = RequestStatus.Removed;
            _requests.Update(request);
            _audit.Record(Actor.System, RemovedAction, "request", request.Id.ToString(), $"whole title: no longer in {instanceName}, deleted there outside Requestarr");
            await RefreshOrNotify(request, null, DiscordText.GoneFromLibrary(request));
        }

        public async Task ReopenAsync(Request request, ProgressSnapshot snapshot)
        {
            request.Status = RequestStatus.Approved;
            request.Fulfilled = null;
            RecordParts(request, snapshot);
            RecordProgress(request, snapshot);
            await RefreshOwnerMessageAsync(request);
            await UpdateCardsAsync(request, null);
            _events.PublishEvent(new AdminQueueChangedEvent());
        }

        public async Task RefreshOwnerMessageAsync(Request request)
        {
            if (!ulong.TryParse(request.MessageChannelId, out var channel) || !ulong.TryParse(request.MessageId, out var message))
            {
                return;
            }

            try
            {
                var reply = RequestCards.Status(request, null, Mention(request.OwnerUserId), null, null);
                await _gateway.EditMessageAsync(channel, message, WithRemoval(reply, request));
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Request {0}: its message could not be edited", request.Id);
            }
        }

        public async Task<IReadOnlyCollection<int>> ApplyQualityAsync(BackendInstance instance, int artistKey, int qualityId, string notice, string note)
        {
            var told = new HashSet<int>();

            foreach (var request in _requests.ForTitle(ContentType.Music, artistKey).Where(r => r.BackendId == instance.Id && r.IsActive))
            {
                request.QualityProfileId = qualityId;
                _requests.Update(request);
                await RefreshOrNotify(request, null, notice, note);

                told.Add(request.OwnerUserId);
                told.UnionWith(_subscribers.ForRequest(request.Id).Select(s => s.UserId));
            }

            return told;
        }

        public async Task<IReadOnlyCollection<int>> ApplyLanguageAsync(BackendInstance instance, int tvdbId, AnimeLanguage language)
        {
            var told = new HashSet<int>();

            foreach (var request in _requests.ForTitle(ContentType.Tv, tvdbId).Where(r => r.BackendId == instance.Id && r.IsActive && r.Language.HasValue))
            {
                request.Language = language;
                _requests.Update(request);
                await RefreshOrNotify(request, null, DiscordText.AnimeSwitchedNotice(request.Label, language), DiscordText.AnimeSwitchedNote(language));

                told.Add(request.OwnerUserId);
                told.UnionWith(_subscribers.ForRequest(request.Id).Select(s => s.UserId));
            }

            return told;
        }

        // The owner's request message: Remove… on a downloaded title with no removal open; a line
        // while one is (the vote itself is in their channel).
        private InteractionReply WithRemoval(InteractionReply reply, Request request)
        {
            var open = _removals.ForRequest(request.Id).FirstOrDefault(p => p.IsOpen);

            if (open != null)
            {
                return new InteractionReply
                {
                    Content = DiscordLimits.Truncate($"{reply.Content}\n{DiscordText.RemovalLine(open, 0, OwnerName(request)).Split(" · ")[0]}", DiscordLimits.MessageLength),
                    Embeds = reply.Embeds,
                    KeepEmbeds = reply.KeepEmbeds,
                    Buttons = reply.Buttons
                };
            }

            if (RequestCards.Downloaded(request))
            {
                reply.Buttons.Add(new InteractionButton { CustomId = $"{Removals.RemovalRoutes.User}:{request.Id}", Label = DiscordText.RemoveRequestLabel, Style = ButtonStyle.Secondary });
            }

            return reply;
        }

        private async Task<InteractionReply> StatusReplyAsync(Request request, MediaLookupResult item, string note)
        {
            item ??= await ItemForAsync(request);
            var reply = RequestCards.Status(request, item, null, note, null);

            return WithRemoval(reply, request);
        }

        public async Task<ServiceResult> CancelAsync(RequestCaller caller, int requestId)
        {
            var request = _requests.Find(requestId);

            if (request == null)
            {
                return ServiceResult.Fail(DiscordText.RequestNotFound);
            }

            if (caller.User == null || request.OwnerUserId != caller.User.Id)
            {
                return ServiceResult.Fail(DiscordText.NotYourRequest);
            }

            if (request.Status != RequestStatus.Pending)
            {
                return ServiceResult.Fail(DiscordText.CannotCancel(request.Status));
            }

            request.Status = RequestStatus.Cancelled;
            request.Decided = Clock();
            _requests.Update(request);
            _audit.Record(caller.Actor, "request.cancel", "request", request.Id.ToString());
            await RefreshMessagesAsync(request, null, ownerRepost: false, notice: DiscordText.RequestCancelled(request.Label, request.Id));

            return ServiceResult.Ok(DiscordText.RequestCancelled(request.Label, request.Id));
        }

        public List<Request> List(RequestarrUser user, bool all, RequestStatus? status, ContentType? type)
        {
            IEnumerable<Request> requests;

            if (all && user == null)
            {
                requests = _requests.All();
            }
            else
            {
                var followed = _subscribers.ForUser(user.Id).Select(s => s.RequestId).ToHashSet();
                requests = _requests.OwnedBy(user.Id).Concat(_requests.Get(followed));
            }

            return requests
                .Where(r => status == null || r.Status == status)
                .Where(r => type == null || r.ContentType == type)
                .GroupBy(r => r.Id).Select(g => g.First())
                .Newest()
                .ToList();
        }

        public string DisplayName(int? userId) => userId.HasValue ? _users.Find(userId.Value)?.DisplayName : null;

        public string DecidedBy(Request request) => DisplayName(request.DecidedByUserId) ?? request.DecidedByName;

        public string OwnerName(Request request) =>
            request.HasRequester ? _users.Find(request.OwnerUserId)?.DisplayName ?? $"user {request.OwnerUserId}" : DiscordText.NotRequested;

        public string QuotaSummary(RequestarrUser user)
        {
            var lines = new List<string> { $"**{user.DisplayName}**" };

            foreach (var type in ContentTypes.Offered.Where(_backends.EverConnected))
            {
                var access = AccessFor(user, type);
                var window = access.QuotaWindow ?? TimeSpan.FromDays(7);
                var counted = _requests.OwnedBy(user.Id).Where(r => r.ContentType == type && r.IsActive && r.Requested > Clock() - window).OrderBy(r => r.Requested).ToList();
                DateTime? next = access.QuotaLimit.HasValue && counted.Count >= access.QuotaLimit.Value
                    ? counted[counted.Count - access.QuotaLimit.Value].Requested + window
                    : null;

                lines.Add(DiscordText.QuotaLine(type, access.State, counted.Count, access.QuotaLimit, (int)window.TotalDays, next));
            }

            return string.Join("\n", lines);
        }

        // Adds the title to the instance: its quality profile, root folder, series type,
        // monitored, search started. Records the item ID; failures mark the request Failed.
        private async Task<(bool Sent, MediaLookupResult Item)> SendAsync(Request request, BackendInstance instance, MediaLookupResult item, Actor actor)
        {
            try
            {
                var api = _backends.ApiFor(instance);
                item ??= await Lookup(instance, request.ContentType, request.ExternalId.Value)
                         ?? throw new BackendException(DiscordText.TitleNotFound);

                var profiles = await api.GetQualityProfilesAsync(instance.Config);
                var replaces = item.LibraryId.HasValue && Replaces(request, instance);
                request.Replaced = replaces ? request.Replaced : null;
                var profile = ChosenProfile(request, item, profiles, replaces)
                              ?? BackendService.ResolveProfile(profiles, instance.Config.QualityProfile)
                              ?? throw new BackendException($"its quality profile '{instance.Config.QualityProfile}' isn't there any more");
                var root = instance.Config.RootFolder ?? (await api.GetRootFoldersAsync(instance.Config)).FirstOrDefault()
                           ?? throw new BackendException("there's no root folder to add it to");

                // Anime always goes in as Sonarr's Anime type (absolute numbering, scene mapping). With
                // sub/dub on, it's tagged with its language so the matching release profile applies.
                var seriesType = item.IsAnime ? "anime" : instance.Config.SeriesType;

                NameAllSeasons(request, item);
                var (tags, fix) = await TagsAsync(request, instance, item);
                var edition = await _editions.PrepareAsync(instance, request, profile.Id, actor);
                var profileId = edition.QualityProfileId ?? profile.Id;

                // A show whose episodes are replaced is in the library already, told apart there (KeepApartAsync).
                var alike = replaces ? LookalikeSetup.None : await _lookalikes.PrepareAsync(instance, request.ContentType, item);
                var folderEnding = Joined(alike.FolderEnding, edition.FolderEnding);
                tags.AddRange(new[] { edition.TagId, alike.TagId }.OfType<int>());

                await _editionSearch.MakeWayAsync(request.ContentType, request.ExternalId.Value);

                request.ExternalItemId = request.ContentType switch
                {
                    ContentType.Movie => await _radarr.AddMovieAsync(instance.Config, item, profileId, root, tags, folderEnding),
                    ContentType.Music => await _music.SendAsync(request, instance, item, profileId, root),
                    _ when replaces => await ReplaceShowAsync(request, instance, item.LibraryId.Value, profileId),
                    _ => await _sonarr.AddSeriesAsync(instance.Config, item, profileId, root, seriesType, request.Seasons, request.MonitorFutureSeasons, tags, folderEnding)
                };

                request.QualityProfileId = profileId;
                request.RootFolderPath = root;
                request.Status = RequestStatus.Approved;
                request.FirstCheckDue = false;
                request.SummaryDue = false;
                request.Decided = Clock();
                _requests.Update(request);
                _lookalikes.Watch(request, alike);
                _audit.Record(actor, "request.send", "request", request.Id.ToString(), $"{instance.Name} item {request.ExternalItemId}, profile {profile.Name}, root {root}{ShowDetail(request, seriesType, tags)}");

                if (fix != null)
                {
                    _audit.Record(actor, "seriesfix.applied", "request", request.Id.ToString(), $"{fix.Fix.Name} on {instance.Name}");
                }

                return (true, item);
            }
            catch (BackendException ex) when (AlreadyAdded(ex))
            {
                return await AlreadyThereAsync(request, instance, item, actor);
            }
            catch (Exception ex) when (ex is BackendException || ex is InvalidOperationException)
            {
                _logger.Error(ex, "Sending request {0} to {1} failed", request.Id, instance.Name);

                request.Status = RequestStatus.Failed;
                request.DecisionReason = ex.Message;
                request.Decided = Clock();
                _requests.Update(request);

                _audit.Record(actor, "request.failed", "request", request.Id.ToString(), ex.Message);

                return (false, item);
            }
        }

        private static string Joined(string first, string second) => first == null || second == null ? first ?? second : $"{first} {second}";

        // All seasons is every season the series has now, with one that aired while the request waited.
        private static void NameAllSeasons(Request request, MediaLookupResult item)
        {
            if (request.AllSeasons)
            {
                request.Seasons = request.Seasons.Where(s => s == 0).Concat(item.Seasons).Distinct().OrderBy(s => s).ToList();
            }
        }

        private static string ShowDetail(Request request, string seriesType, List<int> tags)
        {
            var tagDetail = tags.Any() ? $", tags {string.Join(", ", tags)}" : string.Empty;

            return request.ContentType == ContentType.Tv ? $", type {seriesType ?? "standard"}{tagDetail}" : string.Empty;
        }

        // A version that takes the place of a library show's episodes: the show moves to the profile that prefers it, and
        // the seasons asked for are searched again. What it has stays until the better copy arrives.
        private async Task<int> ReplaceShowAsync(Request request, BackendInstance instance, int seriesId, int profileId)
        {
            // Noted before anything changes, and kept through a Retry: what a failure halfway leaves can still be put back.
            if (request.Replaced == null || request.ExternalItemId != seriesId)
            {
                request.Replaced = new ReplacedShow { Before = await _sonarr.GetMonitoringAsync(instance.Config, seriesId) };
                request.ExternalItemId = seriesId;
            }

            request.Replaced.Search(request.Seasons, Clock());
            await _sonarr.SetQualityProfileAsync(instance.Config, seriesId, profileId);
            await _sonarr.SearchSeasonsAsync(instance.Config, seriesId, request.Seasons, request.MonitorFutureSeasons);

            return seriesId;
        }

        // Music: the quality profile chosen on the request card, or an artist in the library keeps its own, as a show
        // whose episodes are replaced does. Null for the instance's.
        private static NamedItem ChosenProfile(Request request, MediaLookupResult item, IReadOnlyList<NamedItem> profiles, bool replaces)
        {
            if (request.ContentType != ContentType.Music && !replaces)
            {
                return null;
            }

            var wanted = item.LibraryId.HasValue ? item.QualityProfileId : request.QualityProfileId;

            return profiles.FirstOrDefault(p => p.Id == wanted);
        }

        // The tags a title goes in with: an anime show's language's, and its series fix's, built in its Sonarr or Radarr
        // now. The request keeps the fix's description for its card (cleared when it goes in without one, as on a Retry
        // after turning it off).
        private async Task<(List<int> Tags, AppliedFix Fix)> TagsAsync(Request request, BackendInstance instance, MediaLookupResult item)
        {
            var tags = new List<int>();

            if (request.Language.HasValue && await _anime.TagsAsync(instance) is { } animeTags)
            {
                tags.Add(animeTags.For(request.Language.Value));
            }

            var fix = await _fixes.BuildAsync(instance, request.ContentType, item.ExternalId(request.ContentType));
            request.AppliedFix = fix?.Fix.Description;

            if (fix != null)
            {
                tags.Add(fix.TagId);
            }

            return (tags, fix);
        }

        // Someone added it to the instance since the request was made: it's there, and a title with a fix gets it. A show
        // whose episodes the version asked for replaces is sent again, as the library show it is.
        private async Task<(bool Sent, MediaLookupResult Item)> AlreadyThereAsync(Request request, BackendInstance instance, MediaLookupResult item, Actor actor)
        {
            _logger.Info("Request {0}: {1} already has it", request.Id, instance.Name);

            if (request.ContentType != ContentType.Music && await TryLookup(instance, request) is { LibraryId: { } itemId } there)
            {
                if (Replaces(request, instance))
                {
                    return await SendAsync(request, instance, there, actor);
                }

                request.AppliedFix = (await ApplyFixAsync(instance, request.ContentType, there, itemId))?.Fix.Description ?? request.AppliedFix;
            }

            request.Status = RequestStatus.Available;
            request.DecisionReason = null;
            request.Decided = Clock();
            request.Fulfilled = Clock();
            _requests.Update(request);
            _audit.Record(actor, "request.available", "request", request.Id.ToString(), $"already on {instance.Name}");

            return (false, item);
        }

        // Radarr / Sonarr reject a second add with "This movie / series has already been added".
        private static bool AlreadyAdded(BackendException ex) => ex.Message.Contains("already been added", StringComparison.OrdinalIgnoreCase);

        private async Task PostApprovalCard(Request request, BackendInstance instance, MediaLookupResult item, string ownerName)
        {
            var adminChannel = ulong.Parse(_guildSetup.GetConfig().AdminChannelId);

            var id = await _gateway.SendMessageAsync(adminChannel, RequestCards.Approval(request, ownerName, instance.Name, item));
            request.AdminMessageId = id.ToString();
            _requests.Update(request);
        }

        // After a request changes while its people are no longer in the request flow, each of them
        // gets the news as the newest message in their channel: their old message about it is
        // deleted and a fresh one, mentioning them, is posted with only the buttons valid now. The
        // owner's own Cancel click edits in place instead (ownerRepost false). The admin card is
        // edited in place. Returns whether the owner's message was handled (else: notice fallback).
        private async Task<bool> RefreshMessagesAsync(Request request, MediaLookupResult item = null, bool ownerRepost = true, string note = null, int? skipUserId = null, string notice = null, IReadOnlyCollection<int> toldAlready = null)
        {
            var instance = _backends.Find(request.BackendId ?? 0);
            item ??= await TryLookup(instance, request);
            var handled = false;

            if (request.OwnerUserId != skipUserId && ulong.TryParse(request.MessageChannelId, out var channel) && ulong.TryParse(request.MessageId, out var message))
            {
                try
                {
                    var reply = WithRemoval(RequestCards.Status(request, item, ownerRepost ? Mention(request.OwnerUserId) : null, note, null), request);

                    if (ownerRepost)
                    {
                        request.MessageId = (await Repost(channel, message, reply)).ToString();
                        _requests.Update(request);
                        handled = true;
                    }
                    else
                    {
                        handled = await _gateway.EditMessageAsync(channel, message, reply);
                    }
                }
                catch (Exception ex)
                {
                    _logger.Debug(ex, "Request {0}: its message could not be updated", request.Id);
                }
            }
            else if (request.OwnerUserId == skipUserId)
            {
                handled = true;
            }

            var followers = _subscribers.ForRequest(request.Id).Where(f => f.UserId != skipUserId).ToList();
            var told = followers.Where(f => toldAlready?.Contains(f.UserId) == true).ToList();
            await RefreshFollowers(request, item, note, followers.Except(told), notice);
            await EditFollowersAsync(request, item, note, told);
            await UpdateCardsAsync(request, item);
            _events.PublishEvent(new AdminQueueChangedEvent());

            if (ulong.TryParse(request.AdminMessageId, out var card) && ulong.TryParse(_guildSetup.GetConfig()?.AdminChannelId, out var adminChannel))
            {
                try
                {
                    var decidedBy = DecidedBy(request);
                    await _gateway.EditMessageAsync(adminChannel, card, new InteractionReply { Content = DiscordText.DecidedCard(request, OwnerName(request), decidedBy), KeepEmbeds = true });
                }
                catch (Exception ex)
                {
                    _logger.Debug(ex, "Request {0}: its approval card could not be edited", request.Id);
                }
            }

            return handled;
        }

        private async Task RefreshFollowers(Request request, MediaLookupResult item, string note, IEnumerable<RequestSubscriber> followers, string notice)
        {
            foreach (var follower in followers)
            {
                if (await TryStartMessageAsync(request, item, follower, note))
                {
                    continue;
                }

                if (ulong.TryParse(follower.MessageChannelId, out var channel) && ulong.TryParse(follower.MessageId, out var message))
                {
                    try
                    {
                        follower.MessageId = (await Repost(channel, message, FollowerReply(request, item, note, follower))).ToString();
                        _subscribers.Update(follower);
                        continue;
                    }
                    catch (Exception ex)
                    {
                        _logger.Debug(ex, "Request {0}: follower {1}'s message could not be reposted", request.Id, follower.UserId);
                    }
                }

                if (notice != null)
                {
                    await SendToMemberAsync(follower.UserId, $"{Mention(follower.UserId)} {notice}".Trim(), request);
                }
            }
        }

        private InteractionReply FollowerReply(Request request, MediaLookupResult item, string note, RequestSubscriber follower) =>
            RequestCards.Status(request, item, Mention(follower.UserId), note, OwnerNameFor(request, follower));

        // Followers who hear the news another way: the message they have about the title shows it where it is, with no ping.
        private async Task EditFollowersAsync(Request request, MediaLookupResult item, string note, IEnumerable<RequestSubscriber> followers)
        {
            foreach (var follower in followers)
            {
                if (!ulong.TryParse(follower.MessageChannelId, out var channel) || !ulong.TryParse(follower.MessageId, out var message))
                {
                    continue;
                }

                try
                {
                    await _gateway.EditMessageAsync(channel, message, FollowerReply(request, item, note, follower));
                }
                catch (Exception ex)
                {
                    _logger.Debug(ex, "Request {0}: follower {1}'s message could not be edited", request.Id, follower.UserId);
                }
            }
        }

        // Someone who followed from the feed has no message about the title yet: the first news starts it.
        private async Task<bool> TryStartMessageAsync(Request request, MediaLookupResult item, RequestSubscriber follower, string note)
        {
            if (!follower.FromFeed || follower.MessageId != null || _users.Find(follower.UserId) is not { Status: UserStatus.Active } user || !ulong.TryParse(user.PrivateChannelId, out var channel))
            {
                return false;
            }

            try
            {
                follower.MessageId = (await _gateway.SendMessageAsync(channel, RequestCards.Status(request, item, Mention(follower.UserId), note, null))).ToString();
                follower.MessageChannelId = channel.ToString();
                _subscribers.Update(follower);
                return true;
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Request {0}: follower {1}'s message could not be posted", request.Id, follower.UserId);
                return false;
            }
        }

        // The title's card in the members' feed, and the admins' while the request is in trouble.
        private async Task UpdateCardsAsync(Request request, MediaLookupResult item)
        {
            await _feed.UpdateAsync(request, item);
            await _adminCards.UpdateTroubleAsync(request);
        }

        private Task<ulong> Repost(ulong channel, ulong old, InteractionReply reply) => _gateway.RepostAsync(channel, old, reply, _logger);

        private string Mention(int userId)
        {
            var discordId = _identities.GetForUser(userId).FirstOrDefault(i => i.Provider == UserIdentity.DiscordProvider)?.ExternalId;
            return discordId == null ? null : $"<@{discordId}>";
        }

        // The request's messages show the outcome; a separate notice only to whoever has no message
        // to show it (requests from before messages were stored, or a message that is gone).
        private async Task RefreshOrNotify(Request request, MediaLookupResult item, string notice, string note = null, int? skipUserId = null)
        {
            if (!await RefreshMessagesAsync(request, item, ownerRepost: true, note, skipUserId, notice))
            {
                await SendToMemberAsync(request.OwnerUserId, notice, request);
            }
        }

        public async Task TellFollowersAsync(int backendId, int itemId, int askedBy, string news)
        {
            foreach (var userId in _requests.ReadyOn(backendId, itemId).SelectMany(FeedFollowers).Select(f => f.UserId).Where(id => id != askedBy).Distinct())
            {
                await NotifyAsync(userId, news);
            }
        }

        public Task NotifyAsync(int userId, string message) => SendToMemberAsync(userId, $"{Mention(userId)} {message}".Trim());

        // Only ever in their own channel: a notice for someone without one goes nowhere else.
        // About: the request it's the news of, when it is.
        private async Task SendToMemberAsync(int userId, string message, Request about = null)
        {
            var user = _users.Find(userId);

            if (user?.Status != UserStatus.Active || !ulong.TryParse(user.PrivateChannelId, out var channel))
            {
                return;
            }

            try
            {
                await _gateway.SendMessageAsync(channel, new InteractionReply { Content = message, About = about == null ? null : $"request:{about.Id}" });
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Could not notify user {0}", userId);
            }
        }

        private async Task<MediaLookupResult> TryLookup(BackendInstance instance, Request request)
        {
            if (instance == null || !request.ExternalId.HasValue)
            {
                return null;
            }

            try
            {
                var item = await Lookup(instance, request.ContentType, request.ExternalId.Value);

                if (item != null)
                {
                    await _metadata.EnrichAsync(request.ContentType, new[] { item });
                }

                return item;
            }
            catch (BackendException)
            {
                return null;
            }
        }

        private Task<MediaLookupResult> Lookup(BackendInstance instance, ContentType type, int externalId)
        {
            return type switch
            {
                ContentType.Movie => _radarr.LookupTmdbAsync(instance.Config, externalId),
                ContentType.Music => LookupArtistAsync(instance, externalId),
                _ => _sonarr.LookupTvdbAsync(instance.Config, externalId)
            };
        }

        // An artist by Requestarr's number for it; null for a number never given.
        private async Task<MediaLookupResult> LookupArtistAsync(BackendInstance instance, int artistKey)
        {
            var musicBrainzId = _musicKeys.ForeignIdOf(artistKey);
            var artist = musicBrainzId == null ? null : await _lidarr.LookupArtistAsync(instance.Config, musicBrainzId);

            if (artist != null)
            {
                artist.ArtistKey = artistKey;
            }

            return artist;
        }

        private (BackendInstance Instance, string Error) Resolve(RequestCaller caller, ContentType type)
        {
            // A type with no instance that has ever connected isn't shown to users, so it can't be requested.
            if (!caller.AsAdmin && !_backends.EverConnected(type))
            {
                return (null, DiscordText.TypeNotAvailable(type));
            }

            // Where a request goes follows what is asked for (DetailAsync routes anime), never who asks.
            var instance = _backends.Default(type);

            return instance == null ? (null, DiscordText.NoBackend(type)) : (instance, null);
        }

        private UserMediaAccess AccessFor(RequestarrUser user, ContentType type)
        {
            return _access.GetForUser(user.Id).FirstOrDefault(a => a.ContentType == type) ??
                   new UserMediaAccess { UserId = user.Id, ContentType = type, State = _backends.DefaultAccess(type) };
        }
    }

    public static class MediaLookupExtensions
    {
        public static int? ExternalId(this MediaLookupResult result, ContentType type) => type switch
        {
            ContentType.Tv => result.TvdbId,
            ContentType.Music => result.ArtistKey,
            _ => result.TmdbId
        };
    }
}
