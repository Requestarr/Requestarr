using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using Requestarr.Core.Anime;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Metadata;
using Requestarr.Core.Provisioning;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.Requests
{
    // Live: requests through the real dispatcher and handlers into the dev stack's TEST
    // Sonarr and Radarr only (localhost ports from docker/compose.yaml), then reads back what
    // those instances stored. Titles are left there for the owner to inspect.
    //   set -a; . docker/secrets.env; set +a
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveBackendFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LiveBackendFixture : DiscordScenario
    {
        private const int Matrix = 603;
        private const int Severance = 371980;
        private const int OnePiece = 81797;
        private const string OnlyOnePieceTag = "requestarr-only-81797";

        private static string RadarrUrl => LiveDev.RadarrUrl;
        private static string SonarrUrl => LiveDev.SonarrUrl;
        private static string RadarrKey => LiveDev.RadarrKey;
        private static string SonarrKey => LiveDev.SonarrKey;

        protected override void UseBackends()
        {
            if (string.IsNullOrWhiteSpace(RadarrKey) || string.IsNullOrWhiteSpace(SonarrKey))
            {
                Assert.Ignore("RADARR_TEST_API_KEY / SONARR_TEST_API_KEY not set");
            }

            UseRealHttp();
            Mocker.SetConstant<IRadarrApi>(Mocker.Resolve<RadarrApi>());
            Mocker.SetConstant<ISonarrApi>(Mocker.Resolve<SonarrApi>());
            Mocker.SetConstant<IBackendService>(Mocker.Resolve<BackendService>());
            Mocker.Resolve<IBackendService>().SyncFromProvisioning(new BackendsProvisioning
            {
                Radarr = new List<BackendInstanceProvisioning>
                {
                    new() { Name = "Radarr (test)", Url = RadarrUrl, ApiKey = RadarrKey, DefaultAccess = "approval", QualityProfile = "HD-1080p", RootFolder = "/data/movies", Default = true }
                },
                Sonarr = new List<BackendInstanceProvisioning>
                {
                    new() { Name = "Sonarr (test)", Url = SonarrUrl, ApiKey = SonarrKey, DefaultAccess = "approval", QualityProfile = "HD-1080p", RootFolder = "/data/tv", SeriesType = "standard", Default = true }
                }
            });
        }

        // The real The Movie Database client when TMDB_API_KEY is set; otherwise no cast.
        protected override void UseMetadata()
        {
            var key = Environment.GetEnvironmentVariable("TMDB_API_KEY");
            TmdbKey = new TmdbSettingsStore();
            TmdbKey.Set(key);
            Mocker.SetConstant<ITmdbSettingsStore>(TmdbKey);
            Mocker.SetConstant<ITmdbClient>(new TmdbClient(TmdbKey, Moq.Mock.Of<NzbDrone.Core.Messaging.Events.IEventAggregator>(), NLog.LogManager.GetLogger("LiveTmdb")));
        }

        // Both season paths through the real handlers into the test Sonarr, then per-season
        // monitoring and the new-seasons setting read back from Sonarr itself.
        [Test]
        public async Task tv_requests_via_both_season_paths_read_back_from_sonarr()
        {
            Log($"[tmdb] key configured: {TmdbKey.Enabled}");
            await AddUser(Alice);
            await Harness.SendAsync(AdminCommand("user access", Alice).WithOption("type", "tv").WithOption("level", "auto"));

            var results = await Harness.SendAsync(Search(Alice, "tv", "dark matter"));
            Log($"[results] {results.LastReply.Content.Replace("\n", " | ")}");

            foreach (var option in results.LastReply.SelectMenu.Options.Take(5))
            {
                Log($"[results]   {option.Label}  —  {option.Description}");
            }

            var newer = int.Parse(results.LastReply.SelectMenu.Options.First(o => o.Label == "Dark Matter (2024)").Value);
            var older = int.Parse(results.LastReply.SelectMenu.Options.First(o => o.Label == "Dark Matter (2015)").Value);

            // Path 1: All seasons.
            var card = await Harness.SendAsync(FakeInteraction.SelectMenu(results.LastReply.SelectMenu.CustomId, newer.ToString()).By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)));
            LogCard("card", card.LastReply);

            var allFinal = await Click($"{RequestRoutes.TvAll}:{newer}");
            Log($"[all] final (no confirmation step): {allFinal.LastReply.Content.Replace("\n", " | ")}");

            // Path 2: Choose seasons, season 2 only.
            var choose = await Click($"{RequestRoutes.TvChoose}:{older}");
            Log($"[choose] menu: {string.Join(", ", choose.LastReply.SelectMenu.Options.Select(o => $"{o.Label}={o.Value}"))}");
            var picked = await Harness.SendAsync(FakeInteraction.SelectMenu($"{RequestRoutes.TvPick}:{older}", "s2").By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)));
            Log($"[choose] confirm: {picked.LastReply.Content.Replace("\n", " | ")}");
            var chooseFinal = await Click(picked.LastReply.Buttons.First().CustomId);
            Log($"[choose] final: {chooseFinal.LastReply.Content.Replace("\n", " | ")}");

            var http = Mocker.Resolve<IHttpClient>();
            var series = (await Get(http, SonarrUrl, SonarrKey, "series")).Children<JObject>().ToList();
            var allSeries = series.Single(s => (int)s["tvdbId"] == newer);
            var chosenSeries = series.Single(s => (int)s["tvdbId"] == older);

            foreach (var (label, s) in new[] { ("all", allSeries), ("choose", chosenSeries) })
            {
                Log($"[sonarr] {label}: {s["title"]} ({s["year"]}) monitored={s["monitored"]} monitorNewItems={s["monitorNewItems"]}");
                Log($"[sonarr] {label}: seasons {string.Join(", ", s["seasons"].Select(x => $"S{x["seasonNumber"]}={((bool)x["monitored"] ? "monitored" : "unmonitored")}"))}");
            }

            ((string)allSeries["monitorNewItems"]).Should().Be("all");
            allSeries["seasons"].Where(x => (int)x["seasonNumber"] > 0).Should().OnlyContain(x => (bool)x["monitored"]);
            allSeries["seasons"].Where(x => (int)x["seasonNumber"] == 0).Should().OnlyContain(x => !(bool)x["monitored"]);

            ((string)chosenSeries["monitorNewItems"]).Should().Be("none");
            chosenSeries["seasons"].Single(x => (int)x["seasonNumber"] == 2)["monitored"].Value<bool>().Should().BeTrue();
            chosenSeries["seasons"].Where(x => (int)x["seasonNumber"] != 2).Should().OnlyContain(x => !(bool)x["monitored"]);

            // A movie card from the real Radarr, for the record.
            var movie = await Harness.SendAsync(Search(Alice, "movie", "tmdb:438631"));
            LogCard("movie card", movie.LastReply);
        }

        // Choose seasons on a long show and on a 1,000-plus-episode anime: seasons 1, 2 and the last
        // one, picked across pages where there are several, then read back from the test Sonarr.
        [TestCase("the simpsons", "The Simpsons (1989)")]
        [TestCase("one piece", "One Piece (1999)")]
        public async Task long_show_seasons_1_2_and_last_read_back_from_sonarr(string term, string label)
        {
            await AddUser(Alice);
            await Harness.SendAsync(AdminCommand("user access", Alice).WithOption("type", "tv").WithOption("level", "auto"));

            var results = (await Harness.SendAsync(Search(Alice, "tv", term))).LastReply;
            var tvdbId = int.Parse(results.SelectMenu.Options.First(o => o.Label == label).Value);
            await RemoveFromSonarr(Mocker.Resolve<IHttpClient>(), tvdbId);
            var card = (await Harness.SendAsync(Search(Alice, "tv", $"tvdb:{tvdbId}"))).LastReply.Embeds.Single();
            Log($"[card] {card.Title}: {string.Join(" · ", card.Fields.Where(f => f.Key is "Genres" or "Seasons" or "Episodes").Select(f => $"{f.Key} {f.Value}"))}");

            // Anime goes straight to the seasons too: it gets the default language, with nothing to pick.
            var step = (await Click($"{RequestRoutes.TvChoose}:{tvdbId}")).LastReply;

            Log($"[pages] page 1: {step.SelectMenu.Options.Count} options ({step.SelectMenu.Options.First().Label} … {step.SelectMenu.Options.Last().Label}); buttons {string.Join(" ", step.Buttons.Select(b => $"[{b.Label}]"))}");
            step = (await Pick(step.SelectMenu.CustomId, "s1", "s2")).LastReply;

            var page = 1;
            while (step.Buttons.FirstOrDefault(b => b.Label.EndsWith("▶")) is { } next)
            {
                step = (await Click(next.CustomId)).LastReply;
                page++;
                Log($"[pages] page {page}: {step.SelectMenu.Options.First().Label} … {step.SelectMenu.Options.Last().Label}");
            }

            // Discord sends every ticked option on the page, including the ones already ticked.
            var last = step.SelectMenu.Options.Last().Value;
            var ticked = step.SelectMenu.Options.Where(o => o.Default).Select(o => o.Value).Append(last).Distinct().ToArray();
            step = (await Pick(step.SelectMenu.CustomId, ticked)).LastReply;
            Log($"[pages] {step.Content.Split('\n').Last()}");

            var confirm = (await Click(step.Buttons.Single(b => b.Label == DiscordText.ContinueLabel).CustomId)).LastReply;
            Log($"[confirm] {confirm.Content.Replace("\n", " | ")}");
            var final = (await Click(confirm.Buttons.First().CustomId)).LastReply;
            Log($"[final] {final.Content.Replace("\n", " | ")}");

            var series = (await Get(Mocker.Resolve<IHttpClient>(), SonarrUrl, SonarrKey, "series")).Children<JObject>().Single(s => (int)s["tvdbId"] == tvdbId);
            var monitored = series["seasons"].Where(x => (bool)x["monitored"]).Select(x => (int)x["seasonNumber"]).ToList();
            Log($"[sonarr] {series["title"]}: {series["seasons"].Count()} seasons in Sonarr; monitored {string.Join(", ", monitored.Select(n => $"S{n}"))}; monitorNewItems={series["monitorNewItems"]}");

            monitored.Should().Equal(1, 2, int.Parse(last.Substring(1)));
            ((string)series["monitorNewItems"]).Should().Be("none");
        }

        // Anime: the tags and release profiles Requestarr creates (twice, to show it's idempotent). Then, with Sub as the
        // default, Alice's request adds One Piece as Sub; Bob asks to switch it to Dub, which changes nothing until an
        // admin approves; right after, with the show just added, the tag Sonarr holds is read back as Dub.
        [Test]
        public async Task anime_tags_profiles_and_an_approved_switch_ask_read_back_from_sonarr()
        {
            var tags = await AnimeTagsAsync();
            var profiles = (await Get(Http, SonarrUrl, SonarrKey, "releaseprofile")).Children<JObject>().ToList();

            foreach (var profile in profiles)
            {
                Log($"[sonarr] release profile \"{profile["name"]}\" enabled={profile["enabled"]} tags=[{string.Join(", ", profile["tags"].Select(t => tags[(int)t]))}]");
                Log($"[sonarr]   must contain: {string.Join(", ", profile["required"].Select(t => (string)t))}");
                Log($"[sonarr]   must not contain: {string.Join(", ", profile["ignored"].Select(t => (string)t))}");
            }

            tags.Values.Count(t => t == AnimeDefaults.DubTag).Should().Be(1);
            tags.Values.Count(t => t == AnimeDefaults.SubTag).Should().Be(1);
            profiles.Count(p => (string)p["name"] == AnimeDefaults.DubProfile).Should().Be(1);
            profiles.Count(p => (string)p["name"] == AnimeDefaults.SubProfile).Should().Be(1);

            await RequestOnePieceAsync(AnimeDefaults.SubKey);
            (await LanguageTagsAsync()).Should().Equal(AnimeDefaults.SubTag);

            var asked = await AskToSwitchAsync(Bob, "d");
            Log($"[ask] bob: {asked}");
            var ask = Mocker.Resolve<ILanguageSwitchRepository>().Pending().Single();
            (await LanguageTagsAsync()).Should().Equal(new[] { AnimeDefaults.SubTag }, "nothing switches before an admin approves");

            var approved = await Harness.SendAsync(FakeInteraction.Button($"{RequestRoutes.ApproveLanguage}:{ask.Id}").By(FakeDiscordGuild.Owner, "owner").InGuild(FakeDiscordGuild.Guild).InChannel(AdminChannel));
            Log($"[approve] admin: {approved.LastReply.Content}");
            var after = await LanguageTagsAsync();
            Log($"[approve] sonarr tags after approval: [{string.Join(", ", after)}]; alice: {LastMessage(Alice)?.Replace("\n", " | ")}");

            after.Should().Equal(AnimeDefaults.DubTag);
            LastMessage(Alice).Should().Contain("An admin set", "everyone on the show is told");
            OnePieceRequest().Language.Should().Be(AnimeLanguage.Dub);
            LogAnimeAudit();
        }

        // A new anime request gets the instance's default language, with nothing to pick, read back from Sonarr.
        [Test]
        public async Task a_new_anime_request_uses_the_default_language_read_back_from_sonarr()
        {
            await AnimeTagsAsync();
            var card = (await Harness.SendAsync(Search(Alice, "tv", $"tvdb:{OnePiece}"))).LastReply;
            Log($"[default] card: {card.Content.Replace("\n", " | ")}; buttons {string.Join(" ", card.Buttons.Select(b => $"[{b.Label}]"))}");

            var final = await RequestOnePieceAsync(AnimeDefaults.DubKey);
            var series = await LanguageTagsAsync();
            Log($"[default] final: {final.Replace("\n", " | ")}");
            Log($"[default] sonarr tags: [{string.Join(", ", series)}]; request language {OnePieceRequest().Language}");

            card.Buttons.Select(b => b.Label).Should().NotContain(new[] { DiscordText.Label(AnimeLanguage.Dub), DiscordText.Label(AnimeLanguage.Sub) });
            series.Should().Equal(AnimeDefaults.DubTag);
            OnePieceRequest().Language.Should().Be(AnimeLanguage.Dub);
        }

        // An ask the admin denies changes nothing: Sonarr's tag and the request stay, and whoever asked is told.
        [Test]
        public async Task a_denied_switch_ask_changes_nothing_in_sonarr()
        {
            await AnimeTagsAsync();
            await RequestOnePieceAsync(AnimeDefaults.DubKey);
            Log($"[deny] bob asks: {await AskToSwitchAsync(Bob, "s")}");
            var ask = Mocker.Resolve<ILanguageSwitchRepository>().Pending().Single();

            var denied = await Harness.SendAsync(FakeInteraction.Button($"{RequestRoutes.DenyLanguage}:{ask.Id}").By(FakeDiscordGuild.Owner, "owner").InGuild(FakeDiscordGuild.Guild).InChannel(AdminChannel));
            var series = await LanguageTagsAsync();
            Log($"[deny] admin: {denied.LastReply.Content}");
            Log($"[deny] sonarr tags: [{string.Join(", ", series)}]; request language {OnePieceRequest().Language}; bob: {LastMessage(Bob)}");

            series.Should().Equal(AnimeDefaults.DubTag);
            OnePieceRequest().Language.Should().Be(AnimeLanguage.Dub);
            LastMessage(Bob).Should().Contain("stays as it is");
        }

        // An admin switches the show from its card, with no ask, read back from Sonarr.
        [Test]
        public async Task an_admins_own_switch_read_back_from_sonarr()
        {
            await AnimeTagsAsync();
            await RequestOnePieceAsync(AnimeDefaults.DubKey);
            var request = OnePieceRequest();
            var admins = ulong.Parse(Config.AdminChannelId);

            var switched = await Harness.SendAsync(FakeInteraction.Button($"{RequestRoutes.SwitchLanguage}:{request.Id}:s").By(FakeDiscordGuild.Owner, "owner").InGuild(FakeDiscordGuild.Guild).InChannel(admins));
            var series = await LanguageTagsAsync();
            Log($"[switch] admin: {switched.LastReply.Content}");
            Log($"[switch] sonarr tags: [{string.Join(", ", series)}]; request language {OnePieceRequest().Language}; alice: {LastMessage(Alice)?.Replace("\n", " | ")}");

            series.Should().Equal(AnimeDefaults.SubTag);
            LastMessage(Alice).Should().Contain("An admin set", "everyone on the show is told");
            OnePieceRequest().Language.Should().Be(AnimeLanguage.Sub);
            LogAnimeAudit();
        }

        // An admin's Dub or Sub for the show, chosen on its page in the web app, overrides the default, read back from
        // Sonarr; following the default again switches it back and forgets the choice.
        [Test]
        public async Task the_title_pages_language_choice_read_back_from_sonarr()
        {
            await AnimeTagsAsync();
            await RequestOnePieceAsync(AnimeDefaults.DubKey);
            var switches = Mocker.Resolve<ILanguageSwitchService>();
            var choices = Mocker.Resolve<Requestarr.Core.TitleSettings.ITitleSettingRepository>();
            var admin = Requestarr.Core.Audit.Actor.Web("owner");

            await SonarrIdleAsync();
            Log($"[choice] before: request language {OnePieceRequest().Language}");
            var chose = await switches.ChooseAsync(OnePieceRequest().Id, AnimeLanguage.Sub, admin, "owner");
            Log($"[choice] sub: {chose.Message}");
            (await LanguageTagsAsync()).Should().Equal(AnimeDefaults.SubTag);
            OnePieceRequest().Language.Should().Be(AnimeLanguage.Sub);
            choices.For(ContentType.Tv, OnePiece).Language.Should().Be(AnimeLanguage.Sub);

            var followed = await switches.ChooseAsync(OnePieceRequest().Id, null, admin, "owner");
            Log($"[choice] follow the default: {followed.Message}");
            (await LanguageTagsAsync()).Should().Equal(AnimeDefaults.DubTag);
            OnePieceRequest().Language.Should().Be(AnimeLanguage.Dub);
            choices.For(ContentType.Tv, OnePiece).Language.Should().BeNull();
            LogAnimeAudit();
        }

        private IHttpClient Http => Mocker.Resolve<IHttpClient>();

        // Sonarr refreshes a show it just added and saves it again, which would undo a tag set meanwhile: wait for that
        // (at most a minute).
        private async Task SonarrIdleAsync()
        {
            for (var tries = 0; tries < 60; tries++)
            {
                var running = (await Get(Http, SonarrUrl, SonarrKey, "command")).Children<JObject>().Count(c => (string)c["status"] is "queued" or "started");

                if (running == 0)
                {
                    return;
                }

                await Task.Delay(1000);
            }
        }

        // Requestarr's tags and release profiles set up on the test Sonarr, One Piece gone from it, and Alice and Bob
        // members whose shows are sent at once. The test Sonarr's tags by ID.
        private async Task<Dictionary<int, string>> AnimeTagsAsync()
        {
            var anime = Mocker.Resolve<IAnimeService>();
            var instance = Mocker.Resolve<IBackendService>().Default(ContentType.Tv);
            await anime.EnsureAsync(instance);
            await anime.EnsureAsync(instance);
            await RemoveFromSonarr(Http, OnePiece);

            await AddUser(Alice);
            await AddUser(Bob);
            await Harness.SendAsync(AdminCommand("user access", Alice).WithOption("type", "tv").WithOption("level", "auto"));
            await Harness.SendAsync(AdminCommand("user access", Bob).WithOption("type", "tv").WithOption("level", "auto"));

            var tags = await TagLabelsAsync();
            Log($"[sonarr] tags: {string.Join(", ", tags.Select(t => $"{t.Value}={t.Key}"))}");

            return tags;
        }

        // Alice requests One Piece (All seasons) with the test Sonarr's default language set first; the final status.
        private async Task<string> RequestOnePieceAsync(string defaultLanguage)
        {
            var instance = Mocker.Resolve<IBackendService>().Default(ContentType.Tv);
            instance.Config.AnimeLanguage = defaultLanguage;
            Mocker.Resolve<IBackendRepository>().Update(instance);

            await Harness.SendAsync(Search(Alice, "tv", $"tvdb:{OnePiece}"));
            return (await Click($"{RequestRoutes.TvAll}:{OnePiece}")).LastReply.Content;
        }

        // A member opens One Piece's card and asks to switch its language; what they're told privately.
        private async Task<string> AskToSwitchAsync(ulong member, string language)
        {
            await Harness.SendAsync(Search(member, "tv", $"tvdb:{OnePiece}"));
            var run = await Harness.SendAsync(FakeInteraction.Button($"{RequestRoutes.TvLanguage}:{OnePiece}:{language}").By(member).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(member)));
            return run.LastReply.Content;
        }

        // One Piece's language tags as the test Sonarr holds them now, by label. It has another tag that a switch of
        // language must leave there: the one that keeps out releases of the other show called One Piece.
        private async Task<List<string>> LanguageTagsAsync()
        {
            var labels = await TagLabelsAsync();
            var series = await Series(Http, OnePiece);
            var tags = series["tags"].Select(t => labels[(int)t]).ToList();
            Log($"[sonarr] {series["title"]} type={series["seriesType"]} tags=[{string.Join(", ", tags)}]");
            tags.Should().Contain(OnlyOnePieceTag);

            return tags.Where(t => t != OnlyOnePieceTag).ToList();
        }

        private async Task<Dictionary<int, string>> TagLabelsAsync() =>
            (await Get(Http, SonarrUrl, SonarrKey, "tag")).Children<JObject>().ToDictionary(t => (int)t["id"], t => (string)t["label"]);

        private Request OnePieceRequest() => Mocker.Resolve<IRequestRepository>().All().Single(r => r.TvdbId == OnePiece);

        private void LogAnimeAudit()
        {
            foreach (var entry in Mocker.Resolve<Requestarr.Core.Audit.IAuditRepository>().All().Where(a => a.Action.StartsWith("anime")))
            {
                Log($"[audit] {entry.Action} {entry.TargetType} {entry.TargetId}: {entry.Detail}");
            }
        }

        private async Task<JObject> Series(IHttpClient http, int tvdbId) =>
            (await Get(http, SonarrUrl, SonarrKey, "series")).Children<JObject>().Single(s => (int)s["tvdbId"] == tvdbId);

        private Task<InteractionRun> Pick(string customId, params string[] values) =>
            Harness.SendAsync(FakeInteraction.SelectMenu(customId, values).By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)));

        private Task<InteractionRun> Click(string customId) =>
            Harness.SendAsync(FakeInteraction.Button(customId).By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)));

        private static void LogCard(string label, InteractionReply reply)
        {
            var embed = reply.Embeds.Single();
            Log($"[{label}] {reply.Content.Replace("\n", " | ")}");
            Log($"[{label}] title=\"{embed.Title}\" link={embed.Url ?? "none"} poster={(embed.ImageUrl != null ? "large image" : "none")} colour=#{embed.Color:X6} footer={embed.Footer ?? "none"}");
            Log($"[{label}] overview: {DiscordLimits.Truncate(embed.Description, 90)}");

            foreach (var field in embed.Fields)
            {
                Log($"[{label}]   {field.Key}: {field.Value.Replace("\n", " / ")}");
            }

            Log($"[{label}] buttons: {string.Join(" ", reply.Buttons.Select(b => $"[{b.Label}]"))}");
        }

        [Test]
        public async Task request_movie_and_tv_into_test_instances_and_read_back()
        {
            var backends = Mocker.Resolve<IBackendService>();
            await backends.CheckAllAsync();

            foreach (var result in backends.LastResults)
            {
                Log($"[check] {result.Name}: {(result.Ok ? "ok" : result.Error)}");
            }

            backends.LastResults.Should().OnlyContain(r => r.Ok);

            await AddUser(Alice);
            await Harness.SendAsync(AdminCommand("user access", Alice).WithOption("type", "movie").WithOption("level", "auto"));
            await Harness.SendAsync(AdminCommand("user access", Alice).WithOption("type", "tv").WithOption("level", "approval"));

            // Movie: search through Radarr's own lookup, then request (auto-approve).
            var search = await Harness.SendAsync(Search(Alice, "movie", "The Matrix"));
            Log($"[movie] search: {search.LastReply.Content}");

            foreach (var option in search.LastReply.SelectMenu?.Options.Take(3) ?? Enumerable.Empty<Core.Discord.Interactions.InteractionSelectOption>())
            {
                Log($"[movie]   option: {option.Label} (tmdb {option.Value})");
            }

            var movieRun = await Harness.SendAsync(FakeInteraction.Button($"{RequestRoutes.Make}:movie:{Matrix}").By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)));
            Log($"[movie] request: {movieRun.LastReply.Content}");

            // TV: season 1 plus future seasons, needs approval, approved from the admin card.
            var tvRun = await Harness.SendAsync(FakeInteraction.SelectMenu($"{RequestRoutes.Seasons}:{Severance}", "s1", "future").By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)));
            Log($"[tv] request: {tvRun.LastReply.Content}");

            var tvRequest = Mocker.Resolve<IRequestRepository>().All().SingleOrDefault(r => r.ContentType == ContentType.Tv);

            if (tvRequest != null)
            {
                var approve = await Harness.SendAsync(FakeInteraction.Button($"{RequestRoutes.Approve}:{tvRequest.Id}").By(FakeDiscordGuild.Owner, "owner").InGuild(FakeDiscordGuild.Guild).InChannel(AdminChannel));
                Log($"[tv] admin approve: {approve.LastReply.Content}");
                Log($"[tv] user notice: {LastMessage(Alice)}");
            }

            // Read back from the test instances themselves.
            var http = Mocker.Resolve<IHttpClient>();
            var movie = (await Get(http, RadarrUrl, RadarrKey, "movie")).Children<JObject>().Single(m => (int)m["tmdbId"] == Matrix);
            var radarrProfiles = (await Get(http, RadarrUrl, RadarrKey, "qualityprofile")).Children<JObject>().ToDictionary(p => (int)p["id"], p => (string)p["name"]);
            Log($"[radarr] {movie["title"]} ({movie["year"]}) id={movie["id"]} profile={radarrProfiles[(int)movie["qualityProfileId"]]} root={movie["rootFolderPath"]} path={movie["path"]} monitored={movie["monitored"]}");

            var series = (await Get(http, SonarrUrl, SonarrKey, "series")).Children<JObject>().Single(s => (int)s["tvdbId"] == Severance);
            var sonarrProfiles = (await Get(http, SonarrUrl, SonarrKey, "qualityprofile")).Children<JObject>().ToDictionary(p => (int)p["id"], p => (string)p["name"]);
            var seasons = string.Join(", ", series["seasons"].Select(s => $"S{s["seasonNumber"]}={((bool)s["monitored"] ? "monitored" : "unmonitored")}"));
            Log($"[sonarr] {series["title"]} ({series["year"]}) id={series["id"]} profile={sonarrProfiles[(int)series["qualityProfileId"]]} root={series["rootFolderPath"]} type={series["seriesType"]} monitored={series["monitored"]} monitorNewItems={series["monitorNewItems"]}");
            Log($"[sonarr] seasons: {seasons}");

            radarrProfiles[(int)movie["qualityProfileId"]].Should().Be("HD-1080p");
            ((string)movie["rootFolderPath"]).TrimEnd('/').Should().Be("/data/movies");
            ((bool)movie["monitored"]).Should().BeTrue();

            sonarrProfiles[(int)series["qualityProfileId"]].Should().Be("HD-1080p");
            ((string)series["rootFolderPath"]).TrimEnd('/').Should().Be("/data/tv");
            ((string)series["seriesType"]).Should().Be("standard");
            ((string)series["monitorNewItems"]).Should().Be("all");
            series["seasons"].Single(s => (int)s["seasonNumber"] == 1)["monitored"].Value<bool>().Should().BeTrue();
            series["seasons"].Where(s => (int)s["seasonNumber"] > 1).Should().OnlyContain(s => !(bool)s["monitored"]);

            foreach (var request in Mocker.Resolve<IRequestRepository>().All())
            {
                Log($"[requestarr] request #{request.Id} {request.ContentType} {request.Label} status={request.Status} item={request.ExternalItemId} seasons={Core.Discord.DiscordText.Seasons(request)}");
            }
        }

        private static async Task<JArray> Get(IHttpClient http, string url, string key, string resource)
        {
            var request = new HttpRequestBuilder($"{url}/api/v3/").Resource(resource).SetHeader("X-Api-Key", key).Build();
            return JArray.Parse((await http.GetAsync(request)).Content);
        }

        // Removes a show from the test Sonarr (the anime test adds One Piece), so the next request for it is a new one.
        private static async Task RemoveFromSonarr(IHttpClient http, int tvdbId)
        {
            foreach (var series in (await Get(http, SonarrUrl, SonarrKey, "series")).Children<JObject>().Where(s => (int)s["tvdbId"] == tvdbId))
            {
                var request = new HttpRequestBuilder($"{SonarrUrl}/api/v3/").Resource($"series/{(int)series["id"]}?deleteFiles=true").SetHeader("X-Api-Key", SonarrKey).Build();
                request.Method = System.Net.Http.HttpMethod.Delete;
                await http.ExecuteAsync(request);
            }
        }

        private string LastMessage(ulong user) => ChannelFor(user).Messages.LastOrDefault()?.Content;

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
