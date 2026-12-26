using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using FluentAssertions;
using NLog;
using NUnit.Framework;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Audit;
using Requestarr.Core.Availability;
using Requestarr.Core.Backends;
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

namespace Requestarr.Core.Test.Availability
{
    // Live: the real dev bot in the dev Discord server and the dev stack's TEST Radarr (in the automated run, its lane's
    // own). Two movies are added to the test Radarr (the second stays, so Radarr still has movies once the first goes: an
    // empty answer closes nothing), a made-up imported member has an Available request for the first, and the test member
    // follows that request. The movie is then deleted from the test Radarr by hand, and the availability poll's
    // library check (the same check for every app) ends the record as removed. Read back: the record, the member told once
    // in their channel, the audit log. The member asking for the movie again makes a new request, theirs, sent to the test
    // Radarr (read back there). Removes the movies and the posts. Only the test accounts in DISCORD_TEST_MEMBERS. Never runs
    // in CI (ManualTest). Outside the automated run's lanes it needs the stack's Requestarr stopped:
    // docker\dev.ps1 reset-dev --stopped.
    [TestFixture]
    [ManualTest]
    public class LiveDeletedTitleFixture : DbTest
    {
        private const int Matrix = 603;
        private const int Arrival = 329865;

        // How many of the member's newest messages are read for the notice that a movie was removed.
        private const int RecentMessages = 5;

        [Test]
        public async Task a_movie_deleted_from_radarr_by_hand_ends_as_removed_and_is_requested_again()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.Token) || string.IsNullOrWhiteSpace(LiveDev.RadarrKey))
            {
                Assert.Ignore("DEV_DISCORD_BOT_TOKEN / RADARR_TEST_API_KEY not set");
            }

            UseRealHttp();
            var settings = new DiscordSettingsStore();
            settings.Set(LiveDev.Settings());
            var (host, gateway, dispatcher) = Build(settings);
            var radarr = Mocker.Resolve<IBackendService>().Default(ContentType.Movie);
            var api = Mocker.Resolve<IRadarrApi>();
            LiveLeftovers leftovers = null;
            var movies = new List<int>();

            try
            {
                await host.StartAsync(settings.Current);
                await host.WaitUntilReadyAsync(LiveDev.ReadyTimeout);

                var guild = host.Client.GetGuild(settings.Current.GuildId);
                var config = Mocker.Resolve<IGuildSetupService>().GetConfig();
                var adminChannel = ulong.Parse(config.AdminChannelId);

                // The only test account: it follows and asks again. Everyone else in the server is left alone.
                var member = LiveTestMembers.Pick(await (await host.Client.Rest.GetGuildAsync(guild.Id)).GetUsersAsync().FlattenAsync())[0];
                await Send(dispatcher, FakeInteraction.Button($"{AdminRoutes.Add}:{member.Id}").By(guild.OwnerId, "owner").InGuild(guild.Id).InChannel(adminChannel));
                await Send(dispatcher, FakeInteraction.SelectMenu($"{AdminRoutes.Access}:{member.Id}:movie", "auto").By(guild.OwnerId, "owner").InGuild(guild.Id).InChannel(adminChannel));
                var user = Mocker.Resolve<IUserManagementService>().FindByDiscordId(member.Id);
                var channel = ulong.Parse(user.PrivateChannelId);
                leftovers = new LiveLeftovers(gateway);
                await leftovers.NoteAsync(channel, adminChannel, ulong.Parse(config.MemberFeedChannelId));
                Log($"[setup] {member.Username} added with movie auto-approve");

                movies.Add(await AddMovieAsync(api, radarr, Arrival));
                var movieId = await AddMovieAsync(api, radarr, Matrix);
                movies.Add(movieId);
                var record = MadeUpRequest(radarr, movieId);
                Mocker.Resolve<IRequestSubscriberRepository>().Insert(new RequestSubscriber { RequestId = record.Id, UserId = user.Id, Added = DateTime.UtcNow });
                Log($"[setup] The Matrix is movie {movieId} in {radarr.Name}, Arrival movie {movies[0]}; a made-up member's Available request #{record.Id} for it, followed by {member.Username}");

                await api.DeleteItemAsync(radarr.Config, movieId);
                movies.Remove(movieId);
                Log($"[gone] The Matrix (movie {movieId}) deleted from {radarr.Name} by hand");
                await ReadBackGoneAsync(host, record, channel);
                await RequestAgainAsync(api, radarr, member, user, record, movies);
            }
            finally
            {
                await CleanUpAsync(api, radarr, movies, leftovers);
                await host.StopAsync();
                Log("[cleanup] bot disconnected (run docker/dev.ps1 reset-dev to restore the dev stack)");
            }
        }

        // A movie added to the test Radarr, after removing one an earlier run left.
        private async Task<int> AddMovieAsync(IRadarrApi api, BackendInstance radarr, int tmdbId)
        {
            foreach (var left in (await api.GetLibraryAsync(radarr.Config)).Where(t => t.TmdbId == tmdbId))
            {
                await api.DeleteItemAsync(radarr.Config, left.Id);
                Log($"[setup] {left.Title} left by an earlier run removed from {radarr.Name}");
            }

            var profile = BackendService.ResolveProfile(await api.GetQualityProfilesAsync(radarr.Config), "HD-1080p");
            return await api.AddMovieAsync(radarr.Config, await api.LookupTmdbAsync(radarr.Config, tmdbId), profile.Id, "/data/movies");
        }

        // Someone else's request for the movie, already Available: a made-up imported member's, in this run's database only.
        private Request MadeUpRequest(BackendInstance radarr, int movieId)
        {
            var owner = Mocker.Resolve<IRequestarrUserRepository>().Insert(new RequestarrUser { DisplayName = "made-up requester", Status = Requestarr.Core.Users.UserStatus.Imported, Added = DateTime.UtcNow });

            return Mocker.Resolve<IRequestRepository>().Insert(new Request
            {
                OwnerUserId = owner.Id, ContentType = ContentType.Movie, Title = "The Matrix", Year = 1999, TmdbId = Matrix, BackendId = radarr.Id,
                ExternalItemId = movieId, Status = RequestStatus.Available, Requested = DateTime.UtcNow
            });
        }

        // The availability poll's library check finds the movie gone from Radarr: the record ends as removed, the member
        // (a follower) is told once in their channel, and the audit log says why.
        private async Task ReadBackGoneAsync(DiscordClientHost host, Request record, ulong channel)
        {
            await Mocker.Resolve<AvailabilityService>().CheckAllAsync();
            var closed = Mocker.Resolve<IRequestRepository>().Get(record.Id);

            // Among the newest few: the member's welcome message may be moved below it meanwhile.
            var recent = await ((IMessageChannel)await host.Client.Rest.GetChannelAsync(channel)).GetMessagesAsync(RecentMessages).FlattenAsync();
            var told = recent.Where(m => m.Content.Contains(DiscordText.RequestRemovedStatus(closed))).ToList();
            var audit = Mocker.Resolve<IAuditRepository>().All().Where(a => a.Action == RequestService.RemovedAction).Select(a => a.Detail).ToList();
            Log($"[gone] request #{record.Id}, read back: {closed.Status}; the member's channel, read back: {string.Join(" // ", told.Select(m => $"\"{m.Content.Replace("\n", " | ")}\""))}; audit log: {string.Join(" // ", audit)}");
            closed.Status.Should().Be(RequestStatus.Removed);
            told.Should().ContainSingle("they're told once").Which.Content.Should().Contain(DiscordText.FinalRemoved);
            audit.Should().ContainSingle().Which.Should().Contain("outside Requestarr");
        }

        // The member asks for the movie again: a new request, theirs, sent to Radarr (movie auto-approve), read back there.
        // Its movie in Radarr goes on the cleanup's list before anything is checked, so a failed check still removes it.
        private async Task RequestAgainAsync(IRadarrApi api, BackendInstance radarr, IGuildUser member, RequestarrUser user, Request record, List<int> movies)
        {
            var caller = new RequestCaller(user, false, Actor.Discord(member.Id, member.Username, user.Id), member.Username);
            var result = await Mocker.Resolve<IRequestService>().RequestAsync(caller, ContentType.Movie, Matrix);
            var movie = (await api.GetLibraryAsync(radarr.Config)).FirstOrDefault(t => t.TmdbId == Matrix);

            if (movie != null)
            {
                movies.Add(movie.Id);
            }

            Log($"[gone] requested again -> \"{result.Message?.Replace("\n", " | ")}\"; request #{result.Request?.Id} {result.Request?.Status}, owned by the member {result.Request?.OwnerUserId == user.Id}; {radarr.Name}, read back: {(movie == null ? "not there" : $"movie {movie.Id}")}");
            result.Request.Id.Should().NotBe(record.Id);
            result.Request.Status.Should().Be(RequestStatus.Approved);
            result.Request.OwnerUserId.Should().Be(user.Id);
            movie.Should().NotBeNull();
        }

        // Each movie and its files leave the test Radarr, and every post this check made goes.
        private async Task CleanUpAsync(IRadarrApi api, BackendInstance radarr, List<int> movies, LiveLeftovers leftovers)
        {
            try
            {
                foreach (var movie in movies)
                {
                    await api.DeleteItemAsync(radarr.Config, movie);
                    Log($"[cleanup] movie {movie} and its files removed from {radarr.Name}");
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
            Mocker.SetConstant<IRadarrApi>(Mocker.Resolve<RadarrApi>());
            Mocker.SetConstant<ISonarrApi>(Mocker.Resolve<SonarrApi>());
            Mocker.SetConstant<IBackendService>(Mocker.Resolve<BackendService>());
            Mocker.Resolve<IBackendService>().SyncFromProvisioning(new BackendsProvisioning
            {
                Radarr = new List<BackendInstanceProvisioning>
                {
                    new() { Name = "Radarr (test)", Url = LiveDev.RadarrUrl, ApiKey = LiveDev.RadarrKey, DefaultAccess = "approval", QualityProfile = "HD-1080p", RootFolder = "/data/movies", Default = true }
                }
            });
            Mocker.Resolve<IBackendService>().CheckAllAsync().GetAwaiter().GetResult();
            Mocker.SetConstant<ITmdbSettingsStore>(new TmdbSettingsStore());
            Mocker.SetConstant<IMetadataService>(Mocker.Resolve<MetadataService>());
            Mocker.SetConstant<IMediaServerConnections>(new Requestarr.Core.Test.Discord.Harness.FakeMediaServers());
            Mocker.SetConstant<IOutageRepository>(Mocker.Resolve<OutageRepository>());
            Mocker.SetConstant<Requestarr.Core.Access.IAccessRequestRepository>(Mocker.Resolve<Requestarr.Core.Access.AccessRequestRepository>());
            Mocker.SetConstant<Requestarr.Core.Access.IWelcomeGuardRepository>(Mocker.Resolve<Requestarr.Core.Access.WelcomeGuardRepository>());

            IGuildSetupService guildSetup = null;
            IUserManagementService users = null;
            IPanelService panels = null;
            Requestarr.Core.Admin.IAdminCards adminCards = null;
            var host = new DiscordClientHost(settings,
                new Lazy<IInteractionDispatcher>(() => null),
                new Lazy<IGuildSetupService>(() => guildSetup),
                new Lazy<IUserManagementService>(() => users),
                new Lazy<IPanelService>(() => panels),
                new Lazy<Requestarr.Core.Admin.IAdminCards>(() => adminCards),
                new Lazy<Requestarr.Core.Access.IAccessRequestService>(() => null),
                new Lazy<Requestarr.Core.Settings.IDiscordServerChoice>(() => null),
                new Lazy<IDiscordAdmins>(() => null),
                new Lazy<Requestarr.Core.Subtitles.ISubtitleConnection>(() => null),
                Mocker.Resolve<IEventAggregator>(),
                LogManager.GetLogger("LiveDiscord"));

            var gateway = new DiscordNetGateway(host, settings);
            Mocker.SetConstant<IDiscordClientHost>(host);
            Mocker.SetConstant<IDiscordGuildGateway>(gateway);
            guildSetup = Mocker.Resolve<GuildSetupService>();
            Mocker.SetConstant(guildSetup);
            Mocker.SetConstant<IRequestFeed>(Mocker.Resolve<RequestFeed>());
            adminCards = Mocker.Resolve<Requestarr.Core.Admin.AdminCards>();
            Mocker.SetConstant(adminCards);
            Mocker.SetConstant<ICallerResolver>(Mocker.Resolve<CallerResolver>());
            Mocker.SetConstant<Requestarr.Core.Admin.IAdminQueue>(new Requestarr.Core.Admin.AdminQueue(new Requestarr.Core.Admin.IAdminQueueSource[] { Mocker.Resolve<Requestarr.Core.Admin.PendingRequestsSource>() }));
            Mocker.SetConstant<IConnectionMonitor>(Mocker.Resolve<ConnectionMonitor>());
            panels = Mocker.Resolve<PanelService>();
            Mocker.SetConstant(panels);
            users = Mocker.Resolve<UserManagementService>();
            Mocker.SetConstant(users);
            Mocker.SetConstant<IRequestService>(Mocker.Resolve<RequestService>());

            var handlers = new IInteractionHandler[] { Mocker.Resolve<AdminConsoleHandler>() };
            return (host, gateway, new InteractionDispatcher(handlers, LogManager.GetLogger("LiveDiscord")));
        }

        private static async Task Send(InteractionDispatcher dispatcher, FakeInteraction interaction)
        {
            var built = interaction.Build();
            await dispatcher.DispatchAsync(built, new RecordingResponder(null, built.ChannelId, built.MessageId, false));
        }

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
