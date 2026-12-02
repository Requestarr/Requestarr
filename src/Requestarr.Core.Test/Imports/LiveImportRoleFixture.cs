using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Messaging.Commands;
using Requestarr.Core.Audit;
using Requestarr.Core.Availability;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Imports;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;
using UserStatus = Requestarr.Core.Users.UserStatus;

namespace Requestarr.Core.Test.Imports
{
    // Live: a role of the original server imported, read through the dev bot's import-only connection to it. The role
    // chosen is the smallest one holding both someone who asked for something in the chosen channel and someone who
    // didn't. Its members are previewed alone, then with that channel, then imported twice: each comes in once, as
    // imported and not onboarded, the second import adds nobody, and nothing in Discord is created, posted or sent. The
    // import is written to the check's own database, so the dev stack's data is never touched; the original server is
    // only read.
    //   set -a; . docker/secrets.env; set +a
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveImportRoleFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LiveImportRoleFixture : DbTest
    {
        private DiscordSocketClient _client;
        private Mock<IDiscordGuildGateway> _gateway;
        private ImportService _import;

        [Test]
        public async Task a_roles_members_come_in_once_as_imported_and_nothing_is_posted()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.Token))
            {
                Assert.Ignore("DEV_DISCORD_BOT_TOKEN not set");
            }

            try
            {
                await ConnectAsync();
                UseServices();
                var original = _client.Guilds.Where(g => g.Id != LiveDev.GuildId).Should().ContainSingle("the dev bot is in the original server, import only").Subject;
                var (channel, asked) = await SmallestChannelAsync(original);
                var (role, holders) = await RoleAsync(original, asked);

                var alone = await PreviewAsync(Array.Empty<ulong>(), role);
                Log($"[role] @{role.Name} alone: {alone.People.Count} people, {alone.Requests.Count} requests");
                alone.People.Select(p => p.Person.DiscordId).Should().BeEquivalentTo(holders, "everyone holding it, each once");
                alone.Requests.Should().BeEmpty("a role brings people, not requests");

                var both = await PreviewAsync(new[] { channel.Id }, role);
                var fromRole = both.People.Select(p => p.Person.DiscordId).ToList();
                var overlap = holders.Intersect(asked).ToList();
                Log($"[both] #{channel.Name} with @{role.Name}: {asked.Count} people from the channel, {fromRole.Count} more from the role, {overlap.Count} in both listed once");
                fromRole.Should().OnlyHaveUniqueItems().And.NotIntersectWith(asked, "someone found both ways is one person");
                fromRole.Should().BeEquivalentTo(holders.Except(asked));

                var first = await ImportAsync(new[] { channel.Id }, role);
                var people = Imported(holders.Union(asked));
                Log($"[import] {first.People} people written; {string.Join(", ", people.GroupBy(p => p.Status).Select(g => $"{g.Count()} {g.Key}"))}");
                people.Should().HaveCount(holders.Union(asked).Count(), "one record each");
                people.Should().OnlyContain(u => (u.Status == UserStatus.Imported || u.Status == UserStatus.ImportedElsewhere) && u.PrivateChannelId == null,
                    "imported, not onboarded");

                var records = Mocker.Resolve<IRequestarrUserRepository>().All().Count();
                await ImportAsync(Array.Empty<ulong>(), role);
                Log($"[again] @{role.Name} imported again: {Mocker.Resolve<IRequestarrUserRepository>().All().Count()} records, {records} before");
                Mocker.Resolve<IRequestarrUserRepository>().All().Should().HaveCount(records, "nobody new holds it, so nobody is added");
                Mocker.Resolve<IUserIdentityRepository>().All().GroupBy(i => i.ExternalId).Should().OnlyContain(g => g.Count() == 1, "never duplicated");

                NothingDoneInDiscord();
            }
            finally
            {
                if (_client != null)
                {
                    await _client.StopAsync();
                    await _client.DisposeAsync();
                }

                Log("[cleanup] the check's own database is dropped; the original server was only read and the dev stack untouched");
            }
        }

        // The dev bot's own second connection, with no handlers. Requestarr's server is looked up through it (who's a member
        // now), and anything else asked of it is a write the check fails on.
        private async Task ConnectAsync()
        {
            var ready = new TaskCompletionSource();
            _client = new DiscordSocketClient(new DiscordSocketConfig { GatewayIntents = GatewayIntents.Guilds });
            _client.Ready += () =>
            {
                ready.TrySetResult();
                return Task.CompletedTask;
            };
            await _client.LoginAsync(TokenType.Bot, LiveDev.Token);
            await _client.StartAsync();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(60));

            var settings = new DiscordSettingsStore();
            settings.Set(LiveDev.Settings());
            Mocker.SetConstant<IDiscordSettingsStore>(settings);
            var host = new Mock<IDiscordClientHost>();
            host.SetupGet(h => h.Client).Returns(_client);
            host.SetupGet(h => h.State).Returns(DiscordBotState.Connected);
            Mocker.SetConstant(host.Object);
            var real = new DiscordNetGateway(host.Object, settings);
            _gateway = new Mock<IDiscordGuildGateway>();
            _gateway.SetupGet(g => g.IsConnected).Returns(true);
            _gateway.Setup(g => g.GetMemberAsync(It.IsAny<ulong>())).Returns<ulong>(real.GetMemberAsync);
            _gateway.Setup(g => g.GetMembersAsync()).Returns(real.GetMembersAsync);
        }

        private void UseServices()
        {
            Mocker.SetConstant(_gateway.Object);
            Mocker.SetConstant<IBackendRepository>(Mocker.Resolve<BackendRepository>());
            Mocker.SetConstant<IRequestRepository>(Mocker.Resolve<RequestRepository>());
            Mocker.SetConstant<IRequestSubscriberRepository>(Mocker.Resolve<RequestSubscriberRepository>());
            Mocker.SetConstant<IRemovalProposalRepository>(Mocker.Resolve<RemovalProposalRepository>());
            Mocker.SetConstant<IRequestarrUserRepository>(Mocker.Resolve<RequestarrUserRepository>());
            Mocker.SetConstant<IUserIdentityRepository>(Mocker.Resolve<UserIdentityRepository>());
            Mocker.SetConstant<IAuditRepository>(Mocker.Resolve<AuditRepository>());
            Mocker.SetConstant<IAuditService>(Mocker.Resolve<AuditService>());
            Mocker.SetConstant<IImportedMessageRepository>(Mocker.Resolve<ImportedMessageRepository>());
            Mocker.SetConstant<IAvailabilitySettingsStore>(new AvailabilitySettingsStore());
            Mocker.SetConstant<IBackendService>(Mocker.Resolve<BackendService>());
            Mocker.SetConstant<IUserManagementService>(Mocker.Resolve<UserManagementService>());
            Mocker.SetConstant<IChannelHistory>(Mocker.Resolve<ChannelHistory>());
            _import = Mocker.Resolve<ImportService>();
            Mocker.GetMock<IManageCommandQueue>()
                .Setup(q => q.Push(It.IsAny<ImportRequestrrCommand>(), It.IsAny<CommandPriority>(), It.IsAny<CommandTrigger>()))
                .Callback<ImportRequestrrCommand, CommandPriority, CommandTrigger>((command, _, _) => _import.Execute(command));
        }

        // The channel Requestrr answered in with the fewest requests (but some), and everyone it names.
        private async Task<(ImportChannel Channel, List<ulong> Asked)> SmallestChannelAsync(SocketGuild original)
        {
            var channels = (await _import.ReadableChannelsAsync()).Where(c => c.ServerId == original.Id.ToString() && c.HasSourceReplies).ToList();
            channels.Should().NotBeEmpty();
            var plans = new List<(ImportChannel Channel, ImportPlan Plan)>();

            foreach (var channel in channels)
            {
                plans.Add((channel, await PreviewAsync(new[] { channel.Id })));
            }

            var (smallest, plan) = plans.Where(p => p.Plan.Requests.Count > 0).OrderBy(p => p.Plan.Requests.Count).First();
            var asked = plan.Requests.SelectMany(r => r.Followers.Select(f => f.Person).Prepend(r.Requester))
                .Concat(plan.Follows.SelectMany(follow => follow.Followers.Select(f => f.Person)))
                .Select(p => p.DiscordId).Distinct().ToList();
            Log($"[channel] #{smallest.Name}: {plan.Requests.Count} requests from {asked.Count} people");

            return (smallest, asked);
        }

        // The smallest role (not @everyone) holding both someone the channel names and someone it doesn't, or else the
        // smallest holding anyone, and its members who aren't bots.
        private async Task<(ImportRole Role, List<ulong> Holders)> RoleAsync(SocketGuild original, List<ulong> asked)
        {
            var roles = (await _import.RolesAsync()).Where(r => r.ServerId == original.Id.ToString() && r.Id != original.Id).ToList();
            var members = (await ((IGuild)original).GetUsersAsync()).Where(m => !m.IsBot).ToList();
            var held = roles.Select(r => (Role: r, Holders: members.Where(m => m.RoleIds.Contains(r.Id)).Select(m => m.Id).ToList()))
                .Where(r => r.Holders.Count > 0).OrderBy(r => r.Holders.Count).ToList();
            Log($"[roles] the original server: {roles.Count} roles, {held.Count} held by someone; {members.Count} members who aren't bots");
            var chosen = held.FirstOrDefault(r => r.Holders.Intersect(asked).Any() && r.Holders.Except(asked).Any());
            chosen = chosen.Role != null ? chosen : held.Should().NotBeEmpty().And.Subject.First();
            Log($"[roles] chose @{chosen.Role.Name}: {chosen.Holders.Count} people, {chosen.Holders.Intersect(asked).Count()} of them named in the channel");

            return chosen;
        }

        private async Task<ImportPlan> PreviewAsync(IReadOnlyList<ulong> channels, ImportRole role = null)
        {
            var job = await _import.StartPreviewAsync(channels, role == null ? null : new[] { role.Id });
            await UntilAsync("the preview is read", () => _import.Job(job.Id).State != ImportJobState.Reading);
            var read = _import.Job(job.Id);
            read.Problem.Should().BeNull();

            return read.Plan;
        }

        private async Task<ImportResult> ImportAsync(IReadOnlyList<ulong> channels, ImportRole role)
        {
            var job = await _import.StartPreviewAsync(channels, new[] { role.Id });
            await UntilAsync("the preview is read", () => _import.Job(job.Id).State != ImportJobState.Reading);

            return (await _import.ConfirmAsync(job.Id, Actor.Web("automated check"))).Result;
        }

        // The records of these Discord accounts.
        private List<RequestarrUser> Imported(IEnumerable<ulong> discordIds)
        {
            var ids = discordIds.Select(id => id.ToString()).ToHashSet();
            var userIds = Mocker.Resolve<IUserIdentityRepository>().All().Where(i => ids.Contains(i.ExternalId)).Select(i => i.UserId).ToHashSet();

            return Mocker.Resolve<IRequestarrUserRepository>().All().Where(u => userIds.Contains(u.Id)).ToList();
        }

        // Requestarr's server was only asked who's in it: nothing was created, posted, sent or changed.
        private void NothingDoneInDiscord()
        {
            var asked = _gateway.Invocations.Select(i => i.Method.Name).Distinct().ToList();
            Log($"[discord] asked of Requestarr's server: {string.Join(", ", asked)}");
            asked.Should().OnlyContain(m => m == "get_IsConnected" || m == nameof(IDiscordGuildGateway.GetMemberAsync) || m == nameof(IDiscordGuildGateway.GetMembersAsync), "an import only reads");
        }

        private static async Task UntilAsync(string what, Func<bool> isDone)
        {
            for (var i = 0; i < 300; i++)
            {
                if (isDone())
                {
                    return;
                }

                await Task.Delay(1000);
            }

            Assert.Fail($"After 5 minutes it still isn't so that {what}");
        }

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
