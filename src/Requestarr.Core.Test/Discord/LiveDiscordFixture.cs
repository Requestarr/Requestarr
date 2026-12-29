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
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Handlers;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;
using ChannelPermissions = Requestarr.Core.Discord.Gateway.ChannelPermissions;

namespace Requestarr.Core.Test.Discord
{
    // Live check against the dedicated Discord test server from docker/secrets.env. Onboarding the test member gives them no
    // role of their own: their channel names them (read back). Then, as for a member onboarded before, a role of their own
    // on their channel, and the start's move: named on the channel, the role gone (read back). Then a full users group,
    // simulated: the next group is named from the owner's list (read back). Everything it made is removed.
    // Never runs in CI (ManualTest). Run with the DEV_DISCORD_* variables exported:
    //   dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveDiscordFixture" --logger "console;verbosity=detailed"
    [TestFixture]
    [ManualTest]
    public class LiveDiscordFixture : DbTest
    {
        [Test]
        public async Task bot_comes_online_sets_up_server_and_onboards_a_member()
        {
            var token = LiveDev.Token;

            if (string.IsNullOrWhiteSpace(token))
            {
                Assert.Ignore("DEV_DISCORD_BOT_TOKEN not set");
            }

            var settings = new DiscordSettingsStore();
            settings.Set(LiveDev.Settings());

            Mocker.SetConstant<IDiscordSettingsStore>(settings);
            Mocker.SetConstant<IRequestarrUserRepository>(Mocker.Resolve<RequestarrUserRepository>());
            Mocker.SetConstant<IUserIdentityRepository>(Mocker.Resolve<UserIdentityRepository>());
            Mocker.SetConstant<IUserMediaAccessRepository>(Mocker.Resolve<UserMediaAccessRepository>());
            Mocker.SetConstant<IMediaServerAccountRepository>(Mocker.Resolve<MediaServerAccountRepository>());
            Mocker.SetConstant<IMediaServerAccessRequestRepository>(Mocker.Resolve<MediaServerAccessRequestRepository>());
            Mocker.SetConstant<IAuditRepository>(Mocker.Resolve<AuditRepository>());
            Mocker.SetConstant<IDiscordGuildConfigRepository>(Mocker.Resolve<DiscordGuildConfigRepository>());
            Mocker.SetConstant<IAuditService>(Mocker.Resolve<AuditService>());

            // What the bot's start-up and onboarding read since the request feed, removals and per-member instances
            // arrived: an empty database, and the dev stack's test Sonarr and Radarr (not mocks).
            Mocker.SetConstant<Requestarr.Core.Backends.IBackendRepository>(Mocker.Resolve<Requestarr.Core.Backends.BackendRepository>());
            Mocker.SetConstant<Requestarr.Core.Backends.IRadarrApi>(Mocker.Resolve<Requestarr.Core.Backends.RadarrApi>());
            Mocker.SetConstant<Requestarr.Core.Backends.ISonarrApi>(Mocker.Resolve<Requestarr.Core.Backends.SonarrApi>());
            Mocker.SetConstant<Requestarr.Core.Backends.IBackendService>(Mocker.Resolve<Requestarr.Core.Backends.BackendService>());
            Mocker.Resolve<Requestarr.Core.Backends.IBackendService>().SyncFromProvisioning(new Requestarr.Core.Provisioning.BackendsProvisioning
            {
                Radarr = new List<Requestarr.Core.Provisioning.BackendInstanceProvisioning> { new() { Name = "Radarr (test)", Url = LiveDev.RadarrUrl, ApiKey = LiveDev.RadarrKey, DefaultAccess = "approval", QualityProfile = "HD-1080p", RootFolder = "/data/movies", Default = true } },
                Sonarr = new List<Requestarr.Core.Provisioning.BackendInstanceProvisioning> { new() { Name = "Sonarr (test)", Url = LiveDev.SonarrUrl, ApiKey = LiveDev.SonarrKey, DefaultAccess = "approval", QualityProfile = "HD-1080p", RootFolder = "/data/tv", SeriesType = "standard", Default = true } }
            });
            Mocker.Resolve<Requestarr.Core.Backends.IBackendService>().CheckAllAsync().GetAwaiter().GetResult();
            Mocker.SetConstant<Requestarr.Core.Requests.IRequestRepository>(Mocker.Resolve<Requestarr.Core.Requests.RequestRepository>());
            Mocker.SetConstant<Requestarr.Core.Requests.IRequestSubscriberRepository>(Mocker.Resolve<Requestarr.Core.Requests.RequestSubscriberRepository>());
            Mocker.SetConstant<Requestarr.Core.Removals.IRemovalProposalRepository>(Mocker.Resolve<Requestarr.Core.Removals.RemovalProposalRepository>());
            Mocker.SetConstant<Requestarr.Core.Removals.IRemovalFlagRepository>(Mocker.Resolve<Requestarr.Core.Removals.RemovalFlagRepository>());
            Mocker.SetConstant<Requestarr.Core.Removals.IRemovalPromptRepository>(Mocker.Resolve<Requestarr.Core.Removals.RemovalPromptRepository>());

            IGuildSetupService guildSetup = null;
            IUserManagementService users = null;
            IPanelService panels = null;
            Requestarr.Core.Admin.IAdminCards adminCards = null;

            // No media server is connected (as on a real server today); the outage record and the access
            // request stores are real.
            Mocker.SetConstant<Requestarr.Core.MediaServers.IMediaServerConnections>(new Requestarr.Core.Test.Discord.Harness.FakeMediaServers());
            Mocker.SetConstant<Requestarr.Core.Backends.IOutageRepository>(Mocker.Resolve<Requestarr.Core.Backends.OutageRepository>());
            Mocker.SetConstant<Requestarr.Core.Access.IAccessRequestRepository>(Mocker.Resolve<Requestarr.Core.Access.AccessRequestRepository>());
            Mocker.SetConstant<Requestarr.Core.Access.IWelcomeGuardRepository>(Mocker.Resolve<Requestarr.Core.Access.WelcomeGuardRepository>());
            var host = new DiscordClientHost(settings,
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

            var gateway = new DiscordNetGateway(host, settings);
            Mocker.SetConstant<IDiscordClientHost>(host);
            Mocker.SetConstant<IDiscordGuildGateway>(gateway);
            guildSetup = Mocker.Resolve<GuildSetupService>();
            Mocker.SetConstant<Requestarr.Core.Requests.IRequestFeed>(Mocker.Resolve<Requestarr.Core.Requests.RequestFeed>());
            adminCards = Mocker.Resolve<Requestarr.Core.Admin.AdminCards>();
            Mocker.SetConstant(guildSetup);
            Mocker.SetConstant<ICallerResolver>(Mocker.Resolve<CallerResolver>());
            Mocker.SetConstant<Requestarr.Core.Admin.IAdminQueue>(new Requestarr.Core.Admin.AdminQueue(new Requestarr.Core.Admin.IAdminQueueSource[]
            {
                Mocker.Resolve<Requestarr.Core.Admin.PendingRequestsSource>(),
                Mocker.Resolve<Requestarr.Core.Admin.TroubleSource>(),
                Mocker.Resolve<Requestarr.Core.Admin.PlexLinkSource>(),
                Mocker.Resolve<Requestarr.Core.Admin.DownInstanceSource>()
            }));
            panels = Mocker.Resolve<PanelService>();
            Mocker.SetConstant(panels);
            users = Mocker.Resolve<UserManagementService>();
            Mocker.SetConstant(users);
            var dispatcher = new InteractionDispatcher(new IInteractionHandler[] { Mocker.Resolve<AdminConsoleHandler>() }, LogManager.GetLogger("LiveDiscord"));

            var created = new List<string>();

            try
            {
                // 1. Bot online
                await host.StartAsync(settings.Current);

                try
                {
                    await host.WaitUntilReadyAsync(LiveDev.ReadyTimeout);
                }
                catch (TimeoutException)
                {
                    // Setup may have created things before failing; still clean up below.
                    throw;
                }

                var guild = host.Client.GetGuild(settings.Current.GuildId);
                Log($"[online] bot {host.Client.CurrentUser.Username} state={host.State} server='{guild.Name}' latency={host.Client.Latency}ms");
                host.State.Should().Be(DiscordBotState.Connected);

                // 2. Admin channel and category, read back from Discord
                var config = guildSetup.GetConfig();
                var adminChannel = ulong.Parse(config.AdminChannelId);
                var category = ulong.Parse(config.RequestCategoryIds.Single());
                var adminRest = await host.Client.Rest.GetChannelAsync(adminChannel);
                var categoryRest = await host.Client.Rest.GetChannelAsync(category);
                Log($"[setup] admin channel #{adminRest} ({adminChannel}) present: {adminRest != null}");
                Log($"[setup] request category '{categoryRest}' ({category}) present: {categoryRest != null}");
                adminRest.Should().NotBeNull();
                categoryRest.Should().NotBeNull();

                // Only what this run created is cleaned up; anything already in the server (for example
                // the dev stack's setup) is left exactly as it was.
                var audit = Mocker.Resolve<IAuditRepository>().All().Select(a => a.Action).ToList();
                Log($"[setup] created by this run: admin channel {audit.Contains("discord.admin-channel.create")}, category {audit.Contains("discord.category.create")}, admin role {audit.Contains("discord.admin-role.create")}");

                if (audit.Contains("discord.admin-channel.create"))
                {
                    created.Add($"channel:{adminChannel}");
                }

                // Only the users group itself, if this run made it: the run may also have made the admin group,
                // and deleting a group this run didn't make would leave its channels loose at the top level.
                var madeHere = Mocker.Resolve<IAuditRepository>().All().Where(a => a.Action == "discord.category.create").Select(a => a.TargetId).ToHashSet();

                if (madeHere.Contains(category.ToString()))
                {
                    created.Add($"channel:{category}");
                }

                // The admin role exists, read back from Discord.
                var adminRoleId = guildSetup.AdminRoleId.Value;
                var roleGuild = await host.Client.Rest.GetGuildAsync(guild.Id);
                var adminRoleRead = roleGuild.GetRole(adminRoleId);
                var botRole = roleGuild.Roles.Single(r => r.Tags?.BotId == host.Client.CurrentUser.Id);
                var botTop = botRole.Position;

                // Discord ranks by position, then by ID on ties: the newer role (higher ID) is lower.
                var belowBot = adminRoleRead.Position < botTop || (adminRoleRead.Position == botTop && adminRoleRead.Id > botRole.Id);
                var roleCreated = Mocker.Resolve<IAuditRepository>().All().Any(a => a.Action == "discord.admin-role.create");
                if (roleCreated)
                {
                    created.Insert(0, $"role:{adminRoleId}");
                }

                Log($"[bot] role '{botRole.Name}' Pin Messages: {botRole.Permissions.PinMessages}, Manage Messages: {botRole.Permissions.ManageMessages}");
                Log($"[bot] role raw permissions {botRole.Permissions.RawValue}; roles with Pin or Manage Messages: {string.Join(", ", roleGuild.Roles.Where(r => r.Permissions.PinMessages || r.Permissions.ManageMessages).Select(r => $"'{r.Name}'"))}");
                Log($"[admin-role] '{adminRoleRead.Name}' ({adminRoleRead.Id}) {(roleCreated ? "created by Requestarr" : "already existed")}; position {adminRoleRead.Position}, below the bot's role '{botRole.Name}' (position {botTop}): {belowBot}; permissions={adminRoleRead.Permissions.RawValue}");
                adminRoleRead.Name.Should().Be(DiscordSettings.DefaultAdminRoleName);
                belowBot.Should().BeTrue();

                var adminOverwrites = await gateway.GetChannelOverwritesAsync(adminChannel);
                Log($"[admin-role] admin channel allows the role: {adminOverwrites.Any(o => o.TargetId == adminRoleId && o.Allow.HasFlag(ChannelPermissions.ViewChannel))}");

                // Registered commands read back from Discord. /repair is there while the dev stack, whose bot this is too, has a Plex.
                var registered = (await host.Client.Rest.GetGuildApplicationCommands(guild.Id)).OrderBy(c => c.Name).ToList();
                var global = await host.Client.Rest.GetGlobalApplicationCommands();
                Log($"[commands] registered on the server: {string.Join(", ", registered.Select(c => "/" + c.Name))}; global: {global.Count}");
                registered.Select(c => c.Name).Where(n => n != RepairRoutes.Command).Should().BeEquivalentTo("admin", "help", "history", "replace", "request", "upgrade");
                global.Should().BeEmpty();

                foreach (var command in registered)
                {
                    var subs = string.Join(", ", command.Options.Select(o => o.Type == global::Discord.ApplicationCommandOptionType.SubCommandGroup
                        ? $"{o.Name} [{string.Join(" ", o.Options.Select(x => x.Name))}]"
                        : o.Name));
                    Log($"[commands] /{command.Name,-8} options: {subs}");
                    var perms = command.DefaultMemberPermissions.RawValue == 0 ? "none (visible to everyone)" : string.Join(", ", command.DefaultMemberPermissions.ToList());
                    Log($"[commands] /{command.Name,-12} default member permission: {perms}");

                    if (DiscordCommandDefinitions.AdminOnly.Contains(command.Name))
                    {
                        command.DefaultMemberPermissions.ManageGuild.Should().BeTrue(command.Name);
                    }
                    else
                    {
                        command.DefaultMemberPermissions.RawValue.Should().Be(0UL, command.Name);
                    }
                }

                // 3. /user add on a real member, from the server owner in the admin channel
                var members = await (await host.Client.Rest.GetGuildAsync(guild.Id)).GetUsersAsync().FlattenAsync();
                var target = LiveTestMembers.Pick(members)[0];
                Log($"[add] target member {target.Username} ({target.Id}){(target.Id == guild.OwnerId ? " (owner: no other human member)" : string.Empty)}");

                // This test's database is fresh, so a member already onboarded by the dev stack would get a second
                // channel and role. Never do that: leave onboarded members alone and use LiveReadBackFixture instead.
                var existingChannels = await (await host.Client.Rest.GetGuildAsync(guild.Id)).GetTextChannelsAsync();
                if (existingChannels.Any(c => c.Name == ChannelLayout.UserChannelName(target.Username)))
                {
                    Log($"[add] skipped: {target.Username} already has a request channel in this server; nothing was created");
                    return;
                }

                var rolesBefore = (await host.Client.Rest.GetGuildAsync(guild.Id)).Roles.Count;
                var addRun = await Send(dispatcher, FakeInteraction.Button($"adm-add:{target.Id}")
                    .By(guild.OwnerId, "owner").InGuild(guild.Id).InChannel(adminChannel));
                Log($"[add] outcome={addRun.Outcome} reply: {addRun.Responder.LastReply?.Content?.Replace('\n', ' ')}");
                addRun.Outcome.Should().Be(DispatchOutcome.Handled);

                var user = users.FindByDiscordId(target.Id);
                user.Should().NotBeNull();
                var userChannel = ulong.Parse(user.PrivateChannelId);
                created.Add($"channel:{userChannel}");

                var rolesAfterAdd = (await host.Client.Rest.GetGuildAsync(guild.Id)).Roles.Count;
                Log($"[add] roles in the server before {rolesBefore}, after {rolesAfterAdd}; the member's own role on record: {user.DiscordRoleId ?? "none"}");
                user.DiscordRoleId.Should().BeNull("members have no role of their own");
                rolesAfterAdd.Should().Be(rolesBefore, "onboarding adds no role (the shared members role exists already)");

                // Permission settings read back from Discord (REST, not cache)
                var overwrites = await gateway.GetChannelOverwritesAsync(userChannel);
                var restGuild = await host.Client.Rest.GetGuildAsync(guild.Id);

                foreach (var o in overwrites)
                {
                    var role = o.TargetId == guild.Id ? "@everyone" : restGuild.GetRole(o.TargetId)?.Name ?? o.TargetId.ToString();
                    var bot = o.TargetId == host.Client.CurrentUser.Id ? "(bot) " : string.Empty;
                    var name = o.TargetType == OverwriteTarget.Role ? role : $"member {bot}{o.TargetId}";
                    Log($"[permissions] {name,-28} allow=[{o.Allow}] deny=[{o.Deny}]");
                }

                overwrites.Single(o => o.TargetId == guild.Id).Deny.Should().HaveFlag(ChannelPermissions.ViewChannel);
                overwrites.Single(o => o.TargetId == target.Id).TargetType.Should().Be(OverwriteTarget.Member);
                overwrites.Single(o => o.TargetId == target.Id).Allow.Should().HaveFlag(ChannelPermissions.ViewChannel | ChannelPermissions.SendMessages);
                overwrites.Single(o => o.TargetId == host.Client.CurrentUser.Id).Allow.Should().HaveFlag(ChannelPermissions.ViewChannel | ChannelPermissions.SendMessages);

                var expected = new List<ulong> { guild.Id, target.Id, host.Client.CurrentUser.Id };

                overwrites.Single(o => o.TargetId == adminRoleId).Allow.Should().HaveFlag(ChannelPermissions.ViewChannel);
                expected.Add(adminRoleId);

                overwrites.Select(o => o.TargetId).Should().BeEquivalentTo(expected, "nobody else may see the channel (the owner sees all channels by Discord rule)");
                overwrites.Where(o => o.TargetId != guild.Id).Should().OnlyContain(o => o.Allow.HasFlag(ChannelPermissions.ViewChannel));
                Log("[permissions] verified: @everyone denied; only the member, the Requestarr Admin role, and the bot allowed");

                // Panels read back from Discord: posted, the newest message, not pinned.
                foreach (var (label, channelId) in new[] { ("user channel", userChannel), ("admin channel", adminChannel) })
                {
                    var channel = (global::Discord.IMessageChannel)await host.Client.Rest.GetChannelAsync(channelId);
                    var pinned = await channel.GetPinnedMessagesAsync();
                    var storedId = channelId == userChannel ? users.FindByDiscordId(target.Id).PanelMessageId : guildSetup.GetConfig().AdminPanelMessageId;
                    storedId.Should().NotBeNull($"a panel is posted in the {label}");
                    var panelId = ulong.Parse(storedId);
                    var panel = await channel.GetMessageAsync(panelId);

                    if (channelId == adminChannel && !created.Contains($"channel:{adminChannel}") && panel != null)
                    {
                        created.Add($"message:{adminChannel}:{panelId}");
                    }

                    Log($"[panel] {label}: message {panelId} present: {panel != null}, pinned: {panel?.IsPinned}");
                    panel.Should().NotBeNull();
                    panel.IsPinned.Should().BeFalse($"panels are always last in the {label}, so they aren't pinned");

                    var buttons = panel.Components.OfType<global::Discord.ActionRowComponent>().SelectMany(r => r.Components).OfType<global::Discord.ButtonComponent>().Select(b => $"[{b.Label}]");
                    var lines = panel.Content.Split('\n');
                    Log($"[panel] {label}: {pinned.Count} pinned in total; \"{lines[0]}\" buttons {string.Join(" ", buttons)}");
                    Log($"[panel]   {string.Join(" | ", lines.Skip(1))}");
                }

                await MoveFromOwnRoleAsync(host, gateway, users.FindByDiscordId(target.Id), target, userChannel, created);
                await NamedGroupAsync(host, guildSetup, created);

                // 4. /user remove
                var removeRun = await Send(dispatcher, FakeInteraction.Button($"adm-remove-ok:{target.Id}")
                    .By(guild.OwnerId, "owner").InGuild(guild.Id).InChannel(adminChannel));
                Log($"[remove] reply: {removeRun.Responder.LastReply?.Content}");

                var archived = await host.Client.Rest.GetChannelAsync(userChannel);
                var stillNamed = (await gateway.GetChannelOverwritesAsync(userChannel)).Any(o => o.TargetId == target.Id);
                Log($"[remove] channel now '{archived}'; the member still named on it: {stillNamed}");
                stillNamed.Should().BeFalse();
                archived.ToString().Should().StartWith(ChannelLayout.ArchivedPrefix);
            }
            finally
            {
                // Remove everything the live test created: channels (user, admin, category). The commands stay: every bot
                // registers the same ones, and checks running alongside read them.
                foreach (var item in created.Where(c => c.StartsWith("role:")))
                {
                    var roleId = ulong.Parse(item.Split(':')[1]);

                    if (await gateway.RoleExistsAsync(roleId))
                    {
                        await gateway.DeleteRoleAsync(roleId);
                        Log($"[cleanup] deleted role {roleId}");
                    }
                }

                foreach (var item in created.Where(c => c.StartsWith("message:")))
                {
                    var parts = item.Split(':');
                    var channel = (global::Discord.IMessageChannel)await host.Client.Rest.GetChannelAsync(ulong.Parse(parts[1]));
                    await channel.DeleteMessageAsync(ulong.Parse(parts[2]));
                    Log($"[cleanup] deleted this run's panel message {parts[2]} from the existing admin channel");
                }

                foreach (var item in created.Where(c => c.StartsWith("channel:")).Reverse())
                {
                    var id = ulong.Parse(item.Split(':')[1]);

                    try
                    {
                        if (await gateway.ChannelExistsAsync(id))
                        {
                            await gateway.DeleteChannelAsync(id);
                            Log($"[cleanup] deleted channel {id}");
                        }
                    }
                    catch (Exception ex)
                    {
                        Log($"[cleanup] could not delete channel {id}: {ex.Message}");
                    }
                }

                if (host.Client?.GetGuild(settings.Current.GuildId) is { } cleanupGuild)
                {
                    var restGuild2 = await host.Client.Rest.GetGuildAsync(cleanupGuild.Id);
                    var createdIds = created.Select(c => ulong.Parse(c.Split(':').Last())).ToHashSet();
                    var channelIds = (await restGuild2.GetChannelsAsync()).Select(c => c.Id).ToHashSet();
                    var leftover = created.Count(c => (c.StartsWith("role:") && restGuild2.GetRole(ulong.Parse(c.Split(':')[1])) != null) ||
                                                      (c.StartsWith("channel:") && channelIds.Contains(ulong.Parse(c.Split(':')[1]))));
                    Log($"[cleanup] objects created by this run still present: {leftover} (of {createdIds.Count} tracked)");
                }

                await host.StopAsync();
                Log("[cleanup] bot disconnected");
            }
        }

        // As a member onboarded before had it: a role of their own, which their channel named. The start's move names them
        // on the channel and deletes the role, read back from Discord: their access never lapses.
        private async Task MoveFromOwnRoleAsync(DiscordClientHost host, IDiscordGuildGateway gateway, RequestarrUser user, IGuildUser target, ulong channel, List<string> created)
        {
            var role = await gateway.CreateRoleAsync(ChannelLayout.CheckLane + "requestarr-" + ChannelLayout.Slug(target.Username));
            created.Add($"role:{role}");
            await gateway.AddRoleToMemberAsync(target.Id, role);
            var mine = ChannelLayout.UserChannel(gateway.GuildId, gateway.BotUserId, Mocker.Resolve<IGuildSetupService>().AdminRoleId, target.Id, false);
            await gateway.SetChannelOverwritesAsync(channel, mine.Where(o => o.TargetId != target.Id)
                .Append(new PermissionOverwrite(role, OverwriteTarget.Role, ChannelPermissions.ViewChannel | ChannelPermissions.SendMessages | ChannelPermissions.ReadMessageHistory, ChannelPermissions.None)).ToList());
            user.DiscordRoleId = role.ToString();
            Mocker.Resolve<IRequestarrUserRepository>().Update(user);
            Log($"[move] before: role {role} of their own, which their channel names");

            var result = await Mocker.Resolve<MemberRoleMove>().MoveAsync();

            var overwrites = await gateway.GetChannelOverwritesAsync(channel);
            var roleLeft = (await host.Client.Rest.GetGuildAsync(gateway.GuildId)).GetRole(role) != null;
            var named = overwrites.SingleOrDefault(o => o.TargetId == target.Id);
            Log($"[move] {result}; read back: the member named on their channel ({named?.TargetType}, allow=[{named?.Allow}]); the role on the channel: {overwrites.Any(o => o.TargetId == role)}; the role still in the server: {roleLeft}");
            result.Should().Be((1, 0));
            named.Should().NotBeNull();
            named.TargetType.Should().Be(OverwriteTarget.Member);
            named.Allow.Should().HaveFlag(ChannelPermissions.ViewChannel | ChannelPermissions.SendMessages);
            overwrites.Should().NotContain(o => o.TargetId == role);
            roleLeft.Should().BeFalse();
            Mocker.Resolve<IRequestarrUserRepository>().Get(user.Id).DiscordRoleId.Should().BeNull();
        }

        // A full users group, simulated: the only group on record is one that's gone, so the next member's channel needs a
        // new group, which takes a name from the owner's list. The group is removed and the record put back.
        private async Task NamedGroupAsync(DiscordClientHost host, IGuildSetupService guildSetup, List<string> created)
        {
            var repository = Mocker.Resolve<IDiscordGuildConfigRepository>();
            var config = guildSetup.GetConfig();
            var groups = config.RequestCategoryIds.ToList();
            config.RequestCategoryIds = new List<string> { "1" };
            repository.Upsert(config);

            try
            {
                var group = await guildSetup.GetCategoryWithRoomAsync();
                created.Add($"channel:{group}");
                var name = (await host.Client.Rest.GetChannelAsync(group)).ToString();
                Log($"[group] the next group, read back from Discord: '{name}'");
                name.Should().StartWith(ChannelLayout.NamedCategoryPrefix);
                CategoryNames.Groups.SelectMany(g => g.Names).Should().Contain(name.Substring(ChannelLayout.NamedCategoryPrefix.Length));
            }
            finally
            {
                config = guildSetup.GetConfig();
                config.RequestCategoryIds = groups;
                repository.Upsert(config);
            }
        }

        private static async Task<InteractionRun> Send(InteractionDispatcher dispatcher, FakeInteraction interaction)
        {
            var responder = new RecordingResponder();
            var outcome = await dispatcher.DispatchAsync(interaction.Build(), responder);
            return new InteractionRun(outcome, responder);
        }

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
