using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Discord;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NLog;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Anime;
using Requestarr.Core.Audit;
using Requestarr.Core.Availability;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Handlers;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Library;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Metadata;
using Requestarr.Core.Provisioning;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Upgrades;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.Upgrades
{
    // By hand only, never in a promotion's checks: /replace and /upgrade with real downloads. How to run it is in
    // docs/development.md, Real downloads on dev. The real dev bot in the dev Discord server, the test member, and the
    // dev stack's own test Radarr and Sonarr, linked to real indexers and the test SABnzbd by "real-apps start". Those
    // links are for searches by hand, and Requestarr's are the apps' own searches, so each test turns that on for its links
    // and off again when it ends. The titles are old enough to be free to download in the US (public domain). What's
    // logged never names a release, an indexer or a server: the repository and its replies are public.
    [TestFixture]
    [ManualTest]
    public class LiveRealDownloadsFixture : DbTest
    {
        private const int ReplacedMovie = 4808; // Charade
        private const int UpgradedMovie = 10331; // Night of the Living Dead
        private const int Show = 73378; // Bonanza
        private const int Season = 2;
        private const int ReplacedEpisode = 4;
        private const int UpgradedEpisode = 5;

        private const string SdProfile = "SD";
        private const string LowProfile = "HD-720p";
        private const string HighProfile = "HD-1080p";

        // What "real-apps start" calls everything it adds (docker/real-apps.py).
        private const string LinkName = "Real test: ";

        private const int RecentMessages = 20;
        private const double Gigabyte = 1_000_000_000;

        private static readonly int[] Movies = { ReplacedMovie, UpgradedMovie };

        // A search asks several indexers, and a movie takes a while to download.
        private static readonly TimeSpan SearchTime = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan DownloadTime = TimeSpan.FromMinutes(45);
        private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(15);

        private DiscordClientHost _host;
        private IDiscordGuildGateway _gateway;
        private InteractionDispatcher _dispatcher;
        private LiveLeftovers _leftovers;
        private HashSet<string> _read;
        private IGuildUser _member;
        private RequestCaller _caller;
        private ulong _guild;
        private ulong _owner;
        private ulong _channel;
        private ulong _adminChannel;
        private ulong _adminFeedChannel;
        private ulong _feedChannel;

        private BackendInstance Radarr => Mocker.Resolve<IBackendService>().Default(ContentType.Movie);

        private BackendInstance Sonarr => Mocker.Resolve<IBackendService>().Default(ContentType.Tv);

        [SetUp]
        public async Task StartBot()
        {
            if (new[] { LiveDev.Token, LiveDev.RadarrKey, LiveDev.SonarrKey }.Any(string.IsNullOrWhiteSpace))
            {
                Assert.Ignore("DEV_DISCORD_BOT_TOKEN / RADARR_TEST_API_KEY / SONARR_TEST_API_KEY not set");
            }

            UseRealHttp();
            var settings = new DiscordSettingsStore();
            settings.Set(LiveDev.Settings());
            UseStores(settings);
            UseTestApps();
            UseBot(settings);
            await RemoveTitlesAsync();
            await SearchesOnAsync(true);

            await _host.StartAsync(settings.Current);
            await _host.WaitUntilReadyAsync(LiveDev.ReadyTimeout);
            await AddTestMemberAsync(settings.Current.GuildId);
        }

        [TearDown]
        public async Task CleanUp()
        {
            if (_host == null)
            {
                return;
            }

            await SearchesOnAsync(false);
            await RemoveTitlesAsync();

            if (_leftovers != null)
            {
                var (removed, left) = await _leftovers.RemoveAsync();
                Log($"[cleanup] posts removed: {removed}; left: {left}");
            }

            await _host.StopAsync();
            _host = null;
        }

        // How many releases the indexers have of each title, by quality: run first when a title stops working.
        [Test]
        public async Task the_titles_have_releases_at_both_qualities()
        {
            foreach (var tmdbId in Movies)
            {
                await LogReleasesAsync(Radarr, $"movieId={await AddMovieAsync(tmdbId)}");
            }

            var episodes = await AddEpisodesAsync(LowProfile, ReplacedEpisode, UpgradedEpisode);

            foreach (var episode in episodes)
            {
                await LogReleasesAsync(Sonarr, $"episodeId={episode.Id}");
            }
        }

        [Test]
        public async Task a_replaced_movie_comes_back_as_a_different_release()
        {
            var request = await RequestMovieAsync(ReplacedMovie);
            var before = await DownloadedAsync("movie replace", Radarr, request.ExternalItemId.Value);

            await ReplaceAsync("movie replace", Radarr, request.ExternalItemId.Value, ("What's wrong", "picture"));
            await ReadBackReplacedAsync("movie replace", Radarr, request.ExternalItemId.Value, before);
        }

        [Test]
        public async Task a_replaced_episode_comes_back_as_a_different_release()
        {
            var episode = (await AddEpisodesAsync(SdProfile, ReplacedEpisode)).Single();
            await Mocker.Resolve<ISonarrApi>().SearchEpisodesAsync(Sonarr.Config, new[] { episode.Id });
            var before = await DownloadedAsync("episode replace", Sonarr, episode.SeriesId);

            await ReplaceAsync("episode replace", Sonarr, episode.SeriesId, ("Season", Season.ToString()), ("Episode", ReplacedEpisode.ToString()), ("What's wrong", "audio"));
            await ReadBackReplacedAsync("episode replace", Sonarr, episode.SeriesId, before);
        }

        // Automatic into 1080p; then nothing above it is allowed, so it's at its best.
        [Test]
        public async Task a_movie_goes_from_720p_to_1080p_and_is_then_at_its_best()
        {
            var movie = (await RequestMovieAsync(UpgradedMovie)).ExternalItemId.Value;
            var before = await DownloadedAsync("movie upgrade", Radarr, movie);

            var reply = await UpgradeAsync("movie upgrade", Radarr, movie);
            reply.Should().Contain("It'll swap in when it's found.");
            await ReadBackUpgradedAsync("movie upgrade", Radarr, movie, before);

            Allow(Radarr, UpgradeTiers.Uhd, UpgradeMode.Disabled, within: true);
            var clock = Stopwatch.StartNew();
            var best = await UpgradeCardAsync(Radarr, movie);
            Log($"[best] nothing above 1080p allowed, /upgrade -> \"{best.Content}\" in {clock.Elapsed.TotalSeconds:0.0} s");
            best.Content.Should().EndWith("is already the best quality this server keeps.");
        }

        [Test]
        public async Task an_episode_goes_from_720p_to_1080p_once_an_admin_approves()
        {
            Allow(Sonarr, UpgradeTiers.Hd1080, UpgradeMode.NeedsApproval, within: true);
            var episode = (await AddEpisodesAsync(LowProfile, UpgradedEpisode)).Single();
            await Mocker.Resolve<ISonarrApi>().SearchEpisodesAsync(Sonarr.Config, new[] { episode.Id });
            var before = await DownloadedAsync("episode upgrade", Sonarr, episode.SeriesId);

            var reply = await UpgradeAsync("episode upgrade", Sonarr, episode.SeriesId);
            reply.Should().Be("Going to 1080p needs an admin's OK. Asked. You'll hear back here.");
            (await ProfileAsync(Sonarr, episode.SeriesId)).Should().Be(LowProfile, "nothing moves before an admin says yes");

            await ApproveAsync();
            await ReadBackUpgradedAsync("episode upgrade", Sonarr, episode.SeriesId, before);
        }

        // The show was never released in 4K: it stays as it was, and the member and the admins hear so once the connection's
        // days are up (the check's clock is moved past them).
        [Test]
        public async Task an_upgrade_nothing_turns_up_for_ends_and_says_so()
        {
            Allow(Sonarr, UpgradeTiers.Uhd, UpgradeMode.Automatic, within: true);
            var episode = (await AddEpisodesAsync(HighProfile, UpgradedEpisode)).Single();
            await Mocker.Resolve<ISonarrApi>().SearchEpisodesAsync(Sonarr.Config, new[] { episode.Id });
            var before = await DownloadedAsync("nothing better", Sonarr, episode.SeriesId);

            await UpgradeAsync("nothing better", Sonarr, episode.SeriesId, UpgradeTiers.Display(UpgradeTiers.Uhd));
            await WaitAsync("the searches to end", async () => (await CallAsync(Sonarr, "command")).All(c => !((string)c["name"]).EndsWith("Search") || (string)c["status"] is not ("queued" or "started")), SearchTime);
            (await CallAsync(Sonarr, "queue"))["records"].Should().BeEmpty("nothing is good enough");

            await CheckUpgradesAsync(UpgradeTiers.DefaultGiveUpDays);
            var after = (await FilesAsync(Sonarr, episode.SeriesId)).Single();
            var profile = await ProfileAsync(Sonarr, episode.SeriesId);
            Log($"[nothing better] {UpgradeTiers.DefaultGiveUpDays} days on: still the same file {after.Id == before.Id}, on \"{profile}\"; Requestarr's profiles left: {await RequestarrProfilesAsync(Sonarr)}");
            await LogMessagesAsync("nothing better");
            after.Id.Should().Be(before.Id);
            profile.Should().Be(HighProfile);
            (await RequestarrProfilesAsync(Sonarr)).Should().Be(0);
        }

        // The title's file once the app has downloaded and imported it. The app writes what it knows about the import when
        // it's done with it, a while after the file is there: then the download has left its queue.
        private async Task<LibraryFile> DownloadedAsync(string part, BackendInstance instance, int itemId)
        {
            var clock = Stopwatch.StartNew();
            await WaitAsync("the first copy", async () => (await FilesAsync(instance, itemId)).Count > 0 && !(await CallAsync(instance, "queue"))["records"].Any(), DownloadTime);
            await Mocker.Resolve<AvailabilityService>().CheckAllAsync();
            var file = (await FilesAsync(instance, itemId)).Single();
            Log($"[{part}] a real copy is in after {clock.Elapsed.TotalMinutes:0.0} min: {file.Quality["name"]}, {await SizeAsync(instance, file)}");

            return file;
        }

        private async Task ReplaceAsync(string part, BackendInstance instance, int itemId, params (string Menu, string Value)[] picks)
        {
            var card = (await SendAsync(Mine(FakeInteraction.SlashCommand(ReplaceRoutes.Command).WithOption(LibraryTitleOption.Name, $"{instance.Id}:{itemId}")))).LastReply;

            foreach (var (menu, value) in picks)
            {
                var select = Menus(card).Single(m => m.Placeholder == menu);
                card = (await SendAsync(Mine(FakeInteraction.SelectMenu(select.CustomId, value)))).LastReply;
            }

            await SendAsync(Mine(FakeInteraction.Button(card.Buttons[0].CustomId)));
            Log($"[{part}] /replace sent");
        }

        // The first release is blocked in the app, and what came in instead is another release; each step was told.
        private async Task ReadBackReplacedAsync(string part, BackendInstance instance, int itemId, LibraryFile before)
        {
            var flags = Mocker.Resolve<IEpisodeFlagRepository>();
            var states = new List<FlagState> { flags.All().Single().State };
            await LogMessagesAsync(part);

            async Task<bool> ToldTheEndAsync()
            {
                await Mocker.Resolve<IEpisodeFlagService>().CheckAsync();
                var state = flags.All().Single().State;

                if (state != states[^1])
                {
                    states.Add(state);
                    await LogMessagesAsync(part);
                }

                return state is FlagState.Replaced or FlagState.NotFound or FlagState.SearchFailed;
            }

            await WaitAsync("the replacement", ToldTheEndAsync, DownloadTime);
            var flag = flags.All().Single();
            var after = (await FilesAsync(instance, itemId)).SingleOrDefault();
            var blocked = (await CallAsync(instance, "blocklist?pageSize=50"))["records"].Select(r => (string)r["sourceTitle"]).ToList();
            Log($"[{part}] {string.Join(", then ", states)}; blocked in the app: {blocked.Contains(flag.BlockedRelease)}; now {after?.Quality["name"]}, {(after == null ? "no file" : await SizeAsync(instance, after))}; a different release: {after != null && after.Release != before.Release}");
            flag.State.Should().Be(FlagState.Replaced);
            flag.Block.Should().Be(BlockOutcome.Blocked);
            blocked.Should().Contain(flag.BlockedRelease);
            after.Id.Should().NotBe(before.Id);
            (after.Release == before.Release).Should().BeFalse("a different release takes its place");
        }

        private async Task<InteractionReply> UpgradeCardAsync(BackendInstance instance, int itemId) =>
            (await SendAsync(Mine(FakeInteraction.SlashCommand(UpgradeRoutes.Command).WithOption(LibraryTitleOption.Name, $"{instance.Id}:{itemId}")))).LastReply;

        // /upgrade with a resolution picked: the answer.
        private async Task<string> UpgradeAsync(string part, BackendInstance instance, int itemId, string resolution = UpgradeTiers.Hd1080)
        {
            var card = await UpgradeCardAsync(instance, itemId);
            Log($"[{part}] /upgrade -> {Describe(card)}");
            var wanted = card.SelectMenu.Options.Single(o => o.Label.StartsWith(resolution));

            return await PressAsync(part, (await SendAsync(Mine(FakeInteraction.SelectMenu(card.SelectMenu.CustomId, wanted.Value)))).LastReply);
        }

        private async Task<string> PressAsync(string part, InteractionReply card)
        {
            var reply = (await SendAsync(Mine(FakeInteraction.Button(card.Buttons[0].CustomId)))).LastReply.Content;
            Log($"[{part}] {Describe(card)}; Upgrade -> \"{reply}\"");

            return reply;
        }

        private async Task ApproveAsync()
        {
            await LogMessagesAsync("approval");
            var ask = Mocker.Resolve<IUpgradeAskRepository>().All().Single();
            var approved = await SendAsync(AsOwner(FakeInteraction.Button($"{UpgradeRoutes.Approve}:{ask.Id}")));
            Log($"[approval] Approve -> \"{approved.LastReply.Content}\"");
            await LogMessagesAsync("approval");
        }

        // A real 1080p copy took the old one's place, and the title is back on a profile of the owner's.
        private async Task ReadBackUpgradedAsync(string part, BackendInstance instance, int itemId, LibraryFile before)
        {
            var temporary = await ProfileAsync(instance, itemId);
            var clock = Stopwatch.StartNew();

            async Task<bool> EndedAsync()
            {
                await CheckUpgradesAsync();
                return !Mocker.Resolve<ITitleUpgradeRepository>().Running().Any();
            }

            await WaitAsync("the better copy", EndedAsync, DownloadTime);
            var after = (await FilesAsync(instance, itemId)).Single();
            var profile = await ProfileAsync(instance, itemId);
            Log($"[{part}] on \"{temporary}\" meanwhile; after {clock.Elapsed.TotalMinutes:0.0} min: {before.Quality["name"]} -> {after.Quality["name"]}, {await SizeAsync(instance, after)}; now on \"{profile}\"; Requestarr's profiles left: {await RequestarrProfilesAsync(instance)}");
            await LogMessagesAsync(part);
            RequestarrProfiles.IsTemporary(temporary).Should().BeTrue();
            ((int)before.Quality["resolution"]).Should().BeLessThan(1080);
            ((int)after.Quality["resolution"]).Should().Be(1080);
            after.Id.Should().NotBe(before.Id);
            RequestarrProfiles.IsRequestarrs(profile).Should().BeFalse();
            (await RequestarrProfilesAsync(instance)).Should().Be(0);
        }

        private async Task CheckUpgradesAsync(int days = 0)
        {
            var upgrades = (TitleUpgradeService)Mocker.Resolve<ITitleUpgradeService>();
            upgrades.Clock = () => DateTime.UtcNow.AddDays(days);
            await upgrades.CheckAsync();
            upgrades.Clock = () => DateTime.UtcNow;
        }

        private async Task<Request> RequestMovieAsync(int tmdbId)
        {
            var result = await Mocker.Resolve<IRequestService>().RequestAsync(_caller, ContentType.Movie, tmdbId);
            Log($"[request] {result.Request?.Title} -> {result.Request?.Status}");
            result.Request.Status.Should().Be(RequestStatus.Approved);

            return Mocker.Resolve<IRequestRepository>().Get(result.Request.Id);
        }

        // In the test Radarr without a search.
        private async Task<int> AddMovieAsync(int tmdbId)
        {
            var movie = (JObject)await CallAsync(Radarr, $"movie/lookup/tmdb?tmdbId={tmdbId}");
            movie["qualityProfileId"] = (await ProfilesAsync(Radarr)).Single(p => p.Name == LowProfile).Id;
            movie["rootFolderPath"] = Radarr.Config.RootFolder;
            movie["addOptions"] = new JObject { ["searchForMovie"] = false };

            return (int)(await CallAsync(Radarr, "movie", HttpMethod.Post, movie))["id"];
        }

        // The show in the test Sonarr with only these episodes monitored, not searched for yet. Requestarr's own way of
        // adding one (ISonarrApi.AddSeriesAsync) searches the whole season, and every episode found is a download.
        private async Task<List<(int Id, int SeriesId)>> AddEpisodesAsync(string profileName, params int[] numbers)
        {
            var show = (JObject)(await CallAsync(Sonarr, $"series/lookup?term=tvdb:{Show}")).Single();
            show["qualityProfileId"] = (await ProfilesAsync(Sonarr)).Single(p => p.Name == profileName).Id;
            show["rootFolderPath"] = Sonarr.Config.RootFolder;
            show["addOptions"] = new JObject { ["searchForMissingEpisodes"] = false };

            foreach (var season in show["seasons"])
            {
                season["monitored"] = (int)season["seasonNumber"] == Season;
            }

            var series = (int)(await CallAsync(Sonarr, "series", HttpMethod.Post, show))["id"];
            var episodes = new List<EpisodeInfo>();
            await WaitAsync("the show's episodes", async () => (episodes = await Mocker.Resolve<ISonarrApi>().GetEpisodesAsync(Sonarr.Config, series)).Any(e => e.SeasonNumber == Season), SearchTime);
            var wanted = episodes.Where(e => e.SeasonNumber == Season && numbers.Contains(e.EpisodeNumber)).ToList();
            await MonitorAsync(episodes.Except(wanted), false);
            await MonitorAsync(wanted, true);
            (await CallAsync(Sonarr, $"episode?seriesId={series}")).Count(e => (bool)e["monitored"]).Should().Be(numbers.Length, "nothing else is searched for");

            return wanted.Select(e => (e.Id, series)).ToList();
        }

        private Task MonitorAsync(IEnumerable<EpisodeInfo> episodes, bool monitored) =>
            CallAsync(Sonarr, "episode/monitor", HttpMethod.Put, new JObject { ["episodeIds"] = new JArray(episodes.Select(e => e.Id)), ["monitored"] = monitored });

        private async Task LogReleasesAsync(BackendInstance instance, string item)
        {
            var releases = await CallAsync(instance, $"release?{item}");

            foreach (var quality in releases.GroupBy(r => (string)r["quality"]["quality"]["name"]).OrderBy(g => g.Key))
            {
                var sizes = quality.Select(r => (long)r["size"] / Gigabyte).ToList();
                Log($"[releases] {instance.Name} {item}: {quality.Count()} at {quality.Key}, {sizes.Min():0.0} to {sizes.Max():0.0} GB");
            }

            releases.Should().NotBeEmpty();
        }

        // The connection's Upgrades row for one tier, kept in this run's database only.
        private void Allow(BackendInstance instance, string tier, UpgradeMode moveUp, bool within)
        {
            instance.Config.Upgrades = UpgradeTiers.For(instance.Implementation).Select(t => t == tier ? new UpgradeRule { Tier = t, MoveUp = moveUp, Within = within } : UpgradeTiers.Default(t)).ToList();
            Mocker.Resolve<IBackendRepository>().Update(instance);
        }

        private Task<List<LibraryFile>> FilesAsync(BackendInstance instance, int itemId) =>
            Mocker.Resolve<IBackendService>().ApiFor(instance).GetFilesAsync(instance.Config, itemId);

        private async Task<string> SizeAsync(BackendInstance instance, LibraryFile file) =>
            $"{(long)(await CallAsync(instance, $"{(instance.Id == Radarr.Id ? "moviefile" : "episodefile")}/{file.Id}"))["size"] / Gigabyte:0.0} GB";

        private async Task<string> ProfileAsync(BackendInstance instance, int itemId)
        {
            var item = await Mocker.Resolve<IBackendService>().ApiFor(instance).GetItemAsync(instance.Config, itemId);
            return (await ProfilesAsync(instance)).Single(p => p.Id == item.QualityProfileId).Name;
        }

        private async Task<int> RequestarrProfilesAsync(BackendInstance instance) => (await ProfilesAsync(instance)).Count(p => RequestarrProfiles.IsRequestarrs(p.Name));

        private async Task<List<(int Id, string Name)>> ProfilesAsync(BackendInstance instance) =>
            (await CallAsync(instance, "qualityprofile")).Select(p => ((int)p["id"], (string)p["name"])).ToList();

        // The indexers "real-apps start" linked, used by the apps' own searches or not. One whose interactive search is off
        // is left out: it has had its share.
        private async Task SearchesOnAsync(bool on)
        {
            foreach (var instance in new[] { Radarr, Sonarr })
            {
                var linked = (await CallAsync(instance, "indexer")).Where(i => ((string)i["name"]).StartsWith(LinkName) && (bool)i["enableInteractiveSearch"]).ToList();
                linked.Should().NotBeEmpty("run real-apps start first");

                foreach (var indexer in linked)
                {
                    indexer["enableAutomaticSearch"] = on;
                    await CallAsync(instance, $"indexer/{(int)indexer["id"]}?forceSave=true", HttpMethod.Put, indexer);
                }
            }
        }

        // The titles, their files and downloads, what was blocked, and the profiles made.
        private async Task RemoveTitlesAsync()
        {
            foreach (var instance in new[] { Radarr, Sonarr })
            {
                await RemoveAllAsync(instance, "queue?pageSize=100&includeUnknownMovieItems=true&includeUnknownSeriesItems=true", id => $"queue/{id}?removeFromClient=true&blocklist=false&skipRedownload=true");
                var api = Mocker.Resolve<IBackendService>().ApiFor(instance);

                foreach (var title in (await api.GetLibraryAsync(instance.Config)).Where(t => Movies.Contains(t.TmdbId ?? 0) || t.TvdbId == Show))
                {
                    await api.DeleteItemAsync(instance.Config, title.Id);
                    Log($"[cleanup] {title.Title} and its files removed from {instance.Name}");
                }

                await RemoveAllAsync(instance, "blocklist?pageSize=100", id => $"blocklist/{id}");

                foreach (var (id, _) in (await ProfilesAsync(instance)).Where(p => RequestarrProfiles.IsRequestarrs(p.Name)))
                {
                    await CallAsync(instance, $"qualityprofile/{id}", HttpMethod.Delete);
                }
            }
        }

        private async Task RemoveAllAsync(BackendInstance instance, string list, Func<int, string> remove)
        {
            foreach (var record in (await CallAsync(instance, list))["records"])
            {
                await CallAsync(instance, remove((int)record["id"]), HttpMethod.Delete);
            }
        }

        private async Task<JToken> CallAsync(BackendInstance instance, string resource, HttpMethod method = null, JToken body = null)
        {
            var request = new HttpRequestBuilder($"{instance.Config.Url}/api/v3/{resource}").SetHeader("X-Api-Key", instance.Config.ApiKey).Build();
            request.Method = method ?? HttpMethod.Get;
            request.RequestTimeout = SearchTime;

            if (body != null)
            {
                request.Headers.ContentType = "application/json";
                request.SetContent(body.ToString(Newtonsoft.Json.Formatting.None));
            }

            var content = (await Mocker.Resolve<IHttpClient>().ExecuteAsync(request)).Content;

            return string.IsNullOrWhiteSpace(content) ? null : JToken.Parse(content);
        }

        private static async Task WaitAsync(string what, Func<Task<bool>> done, TimeSpan atMost)
        {
            var clock = Stopwatch.StartNew();

            while (!await done())
            {
                clock.Elapsed.Should().BeLessThan(atMost, $"{what} should be there by then");
                await Task.Delay(CheckEvery);
            }
        }

        // What the member's channel, the admins' two and the feed say that they didn't the last time, oldest first, without
        // a release's name.
        private async Task LogMessagesAsync(string part)
        {
            foreach (var (name, text) in await UnreadAsync())
            {
                Log($"[{part}] {name}: \"{WithoutReleases(text)}\"");
            }
        }

        private async Task<List<(string Channel, string Text)>> UnreadAsync()
        {
            var unread = new List<(string Channel, string Text)>();

            foreach (var (name, id) in new[] { ("member", _channel), ("admins", _adminChannel), ("admins' feed", _adminFeedChannel), ("feed", _feedChannel) })
            {
                var channel = (IMessageChannel)await _host.Client.Rest.GetChannelAsync(id);

                foreach (var message in (await channel.GetMessagesAsync(RecentMessages).FlattenAsync()).OrderBy(m => m.Id))
                {
                    var text = string.Join(" | ", new[] { message.Content }.Concat(message.Embeds.Select(e => e.Description)).Where(t => !string.IsNullOrWhiteSpace(t))).Replace("\n", " | ");

                    if (_read.Add($"{message.Id}: {text}"))
                    {
                        unread.Add((name, text));
                    }
                }
            }

            return unread;
        }

        private string WithoutReleases(string text) =>
            Mocker.Resolve<IEpisodeFlagRepository>().All().Select(f => f.BlockedRelease).Where(r => !string.IsNullOrEmpty(r)).Aggregate(text, (t, release) => t.Replace(release, "(the release)"));

        private static IEnumerable<InteractionSelectMenu> Menus(InteractionReply card) =>
            new[] { card.SelectMenu }.Concat(card.MoreMenus ?? new List<InteractionSelectMenu>()).Where(m => m != null);

        // A card as the member reads it: its text, then each menu's choices with the picked one starred.
        private static string Describe(InteractionReply card) =>
            $"\"{card.Content.Replace("\n", " | ")}\" " + string.Join(" | ", Menus(card).Select(m => $"{m.Placeholder}: {string.Join(", ", m.Options.Select(o => o.Default ? $"*{o.Label}*" : o.Label))}"));

        private FakeInteraction Mine(FakeInteraction interaction) => interaction.By(_member.Id, _member.Username).InGuild(_guild).InChannel(_channel);

        private FakeInteraction AsOwner(FakeInteraction interaction) => interaction.By(_owner, "owner").InGuild(_guild).InChannel(_adminChannel);

        private async Task<RecordingResponder> SendAsync(FakeInteraction interaction)
        {
            var built = interaction.Build();
            var responder = new RecordingResponder(null, built.ChannelId, built.MessageId, false);
            await _dispatcher.DispatchAsync(built, responder);

            return responder;
        }

        // The only test account. Everyone else in the server is left alone.
        private async Task AddTestMemberAsync(ulong guildId)
        {
            var config = Mocker.Resolve<IGuildSetupService>().GetConfig();
            _guild = guildId;
            _owner = _host.Client.GetGuild(guildId).OwnerId;
            _adminChannel = ulong.Parse(config.AdminChannelId);
            _adminFeedChannel = ulong.Parse(config.AdminFeedChannelId);
            _feedChannel = ulong.Parse(config.MemberFeedChannelId);
            _member = LiveTestMembers.Pick(await (await _host.Client.Rest.GetGuildAsync(guildId)).GetUsersAsync().FlattenAsync())[0];
            await SendAsync(AsOwner(FakeInteraction.Button($"{AdminRoutes.Add}:{_member.Id}")));

            var user = Mocker.Resolve<IUserManagementService>().FindByDiscordId(_member.Id);
            _channel = ulong.Parse(user.PrivateChannelId);
            _caller = new RequestCaller(user, false, Actor.Discord(_member.Id, _member.Username, user.Id), _member.Username);
            _leftovers = new LiveLeftovers(_gateway);
            await _leftovers.NoteAsync(_channel, _adminChannel, _adminFeedChannel, _feedChannel);
            _read = new HashSet<string>();
            await UnreadAsync();
        }

        private void UseTestApps()
        {
            Mocker.SetConstant<IRadarrApi>(Mocker.Resolve<RadarrApi>());
            Mocker.SetConstant<ISonarrApi>(Mocker.Resolve<SonarrApi>());
            Mocker.SetConstant<IBackendService>(Mocker.Resolve<BackendService>());
            Mocker.Resolve<IBackendService>().SyncFromProvisioning(new BackendsProvisioning
            {
                Radarr = new List<BackendInstanceProvisioning> { new() { Name = "Radarr (test)", Url = LiveDev.RadarrUrl, ApiKey = LiveDev.RadarrKey, DefaultAccess = "auto", QualityProfile = LowProfile, RootFolder = "/data/movies", Default = true } },
                Sonarr = new List<BackendInstanceProvisioning> { new() { Name = "Sonarr (test)", Url = LiveDev.SonarrUrl, ApiKey = LiveDev.SonarrKey, DefaultAccess = "auto", QualityProfile = LowProfile, RootFolder = "/data/tv", SeriesType = "standard", Default = true } }
            });
            Mocker.Resolve<IBackendService>().CheckAllAsync().GetAwaiter().GetResult();
        }

        private void UseStores(DiscordSettingsStore settings)
        {
            Mocker.SetConstant<IDiscordSettingsStore>(settings);
            Mocker.SetConstant<IRequestarrUserRepository>(Mocker.Resolve<RequestarrUserRepository>());
            Mocker.SetConstant<IUserIdentityRepository>(Mocker.Resolve<UserIdentityRepository>());
            Mocker.SetConstant<IUserMediaAccessRepository>(Mocker.Resolve<UserMediaAccessRepository>());
            Mocker.SetConstant<IMediaServerAccountRepository>(Mocker.Resolve<MediaServerAccountRepository>());
            Mocker.SetConstant<IMediaServerAccessRequestRepository>(Mocker.Resolve<MediaServerAccessRequestRepository>());
            Mocker.SetConstant<IAuditRepository>(Mocker.Resolve<AuditRepository>());
            Mocker.SetConstant<IDiscordGuildConfigRepository>(Mocker.Resolve<DiscordGuildConfigRepository>());
            Mocker.SetConstant<IAuditService>(Mocker.Resolve<AuditService>());
            Mocker.SetConstant<IBackendRepository>(Mocker.Resolve<BackendRepository>());
            Mocker.SetConstant<IRequestRepository>(Mocker.Resolve<RequestRepository>());
            Mocker.SetConstant<IRequestSubscriberRepository>(Mocker.Resolve<RequestSubscriberRepository>());
            Mocker.SetConstant<IEpisodeFlagRepository>(Mocker.Resolve<EpisodeFlagRepository>());
            Mocker.SetConstant<IUpgradeAskRepository>(Mocker.Resolve<UpgradeAskRepository>());
            Mocker.SetConstant<ITitleUpgradeRepository>(Mocker.Resolve<TitleUpgradeRepository>());
            Mocker.SetConstant<IUpgradeProfileRepository>(Mocker.Resolve<UpgradeProfileRepository>());
            Mocker.SetConstant<ILanguageSwitchRepository>(Mocker.Resolve<LanguageSwitchRepository>());
            Mocker.SetConstant<Requestarr.Core.Music.IQualitySwitchRepository>(Mocker.Resolve<Requestarr.Core.Music.QualitySwitchRepository>());
            Mocker.SetConstant<Requestarr.Core.TitleSettings.ITitleSettingRepository>(Mocker.Resolve<Requestarr.Core.TitleSettings.TitleSettingRepository>());
            Mocker.SetConstant<IOutageRepository>(Mocker.Resolve<OutageRepository>());
            Mocker.SetConstant<Requestarr.Core.Removals.IRemovalProposalRepository>(Mocker.Resolve<Requestarr.Core.Removals.RemovalProposalRepository>());
            Mocker.SetConstant<Requestarr.Core.Removals.IRemovalFlagRepository>(Mocker.Resolve<Requestarr.Core.Removals.RemovalFlagRepository>());
            Mocker.SetConstant<Requestarr.Core.Removals.IRemovalPromptRepository>(Mocker.Resolve<Requestarr.Core.Removals.RemovalPromptRepository>());
            Mocker.SetConstant<Requestarr.Core.Access.IAccessRequestRepository>(Mocker.Resolve<Requestarr.Core.Access.AccessRequestRepository>());
            Mocker.SetConstant<Requestarr.Core.Access.IWelcomeGuardRepository>(Mocker.Resolve<Requestarr.Core.Access.WelcomeGuardRepository>());
            Mocker.SetConstant<ITmdbSettingsStore>(new TmdbSettingsStore());
            Mocker.SetConstant<IMetadataService>(Mocker.Resolve<MetadataService>());
            Mocker.SetConstant<IMediaServerConnections>(new FakeMediaServers());
            Mocker.SetConstant<IAvailabilitySettingsStore>(new AvailabilitySettingsStore());
        }

        private void UseBot(DiscordSettingsStore settings)
        {
            IGuildSetupService guildSetup = null;
            IUserManagementService users = null;
            IPanelService panels = null;
            Requestarr.Core.Admin.IAdminCards adminCards = null;
            _host = new DiscordClientHost(settings,
                new Lazy<IInteractionDispatcher>(() => null),
                new Lazy<IGuildSetupService>(() => guildSetup),
                new Lazy<IUserManagementService>(() => users),
                new Lazy<IPanelService>(() => panels),
                new Lazy<Requestarr.Core.Admin.IAdminCards>(() => adminCards),
                new Lazy<Requestarr.Core.Access.IAccessRequestService>(() => null),
                new Lazy<Requestarr.Core.Settings.IDiscordServerChoice>(() => null),
                new Lazy<IDiscordAdmins>(() => null),
                new Lazy<IOptionalCommandCheck>(() => null),
                Mocker.Resolve<IEventAggregator>(),
                LogManager.GetLogger("LiveDiscord"));
            _gateway = new DiscordNetGateway(_host, settings);
            Mocker.SetConstant<IDiscordClientHost>(_host);
            Mocker.SetConstant(_gateway);
            Mocker.SetConstant(guildSetup = Mocker.Resolve<GuildSetupService>());
            Mocker.SetConstant<IRequestFeed>(Mocker.Resolve<RequestFeed>());
            Mocker.SetConstant(adminCards = Mocker.Resolve<Requestarr.Core.Admin.AdminCards>());
            Mocker.SetConstant<ICallerResolver>(Mocker.Resolve<CallerResolver>());
            Mocker.SetConstant<Requestarr.Core.Admin.IAdminQueue>(new Requestarr.Core.Admin.AdminQueue(new Requestarr.Core.Admin.IAdminQueueSource[] { Mocker.Resolve<Requestarr.Core.Admin.PendingRequestsSource>() }));
            Mocker.SetConstant<IConnectionMonitor>(Mocker.Resolve<ConnectionMonitor>());
            Mocker.SetConstant(panels = Mocker.Resolve<PanelService>());
            Mocker.SetConstant(users = Mocker.Resolve<UserManagementService>());
            Mocker.SetConstant<IAnimeService>(Mocker.Resolve<AnimeService>());
            Mocker.UseRequestService();
            Mocker.SetConstant<IEnumerable<IReplaceTarget>>(new IReplaceTarget[] { Mocker.Resolve<EpisodeReplaceTarget>(), Mocker.Resolve<MovieReplaceTarget>() });
            Mocker.SetConstant<IEpisodeFlagService>(Mocker.Resolve<EpisodeFlagService>());
            Mocker.SetConstant<ISavedLibraryRepository>(Mocker.Resolve<SavedLibraryRepository>());
            Mocker.SetConstant<ILibraryTitles>(Mocker.Resolve<LibraryTitles>());
            Mocker.SetConstant<ILibraryPicker>(Mocker.Resolve<LibraryPicker>());
            Mocker.SetConstant<ITitleUpgradeService>(Mocker.Resolve<TitleUpgradeService>());
            Mocker.SetConstant<IUpgradeService>(Mocker.Resolve<UpgradeService>());

            var handlers = new IInteractionHandler[] { Mocker.Resolve<AdminConsoleHandler>(), Mocker.Resolve<ReplaceHandler>(), Mocker.Resolve<UpgradeHandler>() };
            _dispatcher = new InteractionDispatcher(handlers, LogManager.GetLogger("LiveDiscord"));
        }

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
