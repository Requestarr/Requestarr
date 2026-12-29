using System;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.Rest;
using Discord.WebSocket;
using FluentAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Admin;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Handlers;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Upgrades;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.Admin
{
    // Live: the admins' feed in the dev server, set up by the dev bot, with the library and Plex standing in for the real ones
    // (the fix in plex, replace and upgrade checks use those). The test member repairs a title three ways (put right, nothing
    // wrong, and one the files don't settle, which an admin then leaves as it is), replaces an episode, and asks for three
    // upgrades: one that needs nobody, one approved and one denied. Reads back from Discord: who can see the channel, the
    // member's answers, each card as it was first posted and as it ended, and that nothing of them is in the admin channel
    // but what waited for an admin. Removes the member's channel and its messages. Never runs in CI (ManualTest).
    //   set -a; . docker/secrets.env; set +a
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveAdminFeedFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LiveAdminFeedFixture : PlexProblemScenario
    {
        private const string Folder = "Severance (2022)/Season 1";
        private const int MessagesRead = 100;
        private const int Tries = 20;
        private const int Web = 3;
        private const int DiscProfile = 4;
        private const int UhdProfile = 5;

        // Who waited for an admin is told a moment after the admin's press.
        private static readonly TimeSpan TryEvery = TimeSpan.FromMilliseconds(500);

        private DiscordSocketClient _client;
        private RestGuildUser _member;
        private ulong _channel;
        private LiveLeftovers _leftovers;
        private int _series;

        private IDiscordGuildGateway DevServer => Mocker.Resolve<IDiscordGuildGateway>();

        private ulong AdminFeedChannel => ulong.Parse(Config.AdminFeedChannelId);

        private IEpisodeFlagService Flags => Mocker.Resolve<IEpisodeFlagService>();

        protected override DiscordSettings ServerSettings()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.Token))
            {
                Assert.Ignore("DEV_DISCORD_BOT_TOKEN not set");
            }

            return LiveDev.Settings();
        }

        // A second connection of the dev bot, with no handlers of its own.
        protected override IDiscordGuildGateway ConnectServer(IDiscordSettingsStore settings)
        {
            var ready = new TaskCompletionSource();
            _client = new DiscordSocketClient(new DiscordSocketConfig { GatewayIntents = DiscordClientHost.Intents });
            _client.Ready += () =>
            {
                ready.TrySetResult();
                return Task.CompletedTask;
            };
            _client.LoginAsync(TokenType.Bot, LiveDev.Token).GetAwaiter().GetResult();
            _client.StartAsync().GetAwaiter().GetResult();
            ready.Task.WaitAsync(LiveDev.ReadyTimeout).GetAwaiter().GetResult();

            var host = new Mock<IDiscordClientHost>();
            host.SetupGet(h => h.Client).Returns(_client);
            host.SetupGet(h => h.State).Returns(DiscordBotState.Connected);

            return new DiscordNetGateway(host.Object, settings);
        }

        [SetUp]
        public async Task TheMemberAndTheLibrary()
        {
            Harness.Guild = null;
            ConnectedMediaServers.Servers.Add(MediaServerProvider.Plex);
            _member = LiveTestMembers.Pick(await (await _client.Rest.GetGuildAsync(LiveDev.GuildId)).GetUsersAsync().FlattenAsync())[0];
            await LiveLeftovers.RemoveMemberChannelAsync(DevServer, _member.Username);
            await AdminAsync(FakeInteraction.Button($"{AdminRoutes.Add}:{_member.Id}"));
            await AdminAsync(FakeInteraction.SelectMenu($"{AdminRoutes.Access}:{_member.Id}:tv", "auto"));
            await AdminAsync(FakeInteraction.SelectMenu($"{AdminRoutes.Access}:{_member.Id}:movie", "auto"));
            _channel = ulong.Parse(Mocker.Resolve<IUserManagementService>().FindByDiscordId(_member.Id).PrivateChannelId);
            _leftovers = new LiveLeftovers(DevServer);
            await _leftovers.NoteAsync(_channel, AdminChannel, AdminFeedChannel, FeedChannel);
            Log($"[setup] {_member.Username} added");
            await ToldAsync("setup", "`/repair`");
            AddTheShow();
        }

        [TearDown]
        public async Task CleanUp()
        {
            if (_client == null)
            {
                return;
            }

            if (_leftovers != null)
            {
                var (removed, left) = await _leftovers.RemoveAsync();
                Log($"[cleanup] posts removed: {removed}; left: {left}");
                await LiveLeftovers.RemoveMemberChannelAsync(DevServer, _member.Username);
            }

            await _client.StopAsync();
            await _client.DisposeAsync();
        }

        [Test]
        public async Task the_admins_read_who_asked_for_what_why_and_how_it_ended()
        {
            await OnlyAdminsSeeItAsync();
            await RepairsAsync();
            await ReplaceAsync();
            await UpgradesAsync();
        }

        private async Task OnlyAdminsSeeItAsync()
        {
            var channel = (RestTextChannel)await _client.Rest.GetChannelAsync(AdminFeedChannel);
            var group = (RestCategoryChannel)await _client.Rest.GetChannelAsync(channel.CategoryId.Value);
            var guild = await _client.Rest.GetGuildAsync(LiveDev.GuildId);
            var member = await guild.GetUserAsync(_member.Id);
            var adminRole = guild.Roles.Single(r => r.Id == ulong.Parse(Config.AdminRoleId));
            var admins = channel.GetPermissionOverwrite(adminRole).Value;
            Log($"[channel] #{channel.Name} in {group.Name}, read back: everyone sees it {channel.GetPermissionOverwrite(guild.EveryoneRole)?.ViewChannel}; {_member.Username} sees it {member.GetPermissions(channel).ViewChannel}; {adminRole.Name} sees it {admins.ViewChannel}, posts there {admins.SendMessages}");
            group.Name.Should().Be(ChannelLayout.AdminCategoryName);
            channel.GetPermissionOverwrite(guild.EveryoneRole).Value.ViewChannel.Should().Be(PermValue.Deny);
            member.GetPermissions(channel).ViewChannel.Should().BeFalse();
            admins.ViewChannel.Should().Be(PermValue.Allow);
            admins.SendMessages.Should().Be(PermValue.Deny, "only Requestarr posts there");
        }

        private async Task RepairsAsync()
        {
            var card = await SendAsync(FakeInteraction.SlashCommand(RepairRoutes.Command).WithOption(LibraryTitleOption.Name, $"{Instance("Sonarr").Id}:{_series}"));
            var picked = await SendAsync(FakeInteraction.SelectMenu(card.MoreMenus.Single().CustomId, card.MoreMenus.Single().Options[0].Value));
            Log($"[repaired] the card: \"{Flat(card.Content)}\"; {string.Join(" / ", card.MoreMenus.Single().Options.Select(o => o.Label))}; {string.Join(", ", card.Buttons.Select(b => b.Label))}");
            await SendAsync(FakeInteraction.Button(picked.Buttons[0].CustomId));
            await ToldAsync("repaired", "Repaired **Severance (2022)**: episode 1 was under Severance at Home (2020). It's back, and the wrong entry is gone.");
            await FedAsync("repaired", "asked to repair **Severance (2022)**\nWhy: it's missing\nResult: episode 1 moved back from Severance at Home (2020)");

            await SendAsync(Go(RepairReason.Missing));
            await ToldAsync("nothing wrong", "Nothing was wrong with **Severance (2022)** in Plex. If the copy itself is bad, use `/replace`.");
            await FedAsync("nothing wrong", "asked to repair **Severance (2022)**\nWhy: it's missing\nResult: nothing was wrong");

            // The first episode's file is the other show's by its release name, and Plex has it there.
            Plex.Items.Add(new PlexItem("6", "Severance at Home", 2020, new[] { "tvdb://462015" }) { Guid = "plex://show/home" });
            Plex.Under[$"{FakePlexServer.Tv}/{Folder}/e1.mkv"] = "6";
            Sonarr.FilesOf[_series][0] = Sonarr.FilesOf[_series][0] with { OriginalName = "Severance.at.Home.2020.S01E01.1080p.WEB-DL-GROUP" };
            await SendAsync(Go(RepairReason.SomethingElse));
            await ToldAsync("to the admins", "Couldn't repair **Severance (2022)** by itself. The admins have been told.");
            await FedAsync("to the admins", "It's on the Plex problems page.");
            Plex.Under[$"{FakePlexServer.Tv}/{Folder}/e1.mkv"].Should().Be("6", "nothing changes that the files don't agree with");
            Log($"[to the admins] the problem's row says who asked: {MediaServerProblemText.AskedBy(Problems.All().Single())}");

            Problems.Ignore(Problems.All().Single().Id, Actor.Web("owner"));
            await ToldAsync("settled", "An admin looked at **Severance (2022)** and left it as it is.");
            await FedAsync("settled", "Result: an admin left it as it is");
        }

        private async Task ReplaceAsync()
        {
            var instance = Instance("Sonarr");
            var episode = Sonarr.Episodes[_series].Single(e => e.SeasonNumber == 1 && e.EpisodeNumber == 2);
            await SendAsync(FakeInteraction.Button($"{ReplaceRoutes.Go}:{new ReplaceState(instance.Id, _series, 1, 2, "audio", 0, 0).Id}"));
            await FedAsync("replaced", "asked to replace **Severance (2022) S1E2**\nWhy: audio problem\nResult: searching");

            Sonarr.Grab(_series, 1, episode.Id, "Severance.S01E02.1080p.WEB-DL-OTHER", "def456");
            await Flags.CheckAsync();
            Sonarr.NewFile(episode.Id);
            await Flags.CheckAsync();
            await FedAsync("replaced", "Why: audio problem\nResult: a new copy is in");
        }

        private async Task UpgradesAsync()
        {
            Radarr.ProfileDetails.AddRange(new[]
            {
                FakeArr.VideoProfile(Web, "WEBDL-1080p", 1080, "webdl"),
                FakeArr.VideoProfile(DiscProfile, "Remux-1080p", 1080, "bluray", "remux"),
                FakeArr.VideoProfile(UhdProfile, "Remux-2160p", 2160, "bluray", "remux")
            });
            Radarr.Catalog.Add(new MediaLookupResult { TmdbId = 949, Title = "Heat", Year = 1995 });
            var movies = Radarr.Catalog.Where(m => m.LibraryId == null).Take(3).ToList();
            movies.ForEach(m =>
            {
                m.LibraryId = 700 + movies.IndexOf(m);
                m.HasFile = true;
                Radarr.ProfileOf[m.LibraryId.Value] = Web;
            });
            var names = movies.Select(m => Titles.WithYear(m.Title, m.Year)).ToList();

            await UpgradeAsync(movies[0], isBigger: false);
            await FedAsync("upgrade, no approval", $"asked to upgrade **{names[0]}**\nWhy: has 1080p WEB-DL, wants 1080p Remux\nResult: searching");

            await UpgradeAsync(movies[1], isBigger: true);
            await FedAsync("upgrade approved", $"asked to upgrade **{names[1]}**\nWhy: has 1080p WEB-DL, wants 4K Remux\nResult: waiting for an admin");
            await AnswerAsync(UpgradeRoutes.Approve);
            await FedAsync("upgrade approved", "wants 4K Remux\nResult: approved by ");

            await UpgradeAsync(movies[2], isBigger: true);
            await AnswerAsync(UpgradeRoutes.Deny);
            await FedAsync("upgrade denied", $"asked to upgrade **{names[2]}**\nWhy: has 1080p WEB-DL, wants 4K Remux\nResult: denied by ");

            var asked = (await DevServer.GetOwnMessagesAsync(AdminChannel, MessagesRead)).Where(m => m.Content?.Contains("asked to ") == true).ToList();
            asked.Should().BeEmpty("the feed's cards are in the feed only");
        }

        private async Task UpgradeAsync(MediaLookupResult movie, bool isBigger)
        {
            var card = await SendAsync(FakeInteraction.SlashCommand(UpgradeRoutes.Command).WithOption(LibraryTitleOption.Name, $"{Instance("Radarr").Id}:{movie.LibraryId}"));

            if (isBigger)
            {
                card = await SendAsync(FakeInteraction.SelectMenu(card.SelectMenu.CustomId, card.SelectMenu.Options.Single(o => o.Label.StartsWith("4K")).Value));
            }

            var pressed = await SendAsync(FakeInteraction.Button(card.Buttons[0].CustomId));
            Log($"[upgrade] the member reads: \"{Flat(pressed.Content)}\"");
        }

        private async Task AnswerAsync(string route)
        {
            var waiting = (await DevServer.GetOwnMessagesAsync(AdminChannel, MessagesRead)).Where(m => m.Has(route)).MaxBy(m => m.Id);
            Log($"[approval] the admin channel's card, read back: \"{Flat(waiting.Content)}\" buttons {string.Join(", ", waiting.Labels)}");
            await AdminAsync(FakeInteraction.Button(waiting.CustomIds.Single(id => id.StartsWith(route + ":"))));
        }

        private void AddTheShow()
        {
            _series = Sonarr.AddToLibrary(Severance);
            Sonarr.Catalog.Single(c => c.TvdbId == Severance).Path = "/data/tv/Severance (2022)";
            Sonarr.Season(_series, 1, aired: 2, withFiles: 2);
            Sonarr.FilesOf[_series] = Sonarr.Episodes[_series].Where(e => e.SeasonNumber == 1)
                .Select(e => new LibraryFile(e.EpisodeFileId.Value, new JObject()) { SeasonNumber = 1, Path = $"/data/tv/{Folder}/e{e.EpisodeNumber}.mkv" }).ToList();
            var (first, second) = ($"{FakePlexServer.Tv}/{Folder}/e1.mkv", $"{FakePlexServer.Tv}/{Folder}/e2.mkv");
            Plex.Disk[first] = Plex.Disk[second] = true;
            Plex.Items.Add(new PlexItem("5", "Severance", 2022, new[] { $"tvdb://{Severance}" }) { Guid = "plex://show/severance" });
            Plex.Items.Add(new PlexItem("6", "Severance at Home", 2020, new[] { "tvdb://462015" }) { Guid = "plex://show/home" });
            (Plex.Under[first], Plex.Under[second]) = ("6", "5");
            Plex.Known[$"tvdb-{Severance}"] = Plex.Items[0];
        }

        private FakeInteraction Go(RepairReason reason) => FakeInteraction.Button($"{RepairRoutes.Go}:{new RepairState(Instance("Sonarr").Id, _series, null, null, reason, 0, 0).Id}");

        private async Task<InteractionReply> SendAsync(FakeInteraction interaction) =>
            (await Harness.SendAsync(interaction.By(_member.Id, _member.Username).InGuild(LiveDev.GuildId).InChannel(_channel))).LastReply;

        private Task<InteractionRun> AdminAsync(FakeInteraction interaction) =>
            Harness.SendAsync(interaction.By(DevServer.OwnerId, "owner").InGuild(LiveDev.GuildId).InChannel(AdminChannel));

        private async Task ToldAsync(string part, string said)
        {
            ChannelMessage told = null;

            for (var tries = 0; told == null && tries < Tries; tries++)
            {
                await Task.Delay(tries == 0 ? TimeSpan.Zero : TryEvery);
                told = (await DevServer.GetOwnMessagesAsync(_channel, MessagesRead)).Where(m => m.Content?.Contains(said) == true).MaxBy(m => m.Id);
            }

            Log($"[{part}] the member's channel, read back: \"{Flat(told?.Content)}\"");
            told.Should().NotBeNull($"the member is told \"{said}\"");
        }

        // The newest card, as Discord has it.
        private async Task FedAsync(string part, string says)
        {
            var card = Mocker.Resolve<IAdminFeedCardRepository>().All().MaxBy(c => c.Id);
            var message = await ((IMessageChannel)await _client.Rest.GetChannelAsync(AdminFeedChannel)).GetMessageAsync(ulong.Parse(card.MessageId));
            Log($"[{part}] the admins' feed, read back: \"{Flat(message.Content)}\"; silent {message.Flags?.HasFlag(MessageFlags.SuppressNotification)}");
            message.Content.Should().Contain(says).And.StartWith($"**{card.Who}** ");
            message.Flags.Should().HaveFlag(MessageFlags.SuppressNotification);
        }

        private static string Flat(string text) => text?.Replace("\n", " | ");

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
