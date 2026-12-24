using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Library;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Subtitles
{
    // What the card shows: the title, a show's episodes with files, the server's defaults and the picked language by name.
    // Message: why there's nothing to show instead.
    public record SubtitleView(string Message)
    {
        public LibraryKey Key { get; init; }
        public MediaLookupResult Item { get; init; }
        public IReadOnlyList<EpisodeInfo> Episodes { get; init; } = Array.Empty<EpisodeInfo>();
        public SubtitleDefaults Defaults { get; init; }
        public string DefaultLanguageName { get; init; }

        // The language that would be asked for: the one picked, or the default.
        public string LanguageName { get; init; }

        public bool IsShow => Key.Type == ContentType.Tv;
        public string Title => IsShow ? Item.Title : Titles.WithYear(Item.Title, Item.Year);
    }

    public interface ISubtitleService
    {
        // The title as the card shows it, with the language picked so far (its code; null for the default).
        Task<SubtitleView> ViewAsync(LibraryKey key, string language);

        // The language someone typed, or null when there's no such one or it could be several. A SubtitleException when the
        // list can't be read.
        Task<IReadOnlyList<SubtitleLanguage>> FindLanguagesAsync(string typed);

        // Asks for what's picked and says so at once; what came of it goes to the member's channel.
        Task<string> AskAsync(RequestarrUser user, Actor actor, LibraryKey key, SubtitlePick pick);
    }

    public class SubtitleService : ISubtitleService
    {
        public const string AskAction = "title.subtitles";

        // The admins hear about the same problem at most this often, however many members run into it.
        private static readonly TimeSpan SameProblemEvery = TimeSpan.FromHours(1);

        private readonly ISubtitleConnection _connection;
        private readonly IBackendService _backends;
        private readonly IEpisodeFlagService _files;
        private readonly IRequestService _requests;
        private readonly IMediaServerRefresh _mediaServers;
        private readonly IGuildSetupService _guildSetup;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IAuditService _audit;
        private readonly Logger _logger;

        // One ask at a time for a title, so what one search finds is never read as another's.
        private readonly ConcurrentDictionary<LibraryKey, SemaphoreSlim> _gates = new();
        private readonly ConcurrentDictionary<string, DateTime> _told = new();

        public SubtitleService(ISubtitleConnection connection,
                               IBackendService backends,
                               IEpisodeFlagService files,
                               IRequestService requests,
                               IMediaServerRefresh mediaServers,
                               IGuildSetupService guildSetup,
                               IDiscordGuildGateway gateway,
                               IAuditService audit,
                               Logger logger)
        {
            _connection = connection;
            _backends = backends;
            _files = files;
            _requests = requests;
            _mediaServers = mediaServers;
            _guildSetup = guildSetup;
            _gateway = gateway;
            _audit = audit;
            _logger = logger;
        }

        // The search outlasts the button press. Tests run it in line.
        public Func<Func<Task>, Task> Background { get; set; } = work => Task.Run(work);

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        public async Task<SubtitleView> ViewAsync(LibraryKey key, string language)
        {
            if (_connection.App() is not { } app)
            {
                return new SubtitleView(SubtitleText.TurnedOff);
            }

            if (_backends.Find(key.BackendId) is not { } instance)
            {
                return new SubtitleView(SubtitleText.TitleNotFound);
            }

            try
            {
                if (await _backends.ApiFor(instance).GetItemAsync(instance.Config, key.ItemId) is not { } item)
                {
                    return new SubtitleView(SubtitleText.TitleNotFound);
                }

                var episodes = key.Type == ContentType.Tv ? await _files.EpisodesWithFilesAsync(key.BackendId, key.ItemId) : Array.Empty<EpisodeInfo>();

                if (key.Type == ContentType.Tv ? episodes.Count == 0 : !item.HasFile)
                {
                    return new SubtitleView(SubtitleText.NothingDownloaded);
                }

                var defaultName = await NameOfAsync(app, app.Defaults.Language);

                return new SubtitleView((string)null)
                {
                    Key = key,
                    Item = item,
                    Episodes = episodes,
                    Defaults = app.Defaults,
                    DefaultLanguageName = defaultName,
                    LanguageName = language == null ? defaultName : await NameOfAsync(app, language)
                };
            }
            catch (BackendException ex)
            {
                _logger.Warn(ex, "Reading a title on {0} for subtitles failed", instance.Name);
                return new SubtitleView(Upgrades.UpgradeText.AppUnavailable(instance.Name));
            }
        }

        public async Task<IReadOnlyList<SubtitleLanguage>> FindLanguagesAsync(string typed)
        {
            if (SubtitleLanguages.Common.FirstOrDefault(l => string.Equals(l.Name, typed?.Trim(), StringComparison.OrdinalIgnoreCase)) is { } common)
            {
                return new[] { common };
            }

            var app = _connection.App() ?? throw new SubtitleException(SubtitleText.TurnedOff);

            try
            {
                return SubtitleLanguages.Matches(await app.LanguagesAsync(), typed);
            }
            catch (SubtitleException ex)
            {
                await TellAdminsAsync(ex.Message);
                throw;
            }
        }

        public async Task<string> AskAsync(RequestarrUser user, Actor actor, LibraryKey key, SubtitlePick pick)
        {
            var view = await ViewAsync(key, pick.Language);

            if (view.Message != null)
            {
                return view.Message;
            }

            // The files may have changed since the card was made.
            var episodes = view.Episodes.Where(e => e.SeasonNumber == pick.Season && (pick.Episode == null || e.EpisodeNumber == pick.Episode)).Select(e => e.Id).ToList();

            if (view.IsShow && episodes.Count == 0)
            {
                return SubtitleText.NothingDownloaded;
            }

            var type = pick.Type ?? view.Defaults.Type;
            var what = WhatOf(view, pick);
            var order = new SubtitleOrder(
                key.Type,
                key.ItemId,
                view.IsShow ? view.Item.TvdbId?.ToString() : view.Item.ImdbId,
                view.Item.Title,
                episodes,
                pick.Language ?? view.Defaults.Language,
                SubtitleTypes.KindsOf(type));

            _audit.Record(actor, AskAction, "title", $"{key.BackendId}:{key.ItemId}", $"{what}: {view.LanguageName}, {SubtitleTypes.NameOf(type)}");
            _ = Background(() => FetchAsync(user.Id, view, order, what));

            return SubtitleText.Looking(view.LanguageName, what);
        }

        private static string WhatOf(SubtitleView view, SubtitlePick pick)
        {
            if (!view.IsShow)
            {
                return view.Title;
            }

            return pick.Episode is { } episode
                ? SubtitleText.Episode(view.Title, pick.Season ?? 0, episode)
                : SubtitleText.Season(view.Title, pick.Season ?? 0);
        }

        private async Task FetchAsync(int userId, SubtitleView view, SubtitleOrder order, string what)
        {
            var gate = _gates.GetOrAdd(view.Key, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync();

            try
            {
                var app = _connection.App() ?? throw new SubtitleException(SubtitleText.TurnedOff);
                var outcome = await app.FetchAsync(order);

                var anyFound = outcome.Results.Any(r => r.Found > 0);

                if (anyFound)
                {
                    _mediaServers.Refresh(TitleOf(view));
                }

                await _requests.NotifyAsync(userId, anyFound || outcome.Problem == null ? SubtitleText.Done(view.LanguageName, what, outcome.Results) : SubtitleText.CouldNotLook(what));

                if (outcome.Problem != null)
                {
                    await TellAdminsAsync(outcome.Problem);
                }
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Getting subtitles for {0} failed", what);
                await _requests.NotifyAsync(userId, SubtitleText.CouldNotLook(what));
                await TellAdminsAsync(ex is SubtitleException ? ex.Message : SubtitleText.Unexpected(_connection.App()?.Definition.Name ?? "the subtitle app"));
            }
            finally
            {
                gate.Release();
            }
        }

        private static MediaServerTitle TitleOf(SubtitleView view) => new(
            view.Key.Type,
            view.Item.Title,
            view.Item.Year,
            new (string Site, string Id)[] { ("tvdb", view.Item.TvdbId?.ToString()), ("tmdb", view.Item.TmdbId?.ToString()), ("imdb", view.Item.ImdbId) }
                .Where(known => !string.IsNullOrEmpty(known.Id)).Select(known => $"{known.Site}://{known.Id}").ToList());

        // A language not among the common ones is asked of the app; its code does when that fails.
        private async Task<string> NameOfAsync(ISubtitleApp app, string code)
        {
            if (SubtitleLanguages.Common.FirstOrDefault(l => l.Code == code) is { } common)
            {
                return common.Name;
            }

            try
            {
                return (await app.LanguagesAsync()).FirstOrDefault(l => l.Code == code)?.Name ?? code;
            }
            catch (SubtitleException ex)
            {
                _logger.Debug(ex, "Reading the subtitle languages failed");
                return code;
            }
        }

        private async Task TellAdminsAsync(string problem)
        {
            var now = Clock();

            if (_told.TryGetValue(problem, out var last) && now - last < SameProblemEvery)
            {
                return;
            }

            if (!ulong.TryParse(_guildSetup.GetConfig()?.AdminChannelId, out var channel))
            {
                return;
            }

            try
            {
                await _gateway.SendMessageAsync(channel, new InteractionReply { Content = SubtitleText.AdminNotice(problem) });
                _told[problem] = now;
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Could not tell the admins about a subtitle problem");
            }
        }
    }
}
