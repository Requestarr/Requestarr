using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using FluentAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Handlers;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Library;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Test.Common.Categories;
using ChannelPermissions = Requestarr.Core.Discord.Gateway.ChannelPermissions;

namespace Requestarr.Core.Test.MediaServers
{
    // Live: a show and a movie that start with the same name, both in the test Sonarr and Radarr, told apart in /replace's list
    // and when the name is sent without picking. Then the show on a real Plex (LivePlexScenario) with an episode missing,
    // under another show's information, with a file it can't play, and unreachable: each put right with /repair, or the
    // answer says why not, and read back from the admins' feed; and a new copy /replace brings in shows up without anyone asking. Every card and answer is then
    // posted to a hidden channel of the dev server by the dev bot and read back from Discord. Removes the titles, their
    // files, the channel and what the script made. Never runs in CI (ManualTest).
    //   set -a; . docker/secrets.env; set +a
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveFixInPlexFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LiveFixInPlexFixture : LivePlexScenario
    {
        private const string Typed = "Harry Potter";
        private const int Show = 433637;
        private const int AnotherShow = 411461;
        private const int FirstMovie = 671;
        private const string ShowId = "tvdb://433637";
        private const string FirstCopy = "Harry.Potter.2026.S01E01.1080p.WEB-DL.H264-FAKE";
        private const string BadCopy = "Harry.Potter.2026.S01E01.1080p.WEB-DL.H264-BROKEN";
        private const string NewCopy = "Harry.Potter.2026.S01E01.1080p.WEB-DL.H264-SECOND";
        private const string Label = "**Harry Potter (2026) S1E1**";
        private static readonly TimeSpan ImportWithin = TimeSpan.FromMinutes(3);
        private static readonly TimeSpan ShownWithin = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan AnswerWithin = TimeSpan.FromMinutes(3);

        private readonly List<(string Name, InteractionReply Reply)> _cards = new();
        private int _series;

        private ISonarrApi SonarrLive => Mocker.Resolve<ISonarrApi>();

        private MediaServerFixes Fixes => (MediaServerFixes)Mocker.Resolve<IMediaServerFixes>();

        [SetUp]
        public async Task StartClean()
        {
            Now = DateTime.UtcNow;
            _cards.Clear();
            await SetAccess(Alice, "movie", "auto");
            await SetAccess(Alice, "tv", "auto");
            ConnectPlex((string)Apps["plex"]);
            await RemoveTitlesAsync();
        }

        [TearDown]
        public Task RemoveTitlesAsync() => Task.WhenAll(
            RemoveAsync(RadarrLive, RadarrInstance, t => t.TmdbId == FirstMovie),
            RemoveAsync(SonarrLive, SonarrInstance, t => t.TvdbId == Show));

        [Test]
        public async Task a_show_named_like_its_movies_is_found_and_put_right_in_plex()
        {
            await DownloadBothAsync();

            await PickedAndSentAsync();
            await MissingAsync();
            await UnderAnotherShowAsync();
            await UnplayableThenReplacedAsync();
            await UnreachableAsync();

            await ReadBackFromDiscordAsync();
        }

        private async Task DownloadBothAsync()
        {
            await OfferAsync(
                new { name = FirstCopy.Replace("E01", "E02"), tvdbid = Show },
                new { name = "Harry.Potter.and.the.Sorcerers.Stone.2001.1080p.WEB-DL.H264-FAKE", tmdbid = FirstMovie, imdbid = "tt0241527" });
            await PendingMovie(Alice, FirstMovie);
            await AskSeasons(Alice, Show, 1);
            _series = RequestStore.All().Single(r => r.TvdbId == Show).ExternalItemId.Value;
            var movie = RequestStore.All().Single(r => r.TmdbId == FirstMovie).ExternalItemId.Value;
            var episodes = (await SonarrLive.GetEpisodesAsync(SonarrInstance.Config, _series)).Where(e => e.SeasonNumber == 1).ToDictionary(e => e.EpisodeNumber, e => e.Id);

            // Plex has the show from episode 2; episode 1 comes in and Plex doesn't notice.
            await SonarrLive.SearchEpisodesAsync(SonarrInstance.Config, new[] { episodes[2] });
            await UntilAsync(() => SonarrLive.GetFilesAsync(SonarrInstance.Config, _series), f => f.Count == 1, ImportWithin);
            await ScanAsync(ShowLibrary);
            await UntilAsync(() => ShownAsync(ShowLibrary), all => IsShown(all, ShowId), ShownWithin);
            var movieFiles = await UntilAsync(() => RadarrLive.GetFilesAsync(RadarrInstance.Config, movie), f => f.Count > 0, ImportWithin);
            await OfferAsync(new { name = FirstCopy, tvdbid = Show });
            await SonarrLive.SearchEpisodesAsync(SonarrInstance.Config, new[] { episodes[1] });
            var files = await UntilAsync(() => SonarrLive.GetFilesAsync(SonarrInstance.Config, _series), f => f.Count == 2, ImportWithin);
            files.AddRange(movieFiles);
            Log($"[setup] {string.Join("; ", files.Select(f => f.Path))}");
            files.Should().HaveCount(3);
        }

        private async Task PickedAndSentAsync()
        {
            // The apps say when a title was added, and their lists are read again then. Nothing passes that on here.
            await Mocker.Resolve<ILibraryTitles>().LatestAsync(new[] { RadarrInstance, SonarrInstance });
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var offered = (await Harness.SendAsync(Mine(FakeInteraction.Autocomplete(ReplaceRoutes.Command, LibraryTitleOption.Name, Typed)))).Responder.Suggestions;
            Log($"[list] \"{Typed}\" -> {string.Join("; ", offered.Select(o => o.Name))} ({clock.ElapsedMilliseconds} ms)");
            offered.Select(o => o.Name).Should().Equal("Harry Potter (2026) · show", "Harry Potter and the Philosopher's Stone (2001) · movie");

            var picked = await SentAsync(offered[0].Value);
            Keep("list", "the show, picked", picked);
            picked.Content.Should().Contain("Harry Potter (2026) · show");

            var which = await SentAsync(Typed);
            Keep("sent", "sent without picking", which);
            which.Content.Should().Be("Which one?");
            which.SelectMenu.Options.Select(o => o.Label).Should().Equal(offered.Select(o => o.Name));
            var chosen = await StepAsync(FakeInteraction.SelectMenu(which.SelectMenu.CustomId, which.SelectMenu.Options[1].Value));
            Keep("sent", "the movie, from the menu", chosen);
            chosen.Content.Should().Contain("Harry Potter and the Philosopher's Stone (2001) · movie");

            var none = await SentAsync("Not a title there is");
            Keep("sent", "nothing like it", none);
            none.Content.Should().Be("Nothing in the library matches **Not a title there is**.");
        }

        private async Task MissingAsync()
        {
            var before = await EpisodesAsync();
            Log($"[missing] before: {string.Join("; ", before)}");
            before.Should().NotContain(e => e.Contains("S1E1"), "that's the fault");

            await RepairAsync("missing", RepairReason.Missing);

            var shown = await EpisodesAsync();
            Log($"[missing] Plex, read back: {string.Join("; ", shown)}");
            shown.Should().Contain(e => e.Contains("S1E1"));
            Told.Should().Contain($"Repaired {Label}: it was missing. It's in Plex now.");
            Fed.Should().EndWith("Why: it's missing\nResult: it was missing, it's in Plex now");
            IsShown(await ShownAsync(ShowLibrary), ShowId).Should().BeTrue();
        }

        private async Task UnderAnotherShowAsync()
        {
            var key = (string)(await ShownAsync(ShowLibrary)).Single()["ratingKey"];
            var other = (await PlexAsync(HttpMethod.Get, $"/library/metadata/{key}/matches?manual=1&title=tvdb-{AnotherShow}"))["MediaContainer"]["SearchResult"][0];
            await PlexAsync(HttpMethod.Put, $"/library/metadata/{key}/match?guid={Uri.EscapeDataString((string)other["guid"])}&name={Uri.EscapeDataString((string)other["name"])}");
            var wrong = await UntilAsync(() => ShownAsync(ShowLibrary), all => IsShown(all, $"tvdb://{AnotherShow}"), ShownWithin);
            Log($"[wrong information] before: {string.Join("; ", wrong.Select(Describe))}");
            IsShown(wrong, ShowId).Should().BeFalse("that's the fault");

            await RepairAsync("wrong information", RepairReason.SomethingElse);

            var right = await ShownAsync(ShowLibrary);
            Log($"[wrong information] after: {string.Join("; ", right.Select(Describe))}");
            IsShown(right, ShowId).Should().BeTrue();
            Told.Should().Contain($"Repaired {Label}: ").And.Contain("back");
            Fed.Should().Contain("Why: it shows as something else\nResult: ").And.Contain("moved back from ");
        }

        // The new copy /replace brings in is damaged before Plex sees it.
        private async Task UnplayableThenReplacedAsync()
        {
            var bad = await ReplacedByAsync(BadCopy);
            LiveStackScript.Run(Script, "damage", bad);
            await Mocker.Resolve<IEpisodeFlagService>().CheckAsync();

            await RepairAsync("damaged file", RepairReason.Missing);

            Told.Should().Contain($"Plex can't show {Label}: the file looks bad. Use /replace to get a new copy.").And.NotContain("/data/");
            Fed.Should().NotContain("/data/");

            var good = await ReplacedByAsync(NewCopy);
            await Mocker.Resolve<IEpisodeFlagService>().CheckAsync();
            Keep("new copy", "the member", Discord.Channels[ChannelOf(Alice)].Messages[^1]);
            await UntilAsync(
                async () =>
                {
                    await Fixes.CheckAsync();
                    return Mocker.Resolve<IMediaServerFixRepository>().All().Single(f => f.For == MediaServerFixFor.Replacement);
                },
                f => !f.IsOpen,
                ShownWithin);
            var shown = await EpisodesAsync();
            Log($"[new copy] Plex, read back with nobody asking: {string.Join("; ", shown)}");
            shown.Should().Contain($"S1E1 {good} playable");
        }

        // /replace, and the copy the test Sonarr then finds: its path.
        private async Task<string> ReplacedByAsync(string release)
        {
            await OfferAsync(new { name = release, tvdbid = Show });
            await StepAsync(FakeInteraction.Button($"{ReplaceRoutes.Go}:{State("picture")}"));
            var files = await UntilAsync(() => SonarrLive.GetFilesAsync(SonarrInstance.Config, _series), f => f.Any(x => x.Release?.StartsWith(release) == true), ImportWithin);
            var path = files.Single(f => f.Release.StartsWith(release)).Path;
            Log($"[replaced] in the test Sonarr: {path}");

            return path;
        }

        private async Task UnreachableAsync()
        {
            ConnectPlex("http://127.0.0.1:9");

            var said = await RepairAsync("unreachable", RepairReason.Missing);

            said.Content.Should().Contain("Plex can't be reached, so nothing changed.");
            Fed.Should().EndWith("Result: nothing changed: Plex can't be reached");
        }

        private string Told => Discord.Channels[ChannelOf(Alice)].Messages[^1].Content;

        // The admins' newest card.
        private string Fed => AdminFeed.Messages[^1].Content;

        private FakeInteraction Mine(FakeInteraction interaction) => interaction.By(Alice).InGuild(FakeDiscordGuild.Guild).InChannel(ChannelOf(Alice));

        private async Task<InteractionReply> StepAsync(FakeInteraction interaction) => (await Harness.SendAsync(Mine(interaction))).LastReply;

        private Task<InteractionReply> SentAsync(string title) => StepAsync(FakeInteraction.SlashCommand(ReplaceRoutes.Command).WithOption(LibraryTitleOption.Name, title));

        // The card with episode 1 picked, and what's wrong with it.
        private string State(string reason) => new ReplaceState(SonarrInstance.Id, _series, 1, 1, reason, 0, 0).Id;

        // What the card says once Repair is pressed; what was done is the member's newest message.
        private async Task<InteractionReply> RepairAsync(string part, RepairReason reason)
        {
            var state = new RepairState(SonarrInstance.Id, _series, 1, 1, null, 0, 0);
            var card = await StepAsync(FakeInteraction.SelectMenu($"{RepairRoutes.Reason}:{state.Id}", ((int)reason).ToString()));
            card.Buttons[0].Label.Should().Be("Repair");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var started = await StepAsync(FakeInteraction.Button(card.Buttons[0].CustomId));
            await UntilAsync(() => Task.FromResult(Mocker.Resolve<IMediaServerFixRepository>().All().MaxBy(f => f.Id)), f => !f.IsOpen, AnswerWithin);

            Keep(part, "the card", card);
            Keep(part, "started", started);
            Keep(part, $"the answer ({clock.Elapsed.TotalSeconds:0} s)", Discord.Channels[ChannelOf(Alice)].Messages[^1]);
            Keep(part, "the admins' feed", AdminFeed.Messages[^1]);

            return started;
        }

        private void Keep(string part, string name, InteractionReply reply)
        {
            Log($"[{part}] {name}: \"{reply.Content?.Replace("\n", " | ")}\"");
            _cards.Add(($"[{part}] {name}", reply));
        }

        // The show's episodes Plex has, and whether it can play each.
        private async Task<List<string>> EpisodesAsync()
        {
            var show = (await ShownAsync(ShowLibrary)).Single();
            var episodes = (await PlexAsync(HttpMethod.Get, $"/library/metadata/{show["ratingKey"]}/allLeaves"))["MediaContainer"]["Metadata"] ?? new JArray();

            return episodes.Select(e => $"S{e["parentIndex"]}E{e["index"]} {string.Join(", ", PathsOf(e))} {(e["Media"].Any(m => m["videoCodec"] != null) ? "playable" : "unreadable")}").ToList();
        }

        // Discord takes each card as it is: what's posted, read back with its menus and buttons. The dev bot's own second
        // connection, with no handlers, in a hidden channel that goes with it.
        private async Task ReadBackFromDiscordAsync()
        {
            LiveDev.Token.Should().NotBeNullOrWhiteSpace("DEV_DISCORD_BOT_TOKEN posts the cards");
            var ready = new TaskCompletionSource();
            await using var client = new DiscordSocketClient(new DiscordSocketConfig { GatewayIntents = GatewayIntents.Guilds });
            client.Ready += () =>
            {
                ready.TrySetResult();
                return Task.CompletedTask;
            };
            await client.LoginAsync(TokenType.Bot, LiveDev.Token);
            await client.StartAsync();
            await ready.Task.WaitAsync(LiveDev.ReadyTimeout);

            var settings = new DiscordSettingsStore();
            settings.Set(LiveDev.Settings());
            var host = new Mock<IDiscordClientHost>();
            host.SetupGet(h => h.Client).Returns(client);
            host.SetupGet(h => h.State).Returns(DiscordBotState.Connected);
            var gateway = new DiscordNetGateway(host.Object, settings);
            const ChannelPermissions use = ChannelPermissions.ViewChannel | ChannelPermissions.SendMessages | ChannelPermissions.ReadMessageHistory | ChannelPermissions.EmbedLinks;
            var channel = await gateway.CreateTextChannelAsync("plex-check", null, null, new[]
            {
                new PermissionOverwrite(LiveDev.GuildId, OverwriteTarget.Role, ChannelPermissions.None, ChannelPermissions.ViewChannel),
                new PermissionOverwrite(client.CurrentUser.Id, OverwriteTarget.Member, use, ChannelPermissions.None)
            });

            try
            {
                foreach (var (name, reply) in _cards)
                {
                    var id = await gateway.SendMessageAsync(channel, reply);
                    var message = await ((IMessageChannel)await client.Rest.GetChannelAsync(channel)).GetMessageAsync(id);
                    var parts = All(message.Components).ToList();

                    // A card still waiting for the member says it inside its box.
                    var text = reply.IsCards ? string.Join("\n", parts.OfType<TextDisplayComponent>().Select(t => t.Content)) : message.Content;
                    var menus = parts.OfType<SelectMenuComponent>().Select(m => $"{m.Placeholder}: {string.Join(" / ", m.Options.Select(o => o.Label))}").ToList();
                    var buttons = parts.OfType<ButtonComponent>().Select(b => b.Label).ToList();
                    Log($"[discord] {name}, read back: \"{text.Replace("\n", " | ")}\"; menus {string.Join("; ", menus)}; buttons {string.Join(", ", buttons)}");
                    text.Should().Be(reply.Content);
                    buttons.Should().Equal(reply.Buttons.Select(b => b.Label));
                }
            }
            finally
            {
                await gateway.DeleteChannelAsync(channel);
                await client.StopAsync();
            }
        }

        private static IEnumerable<IMessageComponent> All(IEnumerable<IMessageComponent> components) =>
            components.SelectMany(c => c switch
            {
                ContainerComponent container => All(container.Components),
                ActionRowComponent row => row.Components,
                _ => new[] { c }
            });
    }
}
