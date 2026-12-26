using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using FluentAssertions;
using Moq;
using NLog;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Events;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Access;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Portal;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.MediaServers
{
    // The live Plex sharing checks' common run, with the real bot in the dev server: Plex connected (each check its own
    // way), the test member onboarded (movies needing approval, TV automatic, music off), asking to link a Plex account
    // from their panel's form, and the portal approving it. The account then has exactly the movie and TV libraries, and
    // the member's channel and the admin channel say so. TV turned off leaves only movies; suspending ends the share and
    // restoring shares again; removing ends it and keeps the link. What the account has is read back after each step,
    // each check its own way. Needs the stack's Requestarr stopped (it uses the dev bot) and the dev stack's Plex up.
    public abstract class LivePlexSharingCheck : DbTest
    {
        protected static readonly Actor Admin = Actor.Web("qa-checks");

        protected static readonly string[] MovieAndTv = { "Movies", "TV Shows", "Anime" };
        protected static readonly string[] MoviesOnly = { "Movies" };

        // The Plex account the member links, and how it's named in the log.
        protected abstract string Account { get; }
        protected abstract string AccountInLog { get; }

        // Why the check can't run here, or null.
        protected abstract Task<string> NotReadyAsync();

        // Plex connected and its libraries mapped, for the services Start resolves.
        protected abstract void ConnectPlex();

        // The libraries the account has now, empty for none; expected (null for none) lets a check wait for it.
        protected abstract Task<IReadOnlyList<string>> LibrariesAsync(string step, IReadOnlyCollection<string> expected);

        // Every share and invite the check made ended.
        protected abstract Task CleanUpAsync();

        protected async Task RunCheckAsync()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.Token))
            {
                Assert.Ignore("DEV_DISCORD_BOT_TOKEN not set");
            }

            if (await NotReadyAsync() is { } why)
            {
                Assert.Ignore(why);
            }

            var live = Start();
            LiveLeftovers leftovers = null;

            try
            {
                await CleanUpAsync();
                await live.Host.StartAsync(live.Settings.Current);
                await live.Host.WaitUntilReadyAsync(LiveDev.ReadyTimeout);
                leftovers = new LiveLeftovers(live.Gateway);
                await leftovers.NoteAsync(live.AdminChannel);
                await Run(live);
            }
            finally
            {
                await CleanUpAsync();

                if (leftovers != null)
                {
                    var (removed, left) = await leftovers.RemoveAsync();
                    Log($"[cleanup] shares ended; {removed} admin channel posts removed, {left} left");
                }

                await live.Host.StopAsync();
                Log("[cleanup] bot disconnected (run docker\\dev.ps1 -Stack dev up to restore the dev stack)");
            }
        }

        private async Task Run(Live live)
        {
            var guild = live.Host.Client.GetGuild(live.Settings.Current.GuildId);
            var member = LiveTestMembers.Pick(await (await live.Host.Client.Rest.GetGuildAsync(guild.Id)).GetUsersAsync().FlattenAsync()).First();
            var people = Mocker.Resolve<PortalMemberActions>();
            Log($"[member] test member: {member.Username}");

            var access = new Dictionary<ContentType, AccessState> { [ContentType.Movie] = AccessState.NeedsApproval, [ContentType.Tv] = AccessState.AutoApprove, [ContentType.Music] = AccessState.Off };
            var added = await live.Users.AddAsync(member.Id, access, Admin);
            added.Success.Should().BeTrue(added.Message);
            var user = live.Users.FindByDiscordId(member.Id);
            var channel = ulong.Parse(user.PrivateChannelId);

            try
            {
                // 1. Link request and approval: the invite goes out for exactly the libraries their access allows.
                var asked = await live.Users.RequestMediaServerAccessAsync(user, member.Id, MediaServerProvider.Plex, Account);
                var request = Mocker.Resolve<IMediaServerAccessRequestRepository>().GetPendingForUser(user.Id).Single();
                var approved = await people.DecideMediaLinkAsync(request.Id, true, Admin);
                var shared = await LibrariesAsync("[invite]", MovieAndTv);
                var told = await Latest(live, channel, "invite sent");
                var noted = await Latest(live, live.AdminChannel, "invite sent");
                Log($"[invite] asked: {Hidden(asked.Message)} | approved: {Hidden(approved.Message)} | {AccountInLog} has: {Describe(shared)}");
                Log($"[invite] their channel, read back: \"{Hidden(told)}\" | the admin channel: \"{Hidden(noted)}\"");
                Stored("[invite]", user.Id);
                shared.Should().BeEquivalentTo(MovieAndTv);
                told.Should().Contain(Account).And.Contain("Accept it in Plex");
                noted.Should().Contain(Account);

                // 2. TV turned off: only movies stay shared, on the same share.
                var changed = people.ChangeAccess(user.Id, new[] { new MemberAccessChange(ContentType.Tv, AccessState.Off) }, Admin);
                shared = await LibrariesAsync("[access]", MoviesOnly);
                Log($"[access] TV off: {changed.Message} | {AccountInLog} has: {Describe(shared)}");
                Stored("[access]", user.Id);
                shared.Should().BeEquivalentTo(MoviesOnly);

                // 3. Suspended: nothing shared; restored: shared again (a new invite they accept).
                await people.SuspendAsync(user.Id, Admin);
                var whileSuspended = await LibrariesAsync("[suspend]", null);
                await people.UnsuspendAsync(user.Id, Admin);
                var restored = await LibrariesAsync("[suspend]", MoviesOnly);
                Log($"[suspend] while suspended, {AccountInLog} has: {Describe(whileSuspended)} | restored: {Describe(restored)}");
                Stored("[suspend]", user.Id);
                whileSuspended.Should().BeEmpty();
                restored.Should().BeEquivalentTo(MoviesOnly);
            }
            finally
            {
                // 4. Removed: nothing shared, and the link is kept in their history.
                await people.RemoveAsync(user.Id, Admin);
                var afterRemoval = await LibrariesAsync("[remove]", null);
                var account = Mocker.Resolve<IMediaServerAccountRepository>().Find(user.Id, MediaServerProvider.Plex);
                Log($"[remove] {AccountInLog} has: {Describe(afterRemoval)} | the link kept: {(account == null ? "none" : "yes")} ({account?.ShareStatus})");
                afterRemoval.Should().BeEmpty();
                account.Should().NotBeNull();
                account.ShareStatus.Should().Be(ShareStatus.Revoked);
            }
        }

        // What Requestarr keeps about the share, for the log: whether it has the share's id, what it shares, any error.
        private void Stored(string step, int userId)
        {
            var account = Mocker.Resolve<IMediaServerAccountRepository>().Find(userId, MediaServerProvider.Plex);
            Log($"{step} stored: {account?.ShareStatus}, share id {(account?.RemoteShareId == null ? "none" : "kept")}, sharing {Describe(account?.SharedLibraries ?? new List<string>())}, error: {(string.IsNullOrEmpty(account?.ShareError) ? "none" : Hidden(account.ShareError))}");
        }

        // The account's name, wherever it shows in a line for the log.
        private string Hidden(string line) => (line ?? string.Empty).Replace(Account, AccountInLog, StringComparison.OrdinalIgnoreCase);

        protected sealed record Live(DiscordSettingsStore Settings, DiscordClientHost Host, IUserManagementService Users, IDiscordGuildGateway Gateway, IGuildSetupService GuildSetup)
        {
            public ulong AdminChannel => ulong.Parse(GuildSetup.GetConfig().AdminChannelId);
        }

        // The services as the app has them, over a real database and the real bot (as LivePortalActionsFixture builds
        // them), with Plex connected. Changes reach the sharing as the app's events do.
        private Live Start()
        {
            UseRealHttp();
            var settings = new DiscordSettingsStore();
            settings.Set(LiveDev.Settings());
            Mocker.SetConstant<IDiscordSettingsStore>(settings);
            UseRealRepositories();
            Mocker.SetConstant<IBackendService>(Mocker.Resolve<BackendService>());
            var connected = new FakeMediaServers();
            connected.Servers.Add(MediaServerProvider.Plex);
            Mocker.SetConstant<IMediaServerConnections>(connected);
            ConnectPlex();

            IGuildSetupService guildSetup = null;
            IUserManagementService users = null;
            IPanelService panels = null;
            IAccessRequestService access = null;
            Requestarr.Core.Admin.IAdminCards adminCards = null;
            var host = new DiscordClientHost(settings,
                new Lazy<IInteractionDispatcher>(() => null),
                new Lazy<IGuildSetupService>(() => guildSetup),
                new Lazy<IUserManagementService>(() => users),
                new Lazy<IPanelService>(() => panels),
                new Lazy<Requestarr.Core.Admin.IAdminCards>(() => adminCards),
                new Lazy<IAccessRequestService>(() => access),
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
            Mocker.SetConstant<Requestarr.Core.Requests.IRequestFeed>(Mocker.Resolve<Requestarr.Core.Requests.RequestFeed>());
            adminCards = Mocker.Resolve<Requestarr.Core.Admin.AdminCards>();
            Mocker.SetConstant(adminCards);
            Mocker.SetConstant<ICallerResolver>(Mocker.Resolve<CallerResolver>());
            Mocker.SetConstant<Requestarr.Core.Admin.IAdminQueue>(new Requestarr.Core.Admin.AdminQueue(new Requestarr.Core.Admin.IAdminQueueSource[] { Mocker.Resolve<Requestarr.Core.Admin.PendingRequestsSource>(), Mocker.Resolve<Requestarr.Core.Admin.TroubleSource>() }));
            Mocker.SetConstant<IConnectionMonitor>(Mocker.Resolve<ConnectionMonitor>());
            panels = Mocker.Resolve<PanelService>();
            Mocker.SetConstant(panels);
            users = Mocker.Resolve<UserManagementService>();
            Mocker.SetConstant(users);
            Mocker.SetConstant<Requestarr.Core.Requests.IRequestService>(Mocker.Resolve<Requestarr.Core.Requests.RequestService>());
            access = Mocker.Resolve<AccessRequestService>();
            Mocker.SetConstant(access);
            ForwardToSharing(Mocker.Resolve<MediaServerSharing>());

            return new Live(settings, host, users, gateway, guildSetup);
        }

        // The connected Plex, given to the sharing as the app's media server factory gives it.
        protected void UsePlex(Plex plex, MediaServerDefinition definition)
        {
            plex.Definition = definition;
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition> { definition });
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.GetInstance(definition)).Returns(plex);
        }

        // The changes the sharing follows, handed to it when they're published, one at a time: nothing to let settle.
        private void ForwardToSharing(MediaServerSharing sharing)
        {
            sharing.QuietPeriod = TimeSpan.Zero;
            var events = Mocker.GetMock<IEventAggregator>();
            events.Setup(e => e.PublishEvent(It.IsAny<ModelEvent<UserMediaAccess>>())).Callback<ModelEvent<UserMediaAccess>>(sharing.HandleAsync);
            events.Setup(e => e.PublishEvent(It.IsAny<ModelEvent<RequestarrUser>>())).Callback<ModelEvent<RequestarrUser>>(sharing.HandleAsync);
            events.Setup(e => e.PublishEvent(It.IsAny<MediaServerLinkedEvent>())).Callback<MediaServerLinkedEvent>(sharing.HandleAsync);
        }

        private void UseRealRepositories()
        {
            Mocker.SetConstant<IRequestarrUserRepository>(Mocker.Resolve<RequestarrUserRepository>());
            Mocker.SetConstant<IUserIdentityRepository>(Mocker.Resolve<UserIdentityRepository>());
            Mocker.SetConstant<IUserMediaAccessRepository>(Mocker.Resolve<UserMediaAccessRepository>());
            Mocker.SetConstant<IMediaServerAccountRepository>(Mocker.Resolve<MediaServerAccountRepository>());
            Mocker.SetConstant<IMediaServerAccessRequestRepository>(Mocker.Resolve<MediaServerAccessRequestRepository>());
            Mocker.SetConstant<IAuditRepository>(Mocker.Resolve<AuditRepository>());
            Mocker.SetConstant<IAuditService>(Mocker.Resolve<AuditService>());
            Mocker.SetConstant<IDiscordGuildConfigRepository>(Mocker.Resolve<DiscordGuildConfigRepository>());
            Mocker.SetConstant<IBackendRepository>(Mocker.Resolve<BackendRepository>());
            Mocker.SetConstant<Requestarr.Core.Requests.IRequestRepository>(Mocker.Resolve<Requestarr.Core.Requests.RequestRepository>());
            Mocker.SetConstant<Requestarr.Core.Requests.IRequestSubscriberRepository>(Mocker.Resolve<Requestarr.Core.Requests.RequestSubscriberRepository>());
            Mocker.SetConstant<IOutageRepository>(Mocker.Resolve<OutageRepository>());
            Mocker.SetConstant<IAccessRequestRepository>(Mocker.Resolve<AccessRequestRepository>());
            Mocker.SetConstant<IWelcomeGuardRepository>(Mocker.Resolve<WelcomeGuardRepository>());
        }

        protected static ContentType? TypeOf(string plexType) => plexType switch
        {
            "movie" => ContentType.Movie,
            "show" => ContentType.Tv,
            "artist" => ContentType.Music,
            _ => null
        };

        protected static string Describe(IReadOnlyCollection<string> libraries) =>
            libraries.Count == 0 ? "none" : string.Join(", ", libraries);

        // The bot's newest message in the channel that mentions the words.
        private static async Task<string> Latest(Live live, ulong channel, string mentioning)
        {
            var messages = await ((IMessageChannel)await live.Host.Client.Rest.GetChannelAsync(channel)).GetMessagesAsync(10).FlattenAsync();
            return messages.Where(m => m.Author.Id == live.Host.Client.CurrentUser.Id).Select(m => m.Content.Replace("\n", " | ")).FirstOrDefault(w => w.Contains(mentioning, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
        }

        protected static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
