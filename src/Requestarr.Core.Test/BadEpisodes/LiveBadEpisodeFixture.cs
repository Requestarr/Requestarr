using System;
using System.Collections.Generic;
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
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Handlers;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Metadata;
using Requestarr.Core.Provisioning;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.BadEpisodes
{
    // Live: the real dev bot in the dev Discord server and the dev stack's TEST Sonarr (in the automated run, its lane's
    // own). Severance is added to the test Sonarr and dev.ps1 fake-download's helper imports season 1. A made-up member
    // has a request for it, so the test member flagging S01E01 with /bad-episode becomes a follower. Read back: the file
    // is gone from Sonarr, and its blocklist stays empty because the fake import has no grab to mark failed, which the
    // message says. Also the episode search Sonarr ran, the member's message and the admin feed's card from Discord, and
    // the audit log. Then the search's outcome told to both: the test Sonarr has no indexers, so no other version is
    // found. Then Unfollow. Removes the show, any blocklist entry for it and the posts. Only the test accounts in
    // DISCORD_TEST_MEMBERS. Never runs in CI (ManualTest). Outside the automated run's lanes it needs the stack's
    // Requestarr stopped: docker\dev.ps1 reset-dev --stopped.
    [TestFixture]
    [ManualTest]
    public class LiveBadEpisodeFixture : DbTest
    {
        private const int Severance = 371980;
        private const int Season = 1;
        private const int Episode = 1;

        // How long Sonarr's episode search is waited for, and how often it's asked.
        private const int SearchChecks = 60;
        private static readonly TimeSpan SearchCheckEvery = TimeSpan.FromSeconds(2);

        [Test]
        public async Task a_flagged_episode_is_dropped_searched_for_and_told()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.Token) || string.IsNullOrWhiteSpace(LiveDev.SonarrKey))
            {
                Assert.Ignore("DEV_DISCORD_BOT_TOKEN / SONARR_TEST_API_KEY not set");
            }

            UseRealHttp();
            var settings = new DiscordSettingsStore();
            settings.Set(LiveDev.Settings());
            var (host, gateway, dispatcher) = Build(settings);
            var sonarr = Mocker.Resolve<IBackendService>().Default(ContentType.Tv);
            var http = Mocker.Resolve<IHttpClient>();
            LiveLeftovers leftovers = null;
            int? seriesId = null;

            try
            {
                await host.StartAsync(settings.Current);
                await host.WaitUntilReadyAsync(LiveDev.ReadyTimeout);

                var guild = host.Client.GetGuild(settings.Current.GuildId);
                var config = Mocker.Resolve<IGuildSetupService>().GetConfig();
                var adminChannel = ulong.Parse(config.AdminChannelId);
                var feedChannel = ulong.Parse(config.FeedChannelId);

                // The only test account: it flags. Everyone else in the server is left alone.
                var member = LiveTestMembers.Pick(await (await host.Client.Rest.GetGuildAsync(guild.Id)).GetUsersAsync().FlattenAsync())[0];
                await Send(dispatcher, FakeInteraction.Button($"{AdminRoutes.Add}:{member.Id}").By(guild.OwnerId, "owner").InGuild(guild.Id).InChannel(adminChannel));
                await Send(dispatcher, FakeInteraction.SelectMenu($"{AdminRoutes.Access}:{member.Id}:tv", "auto").By(guild.OwnerId, "owner").InGuild(guild.Id).InChannel(adminChannel));
                var channel = ulong.Parse(Mocker.Resolve<IUserManagementService>().FindByDiscordId(member.Id).PrivateChannelId);
                leftovers = new LiveLeftovers(gateway);
                await leftovers.NoteAsync(channel, feedChannel);
                Log($"[setup] {member.Username} added with TV auto-approve");

                seriesId = await AddFakeDownloadedShowAsync(sonarr);
                var requested = MadeUpRequest(sonarr, seriesId.Value);
                var episode = (await Mocker.Resolve<ISonarrApi>().GetEpisodesAsync(sonarr.Config, seriesId.Value)).Single(e => e.SeasonNumber == Season && e.EpisodeNumber == Episode);
                Log($"[setup] Severance S01E01 in {sonarr.Name} with file {episode.EpisodeFileId}; a made-up member's request #{requested.Id} for the show");

                var flag = await FlagAsync(dispatcher, gateway, guild.Id, channel, member);
                await ReadBackFlagAsync(http, sonarr, host, flag, episode, channel, feedChannel);
                await ReadBackOutcomeAsync(http, sonarr, host, flag, channel, feedChannel);
                await UnfollowAsync(dispatcher, gateway, host, guild.Id, channel, member, flag, requested);
            }
            finally
            {
                await CleanUpAsync(http, sonarr, seriesId, leftovers);
                await host.StopAsync();
                Log("[cleanup] bot disconnected (run docker/dev.ps1 reset-dev to restore the dev stack)");
            }
        }

        // The show added to the test Sonarr with season 1, and season 1 made to look downloaded, as a real import does.
        private async Task<int> AddFakeDownloadedShowAsync(BackendInstance sonarr)
        {
            var api = Mocker.Resolve<ISonarrApi>();

            // An earlier run that stopped halfway may have left it there (outside the automated run's lanes, which start empty).
            foreach (var left in (await api.GetLibraryAsync(sonarr.Config)).Where(t => t.TvdbId == Severance))
            {
                await api.DeleteItemAsync(sonarr.Config, left.Id);
                Log($"[setup] Severance left by an earlier run removed from {sonarr.Name}");
            }

            var profile = BackendService.ResolveProfile(await api.GetQualityProfilesAsync(sonarr.Config), "HD-1080p");
            var series = await api.AddSeriesAsync(sonarr.Config, await api.LookupTvdbAsync(sonarr.Config, Severance), profile.Id, "/data/tv", "standard", new[] { Season }, false);

            LiveFakeDownload.Run("tv", "Severance", Season.ToString());
            return series;
        }

        // Someone else's request for the show: a made-up imported member's, in this run's database only.
        private Request MadeUpRequest(BackendInstance sonarr, int seriesId)
        {
            var owner = Mocker.Resolve<IRequestarrUserRepository>().Insert(new RequestarrUser { DisplayName = "made-up requester", Status = Requestarr.Core.Users.UserStatus.Imported, Added = DateTime.UtcNow });

            return Mocker.Resolve<IRequestRepository>().Insert(new Request
            {
                OwnerUserId = owner.Id, ContentType = ContentType.Tv, Title = "Severance", Year = 2022, TvdbId = Severance, BackendId = sonarr.Id,
                ExternalItemId = seriesId, Seasons = new List<int> { Season }, Status = RequestStatus.Available, Requested = DateTime.UtcNow
            });
        }

        // /bad-episode as the member in their channel, its answer posted as the bot (as Discord shows the command's reply).
        private async Task<EpisodeFlag> FlagAsync(InteractionDispatcher dispatcher, IDiscordGuildGateway gateway, ulong guild, ulong channel, IGuildUser member)
        {
            var show = (await Mocker.Resolve<IEpisodeFlagService>().FindShowsAsync("Severance")).Single();
            var message = await gateway.SendMessageAsync(channel, new InteractionReply { Content = "/bad-episode" });
            var responder = new RecordingResponder(null, channel, message, false);
            var command = FakeInteraction.SlashCommand(BadEpisodeRoutes.Command)
                .WithOption(BadEpisodeHandler.ShowOption, $"{show.Instance.Id}:{show.Title.Id}").WithOption(BadEpisodeHandler.SeasonOption, Season.ToString())
                .WithOption(BadEpisodeHandler.EpisodeOption, Episode.ToString()).WithOption(BadEpisodeHandler.ReasonOption, "picture")
                .By(member.Id, member.Username).InGuild(guild).InChannel(channel);

            await dispatcher.DispatchAsync(command.Build(), responder);
            await gateway.EditMessageAsync(channel, message, responder.LastReply);
            Log($"[flag] /bad-episode show {show.Label} season {Season} episode {Episode} reason picture -> {responder.LastReply.Content.Replace("\n", " | ")}");

            return Mocker.Resolve<IEpisodeFlagRepository>().All().Single();
        }

        private async Task ReadBackFlagAsync(IHttpClient http, BackendInstance sonarr, DiscordClientHost host, EpisodeFlag flag, EpisodeInfo episode, ulong channel, ulong feedChannel)
        {
            var files = (JArray)await Sonarr(http, sonarr, HttpMethod.Get, $"episodefile?seriesId={flag.SeriesId}");
            var blocked = Blocklist(await Sonarr(http, sonarr, HttpMethod.Get, $"blocklist?seriesIds={flag.SeriesId}&pageSize=50"));
            var search = await Sonarr(http, sonarr, HttpMethod.Get, $"command/{flag.SearchCommandId}");
            Log($"[flag] {sonarr.Name}, read back: file {episode.EpisodeFileId} {(files.Any(f => (int)f["id"] == episode.EpisodeFileId) ? "still there" : "gone")}; blocklist entries {blocked.Count}; command {flag.SearchCommandId} {search["name"]} {search["status"]} for episodes {search["body"]?["episodeIds"]?.ToString(Newtonsoft.Json.Formatting.None)}");
            files.Should().NotContain(f => (int)f["id"] == episode.EpisodeFileId);
            ((string)search["name"]).Should().Be("EpisodeSearch");
            search["body"]["episodeIds"].Select(i => (int)i).Should().Equal(episode.Id);

            // The fake import has no grab in Sonarr's history, so there's nothing to mark failed: nothing is blocked, and
            // the member is told so.
            flag.Block.Should().Be(BlockOutcome.NoRecord);
            blocked.Should().BeEmpty();

            var message = await Read(host, channel, flag.MessageId);
            var card = await Read(host, feedChannel, flag.FeedMessageId);
            Log($"[flag] {flag.Show}'s message, read back: \"{Lines(message)}\" buttons {string.Join(", ", Labels(message))}");
            Log($"[flag] feed card, read back: \"{Lines(card)}\"");
            message.Content.Should().StartWith(DiscordText.FlagHeader(FlagState.Searching)).And.Contain(DiscordText.FlagBlockLine(BlockOutcome.NoRecord, sonarr.Name))
                .And.EndWith(DiscordText.NowFollowing(flag.Show));
            Labels(message).Should().Equal(DiscordText.UnfollowLabel);
            card.Content.Should().Contain("**Bad episode flagged**").And.Contain(DiscordText.FlagHeader(FlagState.Searching));

            var audit = Mocker.Resolve<IAuditRepository>().All().Where(a => a.Action is "episode.flag" or "request.subscribe").Select(a => $"{a.Action}: {a.Detail}").ToList();
            Log($"[flag] audit log: {string.Join(" // ", audit)}");
            audit.Should().Contain(a => a.StartsWith("episode.flag:")).And.Contain(a => a.StartsWith("request.subscribe:"));
        }

        // The test Sonarr has no indexers: its search ends with nothing found, and the next check tells the member and
        // the admins.
        private async Task ReadBackOutcomeAsync(IHttpClient http, BackendInstance sonarr, DiscordClientHost host, EpisodeFlag flag, ulong channel, ulong feedChannel)
        {
            for (var i = 0; i < SearchChecks && (string)(await Sonarr(http, sonarr, HttpMethod.Get, $"command/{flag.SearchCommandId}"))["status"] is "queued" or "started"; i++)
            {
                await Task.Delay(SearchCheckEvery);
            }

            await Mocker.Resolve<IEpisodeFlagService>().CheckAsync();
            var now = Mocker.Resolve<IEpisodeFlagRepository>().Get(flag.Id);
            var message = await Read(host, channel, now.MessageId);
            var card = await Read(host, feedChannel, now.FeedMessageId);
            Log($"[outcome] flag {now.State}; the member's message, read back: \"{Lines(message)}\"");
            Log($"[outcome] feed card, read back: \"{Lines(card)}\"");
            now.State.Should().Be(FlagState.NotFound);
            message.Content.Should().Contain(DiscordText.FlagHeader(FlagState.NotFound)).And.Contain(DiscordText.FlagStatus(FlagState.NotFound, sonarr.Name, (int)EpisodeFlagService.GiveUpAfter.TotalDays));
            card.Content.Should().Contain(DiscordText.FlagHeader(FlagState.NotFound));
        }

        private async Task UnfollowAsync(InteractionDispatcher dispatcher, IDiscordGuildGateway gateway, DiscordClientHost host, ulong guild, ulong channel, IGuildUser member, EpisodeFlag flag, Request requested)
        {
            var current = Mocker.Resolve<IEpisodeFlagRepository>().Get(flag.Id);
            var messageId = ulong.Parse(current.MessageId);
            var responder = new RecordingResponder(null, channel, messageId, false);
            await dispatcher.DispatchAsync(FakeInteraction.Button($"{BadEpisodeRoutes.Unfollow}:{flag.Id}").By(member.Id, member.Username).InGuild(guild).InChannel(channel).OnMessage(messageId).Build(), responder);
            await gateway.EditMessageAsync(channel, messageId, responder.Replies.First());

            var message = await Read(host, channel, current.MessageId);
            var followers = Mocker.Resolve<IRequestSubscriberRepository>().ForRequest(requested.Id).Count;
            Log($"[follow] Unfollow -> \"{responder.LastReply.Content}\"; the message, read back: \"{Lines(message)}\" buttons {Labels(message).Count}; followers of request #{requested.Id}: {followers}");
            followers.Should().Be(0);
            Labels(message).Should().BeEmpty();
            responder.LastReply.Content.Should().Be(DiscordText.NoLongerFollowing(flag.Show));
        }

        // The show and its files leave the test Sonarr, with any blocklist entry for it, and every post this check made goes.
        private async Task CleanUpAsync(IHttpClient http, BackendInstance sonarr, int? seriesId, LiveLeftovers leftovers)
        {
            try
            {
                if (seriesId is { } series)
                {
                    var blocked = Blocklist(await Sonarr(http, sonarr, HttpMethod.Get, $"blocklist?seriesIds={series}&pageSize=50"));

                    foreach (var entry in blocked)
                    {
                        await Sonarr(http, sonarr, HttpMethod.Delete, $"blocklist/{entry}");
                    }

                    await Mocker.Resolve<ISonarrApi>().DeleteItemAsync(sonarr.Config, series);
                    Log($"[cleanup] Severance and its files removed from {sonarr.Name}; blocklist entries removed: {blocked.Count}");
                }

                if (leftovers != null)
                {
                    var (removed, left) = await leftovers.RemoveAsync();
                    Log($"[cleanup] posts removed: {removed}; left: {left}");
                }
            }
            catch (Exception ex)
            {
                Log($"[cleanup] failed: {ex.Message}");
                throw;
            }
        }

        private (DiscordClientHost Host, IDiscordGuildGateway Gateway, InteractionDispatcher Dispatcher) Build(DiscordSettingsStore settings)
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
            Mocker.SetConstant<Requestarr.Core.Removals.IRemovalProposalRepository>(Mocker.Resolve<Requestarr.Core.Removals.RemovalProposalRepository>());
            Mocker.SetConstant<Requestarr.Core.Removals.IRemovalFlagRepository>(Mocker.Resolve<Requestarr.Core.Removals.RemovalFlagRepository>());
            Mocker.SetConstant<Requestarr.Core.Removals.IRemovalPromptRepository>(Mocker.Resolve<Requestarr.Core.Removals.RemovalPromptRepository>());
            Mocker.SetConstant<IEpisodeFlagRepository>(Mocker.Resolve<EpisodeFlagRepository>());
            Mocker.SetConstant<IRadarrApi>(Mocker.Resolve<RadarrApi>());
            Mocker.SetConstant<ISonarrApi>(Mocker.Resolve<SonarrApi>());
            Mocker.SetConstant<IBackendService>(Mocker.Resolve<BackendService>());
            Mocker.Resolve<IBackendService>().SyncFromProvisioning(new BackendsProvisioning
            {
                Sonarr = new List<BackendInstanceProvisioning>
                {
                    new() { Name = "Sonarr (test)", Url = LiveDev.SonarrUrl, ApiKey = LiveDev.SonarrKey, DefaultAccess = "approval", QualityProfile = "HD-1080p", RootFolder = "/data/tv", SeriesType = "standard", Default = true }
                }
            });
            Mocker.Resolve<IBackendService>().CheckAllAsync().GetAwaiter().GetResult();
            Mocker.SetConstant<ITmdbSettingsStore>(new TmdbSettingsStore());
            Mocker.SetConstant<IMetadataService>(Mocker.Resolve<MetadataService>());
            Mocker.SetConstant<IMediaServerConnections>(new MediaServerConnections());
            Mocker.SetConstant<IOutageRepository>(Mocker.Resolve<OutageRepository>());
            Mocker.SetConstant<Requestarr.Core.Access.IAccessRequestRepository>(Mocker.Resolve<Requestarr.Core.Access.AccessRequestRepository>());
            Mocker.SetConstant<Requestarr.Core.Access.IWelcomeGuardRepository>(Mocker.Resolve<Requestarr.Core.Access.WelcomeGuardRepository>());

            IGuildSetupService guildSetup = null;
            IUserManagementService users = null;
            IPanelService panels = null;
            IRequestFeed feed = null;
            var host = new DiscordClientHost(settings,
                new Lazy<IInteractionDispatcher>(() => null),
                new Lazy<IGuildSetupService>(() => guildSetup),
                new Lazy<IUserManagementService>(() => users),
                new Lazy<IPanelService>(() => panels),
                new Lazy<IRequestFeed>(() => feed),
                new Lazy<Requestarr.Core.Access.IAccessRequestService>(() => null),
                new Lazy<Requestarr.Core.Settings.IDiscordServerChoice>(() => null),
                new Lazy<IDiscordAdmins>(() => null),
                Mocker.Resolve<IEventAggregator>(),
                LogManager.GetLogger("LiveDiscord"));

            var gateway = new DiscordNetGateway(host, settings);
            Mocker.SetConstant<IDiscordClientHost>(host);
            Mocker.SetConstant<IDiscordGuildGateway>(gateway);
            guildSetup = Mocker.Resolve<GuildSetupService>();
            Mocker.SetConstant(guildSetup);
            feed = Mocker.Resolve<RequestFeed>();
            Mocker.SetConstant(feed);
            Mocker.SetConstant<ICallerResolver>(Mocker.Resolve<CallerResolver>());
            Mocker.SetConstant<Requestarr.Core.Admin.IAdminQueue>(new Requestarr.Core.Admin.AdminQueue(new Requestarr.Core.Admin.IAdminQueueSource[] { Mocker.Resolve<Requestarr.Core.Admin.PendingRequestsSource>() }));
            Mocker.SetConstant<IConnectionMonitor>(Mocker.Resolve<ConnectionMonitor>());
            panels = Mocker.Resolve<PanelService>();
            Mocker.SetConstant(panels);
            users = Mocker.Resolve<UserManagementService>();
            Mocker.SetConstant(users);
            Mocker.SetConstant<IRequestService>(Mocker.Resolve<RequestService>());
            Mocker.SetConstant<IEpisodeFlagService>(Mocker.Resolve<EpisodeFlagService>());

            var handlers = new IInteractionHandler[] { Mocker.Resolve<AdminConsoleHandler>(), Mocker.Resolve<BadEpisodeHandler>() };
            return (host, gateway, new InteractionDispatcher(handlers, LogManager.GetLogger("LiveDiscord")));
        }

        private static async Task<JToken> Sonarr(IHttpClient http, BackendInstance sonarr, HttpMethod method, string resource)
        {
            var request = new HttpRequestBuilder($"{sonarr.Config.Url}/api/v3/{resource}").SetHeader("X-Api-Key", sonarr.Config.ApiKey).Build();
            request.Method = method;
            var content = (await http.ExecuteAsync(request)).Content;

            return string.IsNullOrWhiteSpace(content) ? null : JToken.Parse(content);
        }

        private static List<int> Blocklist(JToken page) => page?["records"]?.Select(r => (int)r["id"]).ToList() ?? new List<int>();

        private static async Task<IMessage> Read(DiscordClientHost host, ulong channel, string messageId) =>
            await ((IMessageChannel)await host.Client.Rest.GetChannelAsync(channel)).GetMessageAsync(ulong.Parse(messageId));

        private static string Lines(IMessage message) => message.Content.Replace("\n", " | ");

        private static List<string> Labels(IMessage message) =>
            message.Components.OfType<ActionRowComponent>().SelectMany(r => r.Components).OfType<ButtonComponent>().Select(b => b.Label).ToList();

        private static async Task Send(InteractionDispatcher dispatcher, FakeInteraction interaction)
        {
            var built = interaction.Build();
            await dispatcher.DispatchAsync(built, new RecordingResponder(null, built.ChannelId, built.MessageId, false));
        }

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
