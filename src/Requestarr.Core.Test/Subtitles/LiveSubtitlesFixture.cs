using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Provisioning;
using Requestarr.Core.Subtitles;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.Subtitles
{
    // Live: /subtitles through the real handler into a throwaway Bazarr linked to the dev stack's TEST Sonarr and Radarr (in
    // the automated run, its lane's own). Discord is the in-process one. A movie and a short show are added to the test apps
    // and given real videos whose only subtitles are inside them, which is all Bazarr can find (docker/test-bazarr.py): the
    // three English types, and French, Japanese and Icelandic in full. Their Bazarr profile has French alone. Each answer is
    // read from the member's channel and each file from the disk, beside its video. Removes the titles, their files and that
    // Bazarr. Never runs in CI (ManualTest).
    //   set -a; . docker/secrets.env; set +a
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveSubtitlesFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LiveSubtitlesFixture : FeedScenario
    {
        private const int Heat = 949;
        private const int Chernobyl = 360893;
        private const int Season = 1;
        private const int SeasonEpisodes = 5;
        private const string Script = "test-bazarr.py";
        private static readonly TimeSpan AnswerWithin = TimeSpan.FromMinutes(3);

        private BackendInstance RadarrInstance => Mocker.Resolve<IBackendService>().Default(ContentType.Movie);

        private BackendInstance SonarrInstance => Mocker.Resolve<IBackendService>().Default(ContentType.Tv);

        protected override void UseBackends()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.RadarrKey) || string.IsNullOrWhiteSpace(LiveDev.SonarrKey))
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
                    new() { Name = "Radarr (test)", Url = LiveDev.RadarrUrl, ApiKey = LiveDev.RadarrKey, DefaultAccess = "auto", QualityProfile = "HD-1080p", RootFolder = "/data/movies", Default = true }
                },
                Sonarr = new List<BackendInstanceProvisioning>
                {
                    new() { Name = "Sonarr (test)", Url = LiveDev.SonarrUrl, ApiKey = LiveDev.SonarrKey, DefaultAccess = "auto", QualityProfile = "HD-1080p", RootFolder = "/data/tv", Default = true }
                }
            });
            Mocker.Resolve<IBackendService>().CheckAllAsync().GetAwaiter().GetResult();
        }

        [SetUp]
        public Task StartClean() => RemoveTitlesAsync();

        [TearDown]
        public async Task CleanUp()
        {
            LiveStackScript.Run(Script, "down");
            await RemoveTitlesAsync();
        }

        [Test]
        public async Task subtitles_in_any_language_and_type_for_a_movie_and_a_show()
        {
            var movie = await AddMovieAsync();
            var show = await AddShowAsync();
            Connect(JObject.Parse(LiveStackScript.Run(Script, "up", "/data/movies/Heat (1995)", await ShowFolderAsync())));
            CheckConnection();

            // One button from the title alone: English and Full, though the title's own profile has only French.
            await AskAsync("default", movie, "Heat (1995)", "English subtitles for Heat (1995) are in.", "Heat.*.en.srt");

            await AskAsync("language", movie, "Heat (1995)", "Japanese subtitles for Heat (1995) are in.", "Heat.*.ja.srt", (SubtitleRoutes.Language, "Japanese"));
            await AskAsync("another", movie, "Heat (1995)", "Icelandic subtitles for Heat (1995) are in.", "Heat.*.is.srt", (SubtitleRoutes.OtherLanguage, "icelandic"));
            await AskAsync("sdh", movie, "Heat (1995)", "English subtitles for Heat (1995) are in.", "Heat.*.en.hi.srt", (SubtitleRoutes.Type, "SDH"));
            await AskAsync("forced", movie, "Heat (1995)", "English subtitles for Heat (1995) are in.", "Heat.*.en.forced.srt", (SubtitleRoutes.Type, "Forced"));
            await AskAsync("all", movie, "Heat (1995)", "French subtitles for Heat (1995) are in: Full. No SDH or Forced ones turned up.", "Heat.*.fr.srt", (SubtitleRoutes.Language, "French"), (SubtitleRoutes.Type, "All"));
            await AskAsync("none", movie, "Heat (1995)", "No German subtitles turned up for Heat (1995).", null, (SubtitleRoutes.Language, "German"));

            await AskAsync("episode", show, "Chernobyl S1E2", "English subtitles for Chernobyl S1E2 are in: Full, SDH, Forced.", "S01E02.*.en.forced.srt", (SubtitleRoutes.Episode, "2"), (SubtitleRoutes.Type, "All"));
            await AskAsync("season", show, "Chernobyl Season 1", "Japanese subtitles for Chernobyl Season 1 are in.", "S01E05.*.ja.srt", (SubtitleRoutes.Language, "Japanese"));
            Files().Count(f => f.EndsWith(".ja.srt") && f.Contains("Chernobyl")).Should().Be(SeasonEpisodes);

            LiveStackScript.Run(Script, "stop");
            await AskAsync("off", movie, "Heat (1995)", "Subtitles for Heat (1995) couldn't be looked for. The admins have been told.", null);
            var notice = Discord.Channels[AdminChannel].Messages[^1].Content;
            Log($"[off] the admin channel -> \"{notice}\"");
            notice.Should().Contain("couldn't be reached");
        }

        private void Connect(JObject started)
        {
            ConnectedSubtitles.Real = new Bazarr(Mocker.Resolve<BazarrApi>())
            {
                Definition = new SubtitleAppDefinition { Name = "Bazarr", Settings = new BazarrSettings { Url = (string)started["url"], ApiKey = (string)started["key"] } }
            };
            ConnectedSubtitles.IsConnected = true;
            Log($"[setup] a Bazarr linked to both test apps, with {started["videos"]} videos to find subtitles in");
        }

        // What Test finds, and the languages the settings page offers.
        private void CheckConnection()
        {
            var bazarr = ConnectedSubtitles.Real;
            bazarr.Test().IsValid.Should().BeTrue();

            var settings = (BazarrSettings)bazarr.Definition.Settings;
            var key = settings.ApiKey;
            settings.ApiKey = "wrong";
            var refused = bazarr.Test().Errors.Single();
            settings.ApiKey = key;

            var languages = ((JArray)JObject.FromObject(bazarr.RequestAction(BazarrActions.Languages, null))["options"]).Select(o => (string)o["value"]).ToList();
            Log($"[connection] Test passed; with a wrong key: \"{refused.ErrorMessage}\" under {refused.PropertyName}; {languages.Count} languages to choose from");
            refused.PropertyName.Should().Be(nameof(BazarrSettings.ApiKey));
            languages.Should().Contain(SubtitleLanguages.Common.Select(l => l.Code), "the card offers these without asking Bazarr");
        }

        // The command with the title alone, the picks given, then Get subtitles: what it says at once, the answer in the
        // member's channel, and the new file.
        private async Task AskAsync(string tag, string title, string what, string answer, string file, params (string Route, string Pick)[] picks)
        {
            var card = (await Harness.SendAsync(Mine(FakeInteraction.SlashCommand(SubtitleRoutes.Command).WithOption("title", title)))).LastReply;

            foreach (var (route, pick) in picks)
            {
                card = await PickAsync(card, route, pick);
            }

            var before = Files();
            var messages = ChannelFor(Alice).Messages.Count;
            var said = (await Harness.SendAsync(Mine(FakeInteraction.Button(card.Buttons[0].CustomId)))).LastReply.Content;
            var answered = await AnswerAsync(messages);
            var added = tag == "off" ? new List<string>() : Files().Except(before).ToList();
            Log($"[{tag}] {string.Join(", ", picks.Select(p => p.Pick).DefaultIfEmpty("title only"))} -> \"{said}\" -> \"{answered}\"; new files: {string.Join(", ", added.Select(System.IO.Path.GetFileName))}");

            said.Should().MatchRegex($"^Looking for \\w+ subtitles for {System.Text.RegularExpressions.Regex.Escape(what)}\\. You'll hear back here\\.$");
            answered.Should().EndWith(answer);

            if (file == null)
            {
                added.Should().BeEmpty();
            }
            else
            {
                added.Should().Contain(f => System.Text.RegularExpressions.Regex.IsMatch(f, file.Replace(".", "\\.").Replace("\\.*", ".*") + "$"));
            }
        }

        private async Task<InteractionReply> PickAsync(InteractionReply card, string route, string pick)
        {
            var menus = card.MoreMenus.Prepend(card.SelectMenu).ToList();

            if (route == SubtitleRoutes.OtherLanguage)
            {
                var language = menus.Single(m => m.CustomId.StartsWith(SubtitleRoutes.Language + ":"));
                var form = (await Harness.SendAsync(Mine(FakeInteraction.SelectMenu(language.CustomId, SubtitleCards.OtherValue)))).Responder.LastModal;
                return (await Harness.SendAsync(Mine(FakeInteraction.ModalSubmit(form.CustomId).WithField(SubtitleRoutes.LanguageField, pick)))).LastReply;
            }

            var menu = menus.Single(m => m.CustomId.StartsWith(route + ":"));
            var value = menu.Options.First(o => o.Label == pick || o.Value == pick).Value;
            return (await Harness.SendAsync(Mine(FakeInteraction.SelectMenu(menu.CustomId, value)))).LastReply;
        }

        // The search runs in the background; its answer is the channel's next message.
        private async Task<string> AnswerAsync(int messages)
        {
            var until = DateTime.UtcNow + AnswerWithin;

            while (ChannelFor(Alice).Messages.Count == messages && DateTime.UtcNow < until)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500));
            }

            return ChannelFor(Alice).Messages.Skip(messages).FirstOrDefault()?.Content;
        }

        private async Task<string> AddMovieAsync()
        {
            var api = Mocker.Resolve<IRadarrApi>();
            var config = RadarrInstance.Config;
            var profile = BackendService.ResolveProfile(await api.GetQualityProfilesAsync(config), "HD-1080p");
            var id = await api.AddMovieAsync(config, await api.LookupTmdbAsync(config, Heat), profile.Id, "/data/movies");
            LiveFakeDownload.Run("movie", "Heat");

            return $"{RadarrInstance.Id}:{id}";
        }

        private async Task<string> AddShowAsync()
        {
            var api = Mocker.Resolve<ISonarrApi>();
            var config = SonarrInstance.Config;
            var profile = BackendService.ResolveProfile(await api.GetQualityProfilesAsync(config), "HD-1080p");
            var id = await api.AddSeriesAsync(config, await api.LookupTvdbAsync(config, Chernobyl), profile.Id, "/data/tv", "standard", new[] { Season }, false);
            LiveFakeDownload.Run("tv", "Chernobyl", Season.ToString());

            return $"{SonarrInstance.Id}:{id}";
        }

        private async Task<string> ShowFolderAsync()
        {
            var http = Mocker.Resolve<NzbDrone.Common.Http.IHttpClient>();
            var request = new NzbDrone.Common.Http.HttpRequestBuilder(LiveDev.SonarrUrl).Resource("/api/v3/series").AddQueryParam("tvdbId", Chernobyl).SetHeader("X-Api-Key", LiveDev.SonarrKey).Build();

            return (string)JArray.Parse((await http.GetAsync(request)).Content).Single()["path"];
        }

        private async Task RemoveTitlesAsync()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.RadarrKey) || string.IsNullOrWhiteSpace(LiveDev.SonarrKey))
            {
                return;
            }

            await RemoveAsync(Mocker.Resolve<IRadarrApi>(), RadarrInstance, t => t.TmdbId == Heat);
            await RemoveAsync(Mocker.Resolve<ISonarrApi>(), SonarrInstance, t => t.TvdbId == Chernobyl);
        }

        private static async Task RemoveAsync(IBackendApi api, BackendInstance instance, Func<LibraryTitle, bool> ours)
        {
            foreach (var title in (await api.GetLibraryAsync(instance.Config)).Where(ours))
            {
                await api.DeleteItemAsync(instance.Config, title.Id);
                Log($"[cleanup] {title.Title} removed from {instance.Name}");
            }
        }

        private static List<string> Files() => LiveStackScript.Run(Script, "files").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(f => f.Trim()).ToList();

        private FakeInteraction Mine(FakeInteraction interaction) => interaction.By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice));

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
