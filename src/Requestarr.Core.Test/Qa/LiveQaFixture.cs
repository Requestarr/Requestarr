using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Discord;
using FluentAssertions;
using NLog;
using NUnit.Framework;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Access;
using Requestarr.Core.Admin;
using Requestarr.Core.Announcements;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Handlers;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Qa;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.Qa
{
    // Live check in the dev Discord server (DEV_DISCORD_* from docker/secrets.env, the dev stack's bot stopped:
    // dev.ps1 -Stack dev down, or reset-dev --stopped). The dev server has no QA checklist, so the check makes one for the
    // running version in a Requestarr QA group, and removes it at the end; the server owner (an admin) passes an item,
    // uses up his own report limit from the bug reports panel, then fails three items in a row, each opening its own
    // linked report; the test member reports a problem and hits the limit; the bug reports channel is read back in
    // order; then every item passes and the checklist completes.
    // With DEV_GITHUB_ISSUES_TOKEN set, reports are filed as real issues (labelled "test") and closed at the end. Clicks
    // go through the real handlers; the effects are read back from Discord. The checklist's state is saved after each
    // step in the API's format (LIVE_QA_STATE_DIR) for docker/qa-gate.py. Its own report cards are removed at the end.
    // Last, a promotion rehearsal: the next build moves the items under another heading, rewords one and adds one; the
    // cards are read back to show which kept their pass.
    [TestFixture]
    [ManualTest]
    public class LiveQaFixture : DbTest
    {
        // One passed, three failed.
        private const int ItemsNeeded = 4;

        [Test]
        public async Task checklist_failing_item_bug_reports_limit_and_completion_in_the_dev_server()
        {
            if (string.IsNullOrWhiteSpace(LiveDev.Token))
            {
                Assert.Ignore("DEV_DISCORD_BOT_TOKEN not set");
            }

            UseRealHttp();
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
            Mocker.SetConstant<IBackendRepository>(Mocker.Resolve<BackendRepository>());
            Mocker.SetConstant<IRequestRepository>(Mocker.Resolve<RequestRepository>());
            Mocker.SetConstant<IRequestSubscriberRepository>(Mocker.Resolve<RequestSubscriberRepository>());
            Mocker.SetConstant<NzbDrone.Core.Configuration.IConfigRepository>(Mocker.Resolve<NzbDrone.Core.Configuration.ConfigRepository>());
            Mocker.SetConstant<NzbDrone.Core.Configuration.IConfigService>(Mocker.Resolve<NzbDrone.Core.Configuration.ConfigService>());
            Mocker.SetConstant<IMediaServerConnections>(new Requestarr.Core.Test.Discord.Harness.FakeMediaServers());
            Mocker.SetConstant<IAccessRequestRepository>(Mocker.Resolve<AccessRequestRepository>());
            Mocker.SetConstant<IWelcomeGuardRepository>(Mocker.Resolve<WelcomeGuardRepository>());
            string build = null;
            Mocker.SetConstant<IReleaseEnvironment>(new ReleaseEnvironment(Moq.Mock.Of<NzbDrone.Core.Configuration.IConfigService>())
            {
                Variable = v => v switch
                {
                    ReleaseEnvironment.EnvironmentVariable => "dev",
                    ReleaseEnvironment.ReleaseVersionVariable => build,
                    _ => null
                }
            });
            Mocker.SetConstant<IQaChecklistItemRepository>(Mocker.Resolve<QaChecklistItemRepository>());
            Mocker.SetConstant<IBugReportRepository>(Mocker.Resolve<BugReportRepository>());
            Mocker.SetConstant<IBugReportGuardRepository>(Mocker.Resolve<BugReportGuardRepository>());

            // Filing as the dev server would with its own key; without one, reports are kept and posted only.
            var token = Environment.GetEnvironmentVariable("DEV_GITHUB_ISSUES_TOKEN");
            var bugSettings = Mocker.Resolve<BugReportSettings>();
            bugSettings.Variable = _ => null;
            void UseKey(string key) => bugSettings.Apply(new Requestarr.Core.Provisioning.BugReportsProvisioning { GithubToken = key, ReportsPerDay = 2, MinutesBetween = 2 });
            UseKey(token);
            Mocker.SetConstant<IBugReportSettings>(bugSettings);
            Mocker.SetConstant<IGitHubIssues>(new GitHubIssues(LogManager.GetLogger("LiveGitHub")));

            IGuildSetupService guildSetup = null;
            IPanelService panels = null;
            var host = new DiscordClientHost(settings,
                new Lazy<IInteractionDispatcher>(() => null),
                new Lazy<IGuildSetupService>(() => guildSetup),
                new Lazy<IUserManagementService>(() => null),
                new Lazy<IPanelService>(() => panels),
                new Lazy<Requestarr.Core.Admin.IAdminCards>(() => Mocker.GetMock<Requestarr.Core.Admin.IAdminCards>().Object),
                new Lazy<IAccessRequestService>(() => null),
                new Lazy<Requestarr.Core.Settings.IDiscordServerChoice>(() => null),
                new Lazy<IDiscordAdmins>(() => null),
                new Lazy<IOptionalCommandCheck>(() => null),
                Mocker.Resolve<IEventAggregator>(),
                LogManager.GetLogger("LiveDiscord"));

            var gateway = new DiscordNetGateway(host, settings);
            Mocker.SetConstant<IDiscordClientHost>(host);
            Mocker.SetConstant<IDiscordGuildGateway>(gateway);
            guildSetup = Mocker.Resolve<GuildSetupService>();
            Mocker.SetConstant(guildSetup);
            Mocker.SetConstant<ICallerResolver>(Mocker.Resolve<CallerResolver>());
            Mocker.SetConstant<IAdminQueue>(new AdminQueue(Array.Empty<IAdminQueueSource>()));
            panels = Mocker.Resolve<PanelService>();
            Mocker.SetConstant(panels);

            // The automated screenshots on the cards are kept in a folder of this run's own.
            var appData = Path.Combine(Path.GetTempPath(), "requestarr-live-qa-" + Guid.NewGuid().ToString("N"));
            Mocker.GetMock<NzbDrone.Common.EnvironmentInfo.IAppFolderInfo>().SetupGet(f => f.AppDataFolder).Returns(appData);
            Mocker.SetConstant<IQaEvidenceStore>(Mocker.Resolve<QaEvidenceStore>());
            var checklist = Mocker.Resolve<QaChecklistService>();

            // Dev shows only the running version's items: the check runs as version 0.0.0, which no section has, so the
            // Unreleased items (what the next build tests) are its checklist, and its builds are labelled as test builds.
            // It passes one item and fails three more, so a build with fewer items gets some of the check's own.
            var tested = new Version(0, 0, 0);
            var text = WithEnoughItems(QaChecklist.Embedded().Replace("\r\n", "\n"), tested);
            checklist.ChecklistText = () => text;
            checklist.CurrentVersion = () => tested;
            build = "0.0.0-test.1111111";
            Mocker.SetConstant<IQaChecklistService>(checklist);
            var reports = Mocker.Resolve<BugReportService>();
            Mocker.SetConstant<IBugReportService>(reports);
            var dispatcher = new InteractionDispatcher(new IInteractionHandler[] { Mocker.Resolve<QaHandler>() }, LogManager.GetLogger("LiveDiscord"));
            var stateDir = Environment.GetEnvironmentVariable("LIVE_QA_STATE_DIR") ?? Path.Combine(Path.GetTempPath(), "requestarr-live-qa");
            Directory.CreateDirectory(stateDir);

            // Warnings and errors (a handler that failed, GitHub refusing) are printed at the end.
            var problems = new NLog.Targets.MemoryTarget("live-qa") { Layout = "${level}: ${logger}: ${message} ${exception:format=tostring}" };
            LogManager.Configuration ??= new NLog.Config.LoggingConfiguration();
            LogManager.Configuration.AddRule(NLog.LogLevel.Warn, NLog.LogLevel.Fatal, problems);
            LogManager.ReconfigExistingLoggers();

            await host.StartAsync(settings.Current);
            await host.WaitUntilReadyAsync(LiveDev.ReadyTimeout);
            ulong? membersRole = null;
            IUser member = null;
            var leftovers = new LiveLeftovers(gateway);

            try
            {
                // The dev server has no checklist (only QA does): the check makes its own, and removes it at the end.
                await guildSetup.EnsureQaChecklistAsync();
                await leftovers.NoteAsync(ulong.Parse(guildSetup.GetConfig().BugReportsChannelId));
                await checklist.EnsureAsync();
                await panels.EnsureAllAsync();

                var guild = host.Client.GetGuild(settings.Current.GuildId);
                var rest = await host.Client.Rest.GetGuildAsync(guild.Id);
                var config = guildSetup.GetConfig();
                var checklistChannel = ulong.Parse(config.QaChecklistChannelId);
                var reportsChannel = ulong.Parse(config.BugReportsChannelId);
                var channels = await rest.GetChannelsAsync();
                var qaGroup = channels.OfType<ICategoryChannel>().Single(c => c.Name == ChannelLayout.QaCategoryName);
                var infoGroup = channels.OfType<ICategoryChannel>().Single(c => c.Name == ChannelLayout.InfoCategoryName);
                member = LiveTestMembers.Pick(await rest.GetUsersAsync().FlattenAsync())[0];
                await guild.DownloadUsersAsync();
                var memberPerms = (ulong id) => guild.GetUser(member.Id).GetPermissions(guild.GetChannel(id));

                // 1. The two channels, read back from Discord. The test member, given the members role every onboarded
                // member holds (taken away again at the end), sees the bug reports channel but can't type in it, and
                // doesn't see the checklist.
                var checklistRest = (ITextChannel)await host.Client.Rest.GetChannelAsync(checklistChannel);
                var reportsRest = (ITextChannel)await host.Client.Rest.GetChannelAsync(reportsChannel);
                Log($"[channels] #{checklistRest.Name} in {(checklistRest.CategoryId == qaGroup.Id ? qaGroup.Name : "?")}; #{reportsRest.Name} in {(reportsRest.CategoryId == infoGroup.Id ? infoGroup.Name : "?")}");
                Log($"[channels] the test member before they're a member: sees the checklist {memberPerms(checklistChannel).ViewChannel}, sees bug reports {memberPerms(reportsChannel).ViewChannel}");
                membersRole = ulong.Parse(config.MembersRoleId);
                await gateway.AddRoleToMemberAsync(member.Id, membersRole.Value);
                await Task.Delay(TimeSpan.FromSeconds(2));
                Log($"[channels] the test member with the members role: sees the checklist {memberPerms(checklistChannel).ViewChannel}, sees bug reports {memberPerms(reportsChannel).ViewChannel}, can type there {memberPerms(reportsChannel).SendMessages}");
                checklistRest.CategoryId.Should().Be(qaGroup.Id);
                reportsRest.CategoryId.Should().Be(infoGroup.Id);
                memberPerms(checklistChannel).ViewChannel.Should().BeFalse();
                (memberPerms(reportsChannel).ViewChannel, memberPerms(reportsChannel).SendMessages).Should().Be((true, false));

                // 2. The checklist as posted: a summary, then one card per item with Passes and Failing.
                var entries = checklist.State().Items;
                async Task<List<IMessage>> Cards() => (await checklistRest.GetMessagesAsync(100).FlattenAsync()).Where(m => m.Author.Id == host.Client.CurrentUser.Id).OrderBy(m => m.Id).ToList<IMessage>();
                var posted = await Cards();
                Log($"[checklist] {posted.Count} message(s) for {string.Join(", ", checklist.State().Versions)}: the summary, then {entries.Count} item(s)");
                Log($"[checklist]   {Text(posted[0])}");
                Log($"[checklist]   {Text(posted[1])}  buttons [{string.Join("] [", Buttons(posted[1]))}]");
                posted.Should().HaveCount(entries.Count + 1);
                Buttons(posted[1]).Should().Equal(QaText.PassLabel, QaText.FailLabel);

                // Each card's steps are a numbered list and what to expect bullets, a line each, as Discord keeps them.
                var lines = Lines(posted[1]);
                Log($"[checklist] the first item's card as Discord has it, line by line:");
                foreach (var line in lines.Split('\n'))
                {
                    Log($"[checklist]   | {line}");
                }

                lines.Should().Contain("\n**Steps**\n1. ").And.Contain("\n\n**Expect**\n- ").And.Contain("\n\n-# ");
                Save(stateDir, "1-posted", checklist, Mocker.Resolve<IBugReportRepository>());

                FakeInteraction AsOwner(FakeInteraction i) => i.By(guild.OwnerId, "owner", "the owner").InGuild(guild.Id).InChannel(checklistChannel);
                FakeInteraction AsMember(FakeInteraction i) => i.By(member.Id, member.Username, member.GlobalName ?? member.Username).InGuild(guild.Id).InChannel(reportsChannel);

                // 3. The owner passes the first item; the test member, not an admin, can't.
                var refused = await Send(dispatcher, FakeInteraction.Button($"{QaRoutes.Check}:pass:{entries[0].Key}").By(member.Id, member.Username).InGuild(guild.Id).InChannel(checklistChannel));
                Log($"[pass] the test member presses Passes: \"{refused.LastReply.Content}\"");
                refused.LastReply.Content.Should().Be(QaText.AdminsOnly);
                var passed = await Send(dispatcher, AsOwner(FakeInteraction.Button($"{QaRoutes.Check}:pass:{entries[0].Key}")));
                Log($"[pass] the owner presses Passes on \"{entries[0].Name}\": answered with [{string.Join(", ", passed.Responder.Responses.Select(r => r.Kind))}] and no text, the card itself changes");
                passed.Outcome.Should().Be(DispatchOutcome.Handled);
                passed.Responder.Responses.Select(r => r.Kind).Should().Equal(ResponseKind.Deferred);
                var card = await checklistRest.GetMessageAsync(ulong.Parse(Mocker.Resolve<IQaChecklistItemRepository>().FindByKey(entries[0].Key).MessageId));
                Log($"[pass]   card now: {Text(card)}");
                Log($"[pass]   summary now: {Text((await Cards())[0])}");
                Text(card).Should().Contain("Passed by the owner");

                // 4. The owner sends a report from the bug reports panel, so his own report limit is used up...
                var ownerReport = await Report(dispatcher, i => AsOwner(i).InChannel(reportsChannel), "other", "Live check: the owner's report from the panel.");
                Log($"[limit] the owner's report from the panel: answered [{string.Join(", ", ownerReport.Responder.Responses.Select(r => r.Kind))}], private menu removed {ownerReport.Responder.OriginalDeleted}");
                var ownerAgain = await Send(dispatcher, AsOwner(FakeInteraction.Button(QaRoutes.Report)).InChannel(reportsChannel));
                Log($"[limit] the owner presses Report a problem again: \"{ownerAgain.LastReply.Content}\"");
                ownerAgain.LastReply.Content.Should().StartWith("You've sent a report just now");

                // ...then fails three items in a row: each opens the part menu and the form, and links its own report.
                foreach (var entry in entries.Skip(1).Take(3))
                {
                    var menu = await Send(dispatcher, AsOwner(FakeInteraction.Button($"{QaRoutes.Check}:fail:{entry.Key}")));
                    Log($"[fail] Failing on \"{entry.Name}\": {(menu.LastReply.SelectMenu != null ? $"the part menu ({menu.LastReply.SelectMenu.Options.Count} parts)" : $"\"{menu.LastReply.Content}\"")}");
                    menu.LastReply.SelectMenu.Should().NotBeNull("an admin working through the checklist isn't held to the report limit");
                    var form = await Send(dispatcher, AsOwner(FakeInteraction.SelectMenu(menu.LastReply.SelectMenu.CustomId, "admin")));
                    var sent = await Send(dispatcher, AsOwner(FakeInteraction.ModalSubmit(form.Responder.LastModal.CustomId)
                        .WithField(QaRoutes.WhatField, $"Live check: failing \"{entry.Name}\" opened this report.")
                        .WithField(QaRoutes.ExpectedField, "A linked bug report (this is a test; it will be closed).")));
                    var failing = Mocker.Resolve<IQaChecklistItemRepository>().FindByKey(entry.Key);
                    var failingCard = await checklistRest.GetMessageAsync(ulong.Parse(failing.MessageId));
                    Log($"[fail]   sent: \"{sent.LastReply.Content}\"");
                    Log($"[fail]   card now: {Text(failingCard)}");
                    failing.State.Should().Be(QaItemState.Failing);
                    failing.BugReportId.Should().NotBeNull();
                }

                Mocker.Resolve<IQaChecklistItemRepository>().All().Where(r => r.State == QaItemState.Failing).Select(r => r.BugReportId).Should().OnlyHaveUniqueItems().And.HaveCount(3);
                Log($"[fail] summary now: {Text((await Cards())[0])}");
                Save(stateDir, "2-failing", checklist, Mocker.Resolve<IBugReportRepository>());

                // 5. The bug reports channel: the panel, the owner's report card, and the test member's own report.
                var panel = (await reportsRest.GetMessagesAsync(20).FlattenAsync()).First(m => Buttons(m).Contains(QaText.ReportLabel));
                Log($"[reports] panel: {Text(panel)}");

                // The member's is on a server without an access key: it stays there, with a link an admin sends it by.
                UseKey(null);
                var memberSent = await Report(dispatcher, AsMember, "web-app", "Live check: a report from the test member.");
                UseKey(token);
                var kept = Mocker.Resolve<IBugReportRepository>().All().Single(r => r.WhatHappened == "Live check: a report from the test member.");
                var keptCard = Text(await reportsRest.GetMessageAsync(ulong.Parse(kept.MessageId)));
                Log($"[reports] without an access key: {kept.Filing}; card: {keptCard}");
                kept.IssueNumber.Should().BeNull();
                keptCard.Should().Contain("Only on this server").And.Contain($"[{QaText.OpenOnGitHub}](https://github.com/{bugSettings.Repository}/issues/new?");
                keptCard.Split("/issues/new?")[1].Should().NotContain(kept.ReporterName, "the link leaves out who reported it");
                Log($"[reports] the test member's report: answered [{string.Join(", ", memberSent.Responder.Responses.Select(r => r.Kind))}], private menu removed {memberSent.Responder.OriginalDeleted}");
                memberSent.Responder.OriginalDeleted.Should().BeTrue("the card is the answer; the menu replied to the panel, which moves");

                // The panel moves below new posts a few seconds after them. The channel reads top to bottom: the reports
                // in the order they were sent, then the panel, nothing replying to anything, nothing edited for nothing.
                await Task.Delay(TimeSpan.FromSeconds(8));
                var ours = Mocker.Resolve<IBugReportRepository>().All().Select(r => r.MessageId).ToHashSet();
                var cards = (await reportsRest.GetMessagesAsync(50).FlattenAsync()).Where(m => m.Author.Id == host.Client.CurrentUser.Id).OrderBy(m => m.Id).ToList();
                foreach (var m in cards)
                {
                    Log($"[reports]   {(m.EditedTimestamp != null ? "(edited) " : string.Empty)}{(m.Reference != null ? "(a reply) " : string.Empty)}{Text(m)}");
                }

                Buttons(cards.Last()).Should().Contain(QaText.ReportLabel, "the panel stays the newest message");
                cards.Last().EditedTimestamp.Should().BeNull("a moved panel is a new message, never edited");
                cards.Should().OnlyContain(m => m.Reference == null);
                var order = cards.Where(m => ours.Contains(m.Id.ToString())).Select(m => Mocker.Resolve<IBugReportRepository>().All().Single(r => r.MessageId == m.Id.ToString()).Id).ToList();
                order.Should().BeInAscendingOrder().And.HaveCount(ours.Count);

                // 6. The limit: two a day here, two minutes apart.
                var again = await Send(dispatcher, AsMember(FakeInteraction.Button(QaRoutes.Report)));
                Log($"[limit] the test member presses Report a problem again: \"{again.LastReply.Content}\"");
                again.LastReply.Content.Should().StartWith("You've sent a report just now");

                // 7. Everything passes, the failing item last (after the fix): complete.
                foreach (var entry in entries.Skip(2).Append(entries[1]))
                {
                    await Send(dispatcher, AsOwner(FakeInteraction.Button($"{QaRoutes.Check}:pass:{entry.Key}")));
                }

                var state = checklist.State();
                Log($"[complete] {state.Passed} of {state.Total} passed, {state.Failing} failing, complete {state.Complete}, the last by {state.CompletedBy}");
                Log($"[complete]   summary now: {Text((await Cards())[0])}");
                state.Complete.Should().BeTrue();
                Save(stateDir, "3-complete", checklist, Mocker.Resolve<IBugReportRepository>());

                foreach (var report in Mocker.Resolve<IBugReportRepository>().All())
                {
                    Log($"[issues] report #{report.Id} ({report.Component}) by {report.ReporterName}: {report.Filing}{(report.IssueUrl != null ? " " + report.IssueUrl : string.Empty)} | card: {report.FilingProblem ?? report.Filing.ToString()}");
                }

                Log($"[state] saved in {stateDir}: 1-posted.json, 2-failing.json, 3-complete.json");

                // 8. A promotion rehearsal: the next build has the same items under Unreleased, one reworded, one new.
                var items = QaChecklist.Parse(text, tested).Single(v => v.Version == tested).Items;
                var firstStep = $"- **{items[1].Name}**\n  - Steps:\n    1. {items[1].Steps[0]}";
                var promoted = text.Replace("## Unreleased\n", "## Unreleased\n- **Live check new item**\n  - Steps:\n    1. Press Passes.\n  - Expect:\n    - It passed.\n")
                    .Replace(firstStep, firstStep + " Then look again.");
                build = "0.0.0-test.2222222";
                checklist.ChecklistText = () => promoted;
                await checklist.EnsureAsync();

                var after = await Cards();
                Log($"[promotion] the next build ({build}) has {after.Count - 1} item(s); the summary: {Text(after[0])}");

                foreach (var cardAfter in after.Skip(1))
                {
                    Log($"[promotion]   {Text(cardAfter)}");
                }

                var carried = checklist.State();
                carried.Items.Select(i => i.State).Should().Equal(new[] { "Pending" }.Concat(items.Select((_, n) => n == 1 ? "Pending" : "Passed")));
                carried.Should().BeEquivalentTo(new { Total = items.Count + 1, Passed = items.Count - 1, Carried = items.Count - 1 });
                Text(after[0]).Should().Contain($"{items.Count - 1} carried over").And.Contain("2 new or changed");

                // 9. The automated results, as the run records them: a pass with a screenshot on the card, and a failure that
                // files a bug report the way Failing does. An item the owner checks takes no result from it.
                var automated = new QaAutomatedResults(checklist, reports);
                var promotedItems = QaChecklist.Parse(promoted, tested).Single(v => v.Version == tested).Items;
                var automatedItems = promotedItems.Where(i => i.Checker.Automated).ToList();
                var ownerItem = promotedItems.First(i => !i.Checker.Automated);
                var picture = new QaEvidenceFile("live-check.png", DiscordAssets.Bytes(DiscordAssets.TmdbLogo));
                var passOutcome = await automated.RecordAsync(automatedItems[0].Key, new QaAutomatedResult(true, "Live check: what the check read back.", "other", new[] { picture }));
                var failOutcome = await automated.RecordAsync(automatedItems[1].Key, new QaAutomatedResult(false, "Live check: a failing result (this is a test; it will be closed).", "other", Array.Empty<QaEvidenceFile>()));
                var refusedForOwner = await automated.RecordAsync(ownerItem.Key, new QaAutomatedResult(true, "Live check.", "other", Array.Empty<QaEvidenceFile>()));
                var passedCard = await checklistRest.GetMessageAsync(ulong.Parse(Mocker.Resolve<IQaChecklistItemRepository>().FindByKey(automatedItems[0].Key).MessageId));
                var failingRecord = Mocker.Resolve<IQaChecklistItemRepository>().FindByKey(automatedItems[1].Key);
                var gallery = All(passedCard.Components).OfType<MediaGalleryComponent>().SelectMany(g => g.Items).ToList();
                Log($"[automation] pass on \"{automatedItems[0].Name}\": {passOutcome}; card: {Text(passedCard)}; pictures on it {gallery.Count}: {string.Join(", ", gallery.Select(g => g.Media.Url))}");
                Log($"[automation] failure on \"{automatedItems[1].Name}\": {failOutcome}; state {failingRecord.State} by {failingRecord.ByName}, bug report #{failingRecord.BugReportId}");
                Log($"[automation] a result for the owner's \"{ownerItem.Name}\": {refusedForOwner}");
                Log($"[automation] summary now: {Text((await Cards())[0])}");
                Text(passedCard).Should().Contain("Passed automatically").And.Contain("Live check: what the check read back.");

                // A picture in a card is the uploaded file at its Discord address (a card's files aren't listed as attachments).
                gallery.Single().Media.Url.Should().StartWith("https://").And.Contain("live-check.png");
                (failingRecord.State, failingRecord.ByName, failingRecord.BugReportId.HasValue).Should().Be((QaItemState.Failing, QaChecker.AutomationName, true));
                refusedForOwner.Should().Be(QaAutomatedOutcome.NotAutomated);
                Text((await Cards())[0]).Should().Contain("Automated checks:").And.Contain("For you:");

                // The card edited again (a press, a restart): its picture is the same upload, not sent again.
                var firstUpload = gallery.Single().Media.Url.Split('?')[0];
                await checklist.RefreshItemAsync(automatedItems[0].Key);
                var edited = await checklistRest.GetMessageAsync(passedCard.Id);
                var afterEdit = All(edited.Components).OfType<MediaGalleryComponent>().SelectMany(g => g.Items).Single().Media.Url.Split('?')[0];
                Log($"[automation] the card edited again: {(edited.EditedTimestamp > passedCard.EditedTimestamp ? "edited" : "not edited")}; picture {afterEdit} ({(afterEdit == firstUpload ? "the same upload, nothing sent again" : "uploaded again")})");
                afterEdit.Should().Be(firstUpload);
            }
            finally
            {
                // Its checklist channel goes first, with its cards (version 0.0.0, the made-up item, the failing ones) and its
                // group, so nothing below that fails can leave it on the dev server.
                await guildSetup.RemoveQaChecklistAsync();
                var checklistLeft = await gateway.FindTextChannelAsync(QaText.ChecklistChannelName);
                var groupLeft = await gateway.FindCategoryAsync(ChannelLayout.QaCategoryName);
                Log($"[cleanup] the check's own checklist channel and group removed: {checklistLeft == null && groupLeft == null}");

                if (membersRole != null)
                {
                    await gateway.RemoveRoleFromMemberAsync(member.Id, membersRole.Value);
                }

                // This run's report cards go (the dev stack's own reports stay), and its test issues are closed.
                foreach (var report in Mocker.Resolve<IBugReportRepository>().All())
                {
                    if (ulong.TryParse(report.ChannelId, out var channel) && ulong.TryParse(report.MessageId, out var message))
                    {
                        await gateway.DeleteMessageAsync(channel, message);
                    }

                    if (report.IssueNumber is { } number && !string.IsNullOrWhiteSpace(token))
                    {
                        using var close = GitHubIssues.Build(System.Net.Http.HttpMethod.Patch, $"repos/{bugSettings.Repository}/issues/{number}", token, new { state = "closed", state_reason = "not_planned" });
                        using var closed = await new System.Net.Http.HttpClient().SendAsync(close);
                        Log($"[issues] closed #{number}: HTTP {(int)closed.StatusCode}");
                    }
                }

                var (removed, left) = await leftovers.RemoveAsync();
                Log($"[cleanup] removed the {removed} message(s) the check posted in the bug reports channel; left behind: {left}");
                await host.StopAsync();
                if (Directory.Exists(appData))
                {
                    Directory.Delete(appData, true);
                }

                foreach (var problem in problems.Logs.Where(l => !l.Contains("Discord.Net")))
                {
                    Log("[log] " + problem);
                }
            }
        }

        // What GET /api/v1/qa/checklist returns, for docker/qa-gate.py's QA_GATE_FILE.
        // The checklist with at least ItemsNeeded items under Unreleased.
        private static string WithEnoughItems(string text, Version tested)
        {
            const string heading = "## Unreleased\n";

            if (!text.Contains(heading))
            {
                text = text.Insert(text.IndexOf("\n## ", StringComparison.Ordinal) + 1, heading + "\n");
            }

            var has = QaChecklist.Parse(text, tested).SingleOrDefault(v => v.Version == tested)?.Items.Count ?? 0;
            var own = Enumerable.Range(1, Math.Max(0, ItemsNeeded - has))
                .Select(n => $"- **Live check item {n}**\n  - Steps:\n    1. Look at this card.\n  - Expect:\n    - It's here.\n  - Checked automatically: the live upgrade check.\n");

            return text.Replace(heading, heading + string.Concat(own));
        }

        private static void Save(string dir, string name, QaChecklistService checklist, IBugReportRepository reports)
        {
            var state = checklist.State();
            var body = new
            {
                checklist = state,
                bugReports = reports.All().Where(r => state.Versions.Contains(r.Version))
                    .Select(r => new { r.Id, r.Component, r.Version, r.Environment, r.Created, r.ChecklistItemKey, Filing = r.Filing.ToString(), r.FilingProblem, r.IssueNumber, r.IssueUrl }),
                unfiledReports = reports.All().Where(r => r.Filing != BugReportFiling.Filed)
                    .Select(r => new { r.Id, r.Component, r.Version, r.Created, Filing = r.Filing.ToString(), r.FilingProblem, What = r.WhatHappened })
            };

            File.WriteAllText(Path.Combine(dir, name + ".json"), JsonSerializer.Serialize(body, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        }

        private static List<string> Buttons(IMessage message) => All(message.Components).OfType<ButtonComponent>().Select(b => b.Label).ToList();

        private static string Text(IMessage message) =>
            string.Join(" / ", message.Components.OfType<ContainerComponent>().Select(c => string.Join(" ", All(c.Components).OfType<TextDisplayComponent>().Select(t => t.Content)).Replace("\n", " | ")));

        private static string Lines(IMessage message) => string.Join("\n", All(message.Components).OfType<TextDisplayComponent>().Select(t => t.Content));

        private static IEnumerable<IMessageComponent> All(IEnumerable<IMessageComponent> components) =>
            components.SelectMany(c => new[] { c }.Concat(All(c switch
            {
                ActionRowComponent row => row.Components,
                ContainerComponent container => container.Components,
                _ => Enumerable.Empty<IMessageComponent>()
            })));

        // Report a problem from the panel: the part menu, the form, then the report.
        private static async Task<InteractionRun> Report(InteractionDispatcher dispatcher, Func<FakeInteraction, FakeInteraction> who, string part, string what)
        {
            var open = await Send(dispatcher, who(FakeInteraction.Button(QaRoutes.Report)));
            var form = await Send(dispatcher, who(FakeInteraction.SelectMenu(open.LastReply.SelectMenu.CustomId, part)));
            return await Send(dispatcher, who(FakeInteraction.ModalSubmit(form.Responder.LastModal.CustomId)
                .WithField(QaRoutes.WhatField, what)
                .WithField(QaRoutes.ExpectedField, "It reaches the bug reports channel (this is a test; it will be closed).")));
        }

        private static async Task<InteractionRun> Send(InteractionDispatcher dispatcher, FakeInteraction interaction)
        {
            var built = interaction.Build();
            var responder = new RecordingResponder(null, built.ChannelId, built.MessageId, false);
            var outcome = await dispatcher.DispatchAsync(built, responder);
            return new InteractionRun(outcome, responder);
        }

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
