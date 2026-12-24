using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.Rest;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Provisioning;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.Editions
{
    // Live: versions of a movie and two shows, from the card to the file, on the dev stack's TEST Sonarr and Radarr (in the
    // automated run, its lane's own) and a second one of each for Special editions (docker/test-editions.py). The apps find
    // invented releases at a stand-in indexer, choose among them, "download" and import on their own. Interactions run in
    // process; each card is also posted by the dev bot in a hidden channel of its own on the dev server and read back.
    // Removes the channel, the titles, their files and the second apps. Never runs in CI (ManualTest).
    //   set -a; . docker/secrets.env; set +a
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveEditionsFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LiveEditionsFixture : FeedScenario
    {
        private const string Script = "test-editions.py";
        private const int BladeRunner = 78;
        private const int TheOffice = 73244;
        private const int Chernobyl = 360893;
        private const ulong CardMessage = 4242;
        private static readonly TimeSpan GrabWithin = TimeSpan.FromMinutes(2);

        private JObject _special;
        private DiscordRestClient _discord;
        private RestTextChannel _readBack;

        protected override void UseBackends()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.RadarrKey) || string.IsNullOrWhiteSpace(LiveDev.SonarrKey) || string.IsNullOrWhiteSpace(LiveDev.Token))
            {
                Assert.Ignore("RADARR_TEST_API_KEY / SONARR_TEST_API_KEY / DEV_DISCORD_BOT_TOKEN not set");
            }

            UseRealHttp();
            Mocker.SetConstant<IRadarrApi>(Mocker.Resolve<RadarrApi>());
            Mocker.SetConstant<ISonarrApi>(Mocker.Resolve<SonarrApi>());
            Mocker.SetConstant<IBackendService>(Mocker.Resolve<BackendService>());
            _special = JObject.Parse(LiveStackScript.Run(Script, "up"));
            Connect(extendedEpisodes: "replace");
        }

        private void Connect(string extendedEpisodes)
        {
            BackendInstanceProvisioning Entry(string name, string url, string key, string root, string purpose) =>
                new() { Name = name, Url = url, ApiKey = key, DefaultAccess = "auto", QualityProfile = "HD-1080p", RootFolder = root, Purpose = purpose };

            string Special(string app, string part) => (string)_special[app][part];
            var sonarr = Entry("Sonarr (test)", LiveDev.SonarrUrl, LiveDev.SonarrKey, "/data/tv", "everything");
            sonarr.ExtendedEpisodes = extendedEpisodes;
            Mocker.Resolve<IBackendService>().SyncFromProvisioning(new BackendsProvisioning
            {
                Radarr = new()
                {
                    Entry("Radarr (test)", LiveDev.RadarrUrl, LiveDev.RadarrKey, "/data/movies", "everything"),
                    Entry("Radarr (special)", Special("radarr-editions", "url"), LiveDev.RadarrKey, Special("radarr-editions", "root"), "specialEditions")
                },
                Sonarr = new()
                {
                    sonarr,
                    Entry("Sonarr (special)", Special("sonarr-editions", "url"), LiveDev.SonarrKey, Special("sonarr-editions", "root"), "specialEditions")
                }
            });
            Mocker.Resolve<IBackendService>().CheckAllAsync().GetAwaiter().GetResult();
        }

        [SetUp]
        public async Task StartClean()
        {
            Harness.Guild = Discord;
            ConnectedMediaServers.Editions = true;
            await SetAccess(Alice, "movie", "auto");
            await SetAccess(Alice, "tv", "auto");
            await RemoveTitlesAsync();
            _discord = new DiscordRestClient();
            await _discord.LoginAsync(TokenType.Bot, LiveDev.Token);
            var server = await _discord.GetGuildAsync(LiveDev.GuildId);
            _readBack = await server.CreateTextChannelAsync($"{Environment.GetEnvironmentVariable(CheckLaneSetup.Variable)}editions-check", channel =>
                channel.PermissionOverwrites = new List<Overwrite>
                {
                    new(server.EveryoneRole.Id, PermissionTarget.Role, new OverwritePermissions(viewChannel: PermValue.Deny)),
                    new(_discord.CurrentUser.Id, PermissionTarget.User, new OverwritePermissions(viewChannel: PermValue.Allow, sendMessages: PermValue.Allow, readMessageHistory: PermValue.Allow, embedLinks: PermValue.Allow))
                });
        }

        [TearDown]
        public async Task CleanUp()
        {
            try
            {
                if (_readBack != null)
                {
                    await _readBack.DeleteAsync();
                }

                _discord?.Dispose();
                await RemoveTitlesAsync();
            }
            finally
            {
                LiveStackScript.Run(Script, "down");
            }
        }

        [Test]
        public async Task versions_from_the_card_to_the_file()
        {
            await MovieAsync();
            await ReplaceStandardAsync();
            Connect(extendedEpisodes: "separate");
            await SeparateShowAsync();
        }

        // The standard cut first, then the Director's Cut of the same movie: each on its own Radarr, in its own file.
        private async Task MovieAsync()
        {
            ConnectedMediaServers.Editions = false;
            (await OpenAsync("movie", BladeRunner)).SelectMenu.Should().BeNull();
            Log("[editions off] the card has no Version menu");
            ConnectedMediaServers.Editions = true;

            var card = await OpenAsync("movie", BladeRunner);
            var menu = await ReadBackAsync("movie card", card);
            menu.Should().Equal("Server default (Standard (theatrical))", "Standard (theatrical)", "Director's Cut", "Final Cut");
            (await Mocker.Resolve<IRadarrApi>().GetLibraryAsync(InstanceNamed("Radarr (special)").Config)).Should().BeEmpty("a title is there only while its releases are searched");

            await RequestAsync(card);
            await GrabbedAsync("radarr:", "Blade.Runner.1982.1080p.BluRay.x264-FAKE");
            var picked = await PickAsync(await OpenAsync("movie", BladeRunner), "directors");
            await ReadBackAsync("movie card, picked", picked);
            await RequestAsync(picked);
            await GrabbedAsync("radarr-editions:", "Blade.Runner.1982.Directors.Cut.1080p.BluRay.x264-FAKE");

            var files = Deliver();
            files.Should().Contain(f => f.StartsWith("/data/movies/Blade Runner (1982)/") && !f.Contains("edition-"));
            files.Should().Contain(f => f.StartsWith("/data/movies-editions/Blade Runner (1982)/") && f.Contains("{edition-Director"));
            await Availability.CheckAllAsync();
            RequestStore.All().Select(r => (r.Edition, r.Status)).Should().BeEquivalentTo(new[] { ((string)null, RequestStatus.Available), ("directors", RequestStatus.Available) });
            Log($"[movie] {string.Join("; ", files.Where(f => f.Contains("Blade")))}");
        }

        // The show is there with its standard episodes; extended ones take their place in the same folder.
        private async Task ReplaceStandardAsync()
        {
            await RequestSeasonAsync(await OpenAsync("tv", TheOffice));
            await GrabbedAsync("sonarr:", "S01.1080p");
            var standard = Deliver().Where(f => f.Contains("The Office")).ToList();
            await Availability.CheckAllAsync();
            LastRequest.Status.Should().Be(RequestStatus.Available);

            var card = await OpenAsync("tv", TheOffice);
            (await ReadBackAsync("show card", card)).Should().Equal("Server default (Standard)", "Standard", "Extended");
            await RequestSeasonAsync(await PickAsync(card, "extended"));
            var asked = LastRequest;
            await Availability.CheckAllAsync();
            Reload(asked.Id).Status.Should().Be(RequestStatus.Approved, "the standard episodes aren't what was asked for");
            await GrabbedAsync("sonarr:", "S01.EXTENDED.1080p");

            var files = Deliver().Where(f => f.Contains("The Office")).ToList();
            files.Should().HaveCount(standard.Count).And.OnlyContain(f => f.StartsWith("/data/tv/"));
            var releases = (await Mocker.Resolve<ISonarrApi>().GetFilesAsync(InstanceNamed("Sonarr (test)").Config, asked.ExternalItemId.Value)).Select(f => f.Release).ToList();
            releases.Should().OnlyContain(r => r.Contains("EXTENDED"));
            await Availability.CheckAllAsync();
            Reload(asked.Id).Status.Should().Be(RequestStatus.Available);
            Log($"[replace standard] {files.Count} episodes in the same show, now from {releases[0]}");
        }

        private async Task SeparateShowAsync()
        {
            var picked = await PickAsync(await OpenAsync("tv", Chernobyl), "extended");
            await RequestSeasonAsync(picked);
            await GrabbedAsync("sonarr-editions:", "S01.EXTENDED.1080p");

            var files = Deliver().Where(f => f.Contains("Chernobyl")).ToList();
            files.Should().NotBeEmpty().And.OnlyContain(f => f.StartsWith("/data/tv-editions/Chernobyl") && f.Contains("{edition-Extended}/"));
            await Availability.CheckAllAsync();
            LastRequest.Status.Should().Be(RequestStatus.Available);
            Log($"[separate show] {files.Count} episodes: {files[0]}");
        }

        private FakeInteraction On(FakeInteraction interaction) =>
            interaction.By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice)).OnMessage(CardMessage);

        // The title's card once its search has ended.
        private async Task<InteractionReply> OpenAsync(string type, int id)
        {
            // The time is the real one: files that came before a request don't count for it.
            Now = DateTime.UtcNow;
            var run = await Harness.SendAsync(On(FakeInteraction.SelectMenu($"{RequestRoutes.Pick}:{type}", id.ToString())));

            return run.LastReply;
        }

        private async Task<InteractionReply> PickAsync(InteractionReply card, string version) =>
            (await Harness.SendAsync(On(FakeInteraction.SelectMenu(card.SelectMenu.CustomId, version)))).LastReply;

        private async Task<InteractionReply> PressAsync(InteractionReply card, string route) =>
            (await Harness.SendAsync(On(FakeInteraction.Button(card.Buttons.First(b => b.CustomId.StartsWith(route)).CustomId)))).LastReply;

        private async Task RequestAsync(InteractionReply card)
        {
            var before = RequestStore.All().Count();
            await PressAsync(card, RequestRoutes.Make);
            RequestStore.All().Should().HaveCount(before + 1);
        }

        private async Task RequestSeasonAsync(InteractionReply card)
        {
            var before = RequestStore.All().Count();
            var seasons = await PressAsync(card, RequestRoutes.TvChoose);
            var chosen = (await Harness.SendAsync(On(FakeInteraction.SelectMenu(seasons.SelectMenu.CustomId, "s1")))).LastReply;
            await PressAsync(await PressAsync(chosen, RequestRoutes.TvReview), RequestRoutes.TvConfirm);
            RequestStore.All().Should().HaveCount(before + 1);
        }

        // The card as Discord has it: posted, fetched again, and its menu's choices.
        private async Task<List<string>> ReadBackAsync(string what, InteractionReply card)
        {
            var sent = await _readBack.SendMessageAsync(card.Content, embeds: DiscordNetResponder.Embeds(card), components: DiscordNetResponder.Components(card));
            var message = await _readBack.GetMessageAsync(sent.Id);
            var parts = message.Components.OfType<ActionRowComponent>().SelectMany(r => r.Components).ToList();
            var menu = parts.OfType<SelectMenuComponent>().Single();
            Log($"[{what}] {message.Embeds.FirstOrDefault()?.Title ?? message.Content.Split('\n')[0]}; menu \"{menu.Placeholder}\": {string.Join(" | ", menu.Options.Select(o => o.Label + (o.IsDefault == true ? " (picked)" : string.Empty)))}; buttons {string.Join(", ", parts.OfType<ButtonComponent>().Select(b => b.Label))}");
            menu.Placeholder.Should().Be("Version");

            return menu.Options.Select(o => o.Label).ToList();
        }

        // The app searched, chose this release and asked for it.
        private static async Task GrabbedAsync(string app, string release)
        {
            var until = DateTime.UtcNow + GrabWithin;
            string asked;

            do
            {
                await Task.Delay(TimeSpan.FromSeconds(2));
                asked = LiveStackScript.Run(Script, "releases").Split('\n').FirstOrDefault(l => l.StartsWith(app));
            }
            while (asked == null && DateTime.UtcNow < until);

            Log($"[grabbed] {asked}");
            asked.Should().Contain(release);
        }

        private static List<string> Deliver() =>
            LiveStackScript.Run(Script, "deliver").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(f => f.Trim()).ToList();

        private BackendInstance InstanceNamed(string name) => Mocker.Resolve<IBackendService>().All().Single(b => b.Name == name);

        private async Task RemoveTitlesAsync()
        {
            await RemoveAsync(Mocker.Resolve<IRadarrApi>(), InstanceNamed("Radarr (test)"), t => t.TmdbId == BladeRunner);
            await RemoveAsync(Mocker.Resolve<ISonarrApi>(), InstanceNamed("Sonarr (test)"), t => t.TvdbId is TheOffice or Chernobyl);
        }

        private static async Task RemoveAsync(IBackendApi api, BackendInstance instance, Func<LibraryTitle, bool> ours)
        {
            foreach (var title in (await api.GetLibraryAsync(instance.Config)).Where(ours))
            {
                await api.DeleteItemAsync(instance.Config, title.Id);
                Log($"[cleanup] {title.Title} removed from {instance.Name}");
            }
        }

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
