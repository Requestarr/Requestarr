using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Messaging.Commands;
using Requestarr.Core.Audit;
using Requestarr.Core.Availability;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Imports;
using Requestarr.Core.Music;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Imports
{
    // Importing past requests from Requestrr's channels, from recorded channels shaped like Discord's API messages
    // (Recorded/, every case in the real channel's screenshots): who asked for what, matched to Sonarr and Radarr by ID.
    [TestFixture]
    public class RequestrrImportFixture : DbTest
    {
        private const ulong ChannelA = 900000000000100001;
        private const ulong ChannelB = 900000000000100002;
        private const ulong Riley = 900000000000200001;
        private const ulong Sam = 900000000000200002;
        private const ulong Pat = 900000000000200003;
        private const ulong Robin = 900000000000200004;
        private const ulong Watchers = 900000000000400001;
        private const ulong Viewers = 900000000000400002;
        private const int Radarr = 1;
        private const int Sonarr = 2;

        private static readonly Dictionary<ulong, string> Names = new() { [Riley] = "Riley", [Pat] = "Pat", [Robin] = "Robin" };
        private static readonly LibraryTitle Crow = new(11, "The Crow", 1994, 9495, null, true, null, null, null);
        private static readonly LibraryTitle Severance = new(21, "Severance", 2022, null, 371980, false, new[] { 1, 2 }, Array.Empty<int>(), null);
        private static readonly LibraryTitle BreakingBad = new(22, "Breaking Bad", 2008, null, 81189, false, new[] { 1, 2, 3, 4, 5 }, new[] { 2 }, null);
        private static readonly LibraryTitle Nobody = new(12, "A Film Nobody Has", 2025, 999999901, null, false, null, null, null);

        private RecordedChannelHistory _recorded;

        private ImportService Subject => Mocker.Resolve<ImportService>();

        [SetUp]
        public void Setup()
        {
            _recorded = new RecordedChannelHistory(RepoFiles.Path("src", "Requestarr.Core.Test", "Imports", "Recorded"));
            Mocker.GetMock<IChannelHistory>().Setup(h => h.DescribeAsync(It.IsAny<ulong>())).ReturnsAsync((ulong id) => _recorded.Describe(id));

            // The write a confirmation queues runs at once, as the command queue would run it.
            Mocker.GetMock<IManageCommandQueue>()
                .Setup(q => q.Push(It.IsAny<ImportRequestrrCommand>(), It.IsAny<CommandPriority>(), It.IsAny<CommandTrigger>()))
                .Callback<ImportRequestrrCommand, CommandPriority, CommandTrigger>((command, _, _) => Subject.Execute(command));
            Mocker.GetMock<IChannelHistory>().Setup(h => h.ReadAsync(It.IsAny<ulong>(), It.IsAny<ulong?>())).ReturnsAsync((ulong id, ulong? before) => _recorded.Read(id, before));

            Mocker.SetConstant<IRequestRepository>(Mocker.Resolve<RequestRepository>());
            Mocker.SetConstant<IRequestSubscriberRepository>(Mocker.Resolve<RequestSubscriberRepository>());
            Mocker.SetConstant<IRemovalProposalRepository>(Mocker.Resolve<RemovalProposalRepository>());
            Mocker.SetConstant<IRequestarrUserRepository>(Mocker.Resolve<RequestarrUserRepository>());
            Mocker.SetConstant<IUserIdentityRepository>(Mocker.Resolve<UserIdentityRepository>());
            Mocker.SetConstant<IAuditRepository>(Mocker.Resolve<AuditRepository>());
            Mocker.SetConstant<IAuditService>(Mocker.Resolve<AuditService>());
            Mocker.SetConstant<IImportedMessageRepository>(Mocker.Resolve<ImportedMessageRepository>());
            Mocker.SetConstant<IUserManagementService>(Mocker.Resolve<UserManagementService>());

            GivenLibrary(Radarr, Crow);
            GivenLibrary(Sonarr, Severance, BreakingBad);
            Mocker.GetMock<IBackendService>().Setup(b => b.All()).Returns(new List<BackendInstance>
            {
                new() { Id = Radarr, Name = "Radarr (test)", Implementation = BackendImplementations.Radarr, Enable = true, Settings = new BackendSettings() },
                new() { Id = Sonarr, Name = "Sonarr (test)", Implementation = BackendImplementations.Sonarr, Enable = true, Settings = new BackendSettings() }
            });
        }

        private void GivenLibrary(int id, params LibraryTitle[] titles)
        {
            var api = new Mock<IBackendApi>();
            api.Setup(a => a.GetLibraryAsync(It.IsAny<BackendSettings>())).ReturnsAsync(titles.ToList());
            Mocker.GetMock<IBackendService>().Setup(b => b.ApiFor(It.Is<BackendInstance>(i => i.Id == id))).Returns(api.Object);
        }

        private async Task<ImportJobView> Preview(params ulong[] channels)
        {
            var job = await Subject.StartPreviewAsync(channels);

            for (var i = 0; i < 100 && Subject.Job(job.Id).State == ImportJobState.Reading; i++)
            {
                await Task.Delay(50);
            }

            return Subject.Job(job.Id);
        }

        private Task<ImportJobView> PreviewBoth() => Preview(ChannelA, ChannelB);

        // A Requestrr reply in channel A, a minute apart by ID, asked by who (null: no command member recorded).
        private static HistoryMessage Sent(ulong id, ulong? who, string seasons)
        {
            var at = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc).AddMinutes(id % 1000);
            var embed = new HistoryEmbed("Breaking Bad (2008)", "https://www.thetvdb.com/?tab=series&id=81189");

            return new HistoryMessage(id, ChannelA, at, 900000000000300001, true, $"Your request for **{seasons}** of **Breaking Bad** was sent successfully!", new[] { embed }, who, who == Riley ? "Riley" : "Sam", Array.Empty<ulong>(), 3);
        }

        private void GivenChannelA(params HistoryMessage[] messages)
        {
            var newestFirst = messages.OrderByDescending(m => m.Id).ToList();
            Mocker.GetMock<IChannelHistory>().Setup(h => h.ReadAsync(ChannelA, null)).ReturnsAsync(newestFirst);
            Mocker.GetMock<IChannelHistory>().Setup(h => h.ReadAsync(ChannelA, newestFirst.Last().Id)).ReturnsAsync(Array.Empty<HistoryMessage>());
        }

        [Test]
        public void every_requestrr_reply_in_the_channels_is_read_for_what_it_says()
        {
            var source = new RequestrrSource();
            var read = _recorded.Read(ChannelA, null).Concat(_recorded.Read(ChannelB, null)).OrderBy(m => m.Id).Select(source.Read).ToList();

            read.Select(m => m.Kind).Should().Equal(
                SourceMessageKind.NotFound,
                SourceMessageKind.Abandoned,
                SourceMessageKind.AlreadyAvailable,
                SourceMessageKind.Sent,
                SourceMessageKind.Sent,
                SourceMessageKind.Sent,
                SourceMessageKind.Sent,
                SourceMessageKind.Other,
                SourceMessageKind.Sent,
                SourceMessageKind.Finished,
                SourceMessageKind.Sent,
                SourceMessageKind.AlreadyAvailable,
                SourceMessageKind.Sent);
            read[3].Should().BeEquivalentTo(new { Type = ContentType.Tv, Title = "Severance", Year = 2022, TvdbId = 371980, Seasons = Array.Empty<int>(), People = new[] { Riley } }, o => o.ExcludingMissingMembers());
            read[4].Seasons.Should().Equal(2);
            read[6].Should().BeEquivalentTo(new { Type = ContentType.Movie, Title = "The Crow", Year = 1994, TmdbId = 9495, People = new[] { Riley } }, o => o.ExcludingMissingMembers());
            read[9].People.Should().Equal(Riley, Sam);
            read[0].Message.InvokedByName.Should().Be("Sam", "who asked comes from the command's member, never the text");
        }

        [Test]
        public async Task the_preview_is_one_list_of_every_request_matched_or_not_and_writes_nothing()
        {
            var job = await PreviewBoth();
            var plan = job.Plan;

            job.State.Should().Be(ImportJobState.Ready);
            job.Channels.Select(c => (c.Read, c.Done)).Should().Equal((8, true), (5, true));
            plan.Requests.Select(r => (r.Title, r.Instance, r.Requester.Name, r.Outcome)).Should().Equal(
                ("Star Wars: The Last Jedi", null, "Sam", ImportOutcome.AlreadyAvailable),
                ("Severance", "Sonarr (test)", "Riley", ImportOutcome.Sent),
                ("Breaking Bad", "Sonarr (test)", "Riley", ImportOutcome.Sent),
                ("A Film Nobody Has", null, "Sam", ImportOutcome.Sent),
                ("The Crow", "Radarr (test)", "Riley", ImportOutcome.Sent),
                ("Another Lost Film", null, "Riley", ImportOutcome.Sent));
            plan.Requests.Select(r => r.InLibrary).Should().Equal(false, true, true, false, true, false);
            plan.Requests[0].Should().BeEquivalentTo(new { Type = ContentType.Movie, Year = 2017, TmdbId = 181808 }, o => o.ExcludingMissingMembers());
            plan.Requests[0].Followers.Select(f => f.Person.Name).Should().Equal(new[] { "Riley" }, "a second member's already available follows the first");
            plan.Requests[1].Seasons.Should().BeEmpty("all seasons");
            plan.Requests[2].Seasons.Should().Equal(2);
            plan.Requests[4].Followers.Select(f => f.Person.Name).Should().Equal(new[] { "Sam" }, "Riley asking again is the same request");
            plan.Requests[4].Available.Should().Be(new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc));
            plan.NotRequests.Should().Be(2, "a search that found nothing and one left unpicked");
            plan.NoRequester.Should().Be(0);

            Mocker.Resolve<IRequestRepository>().All().Should().BeEmpty("nothing is written before the admin confirms");
            Mocker.Resolve<IRequestarrUserRepository>().All().Should().BeEmpty();
        }

        [Test]
        public async Task the_import_says_its_requests_are_in_while_their_downloads_are_first_checked()
        {
            var job = await PreviewBoth();
            var checking = new TaskCompletionSource<ImportJobView>();
            Mocker.GetMock<IAvailabilityService>().Setup(a => a.CheckAllAsync()).Returns(() =>
            {
                checking.SetResult(Subject.Job(job.Id));

                return Task.CompletedTask;
            });

            var done = await Subject.ConfirmAsync(job.Id, Actor.Web("owner"));
            var during = await checking.Task;

            during.State.Should().Be(ImportJobState.Checking);
            during.Result.Should().Be(done.Result);
            Mocker.Resolve<IRequestRepository>().All().Should().HaveCount(done.Result.Requests, "the requests are there to be found while it checks");
            Subject.Job(job.Id).State.Should().Be(ImportJobState.Imported);
        }

        [Test]
        public async Task confirming_writes_every_request_with_its_old_date_and_a_second_run_adds_nothing()
        {
            var job = await PreviewBoth();
            var done = await Subject.ConfirmAsync(job.Id, Actor.Web("owner"));

            done.Result.Should().Be(new ImportResult(6, 3, 2, 2, 0));
            var requests = Mocker.Resolve<IRequestRepository>().All().OrderBy(r => r.Requested).ToList();
            requests.Select(r => (r.Title, r.Status, r.ExternalItemId, r.BackendId)).Should().Equal(
                ("Star Wars: The Last Jedi", RequestStatus.NotInLibrary, (int?)null, (int?)null),
                ("Severance", RequestStatus.Approved, 21, Sonarr),
                ("Breaking Bad", RequestStatus.Available, 22, Sonarr),
                ("A Film Nobody Has", RequestStatus.NotInLibrary, null, null),
                ("The Crow", RequestStatus.Available, 11, Radarr),
                ("Another Lost Film", RequestStatus.NotInLibrary, null, null));
            requests.Should().OnlyContain(r => r.Status == RequestStatus.NotInLibrary ? !r.IsActive : r.IsActive, "history never blocks a new request");
            requests.Should().OnlyContain(r => r.FirstCheckDue == r.IsTracked && r.SummaryDue == r.IsTracked, "what's still followed is first checked without telling anyone");
            Mocker.GetMock<IAvailabilityService>().Verify(a => a.CheckAllAsync(), Times.Once(), "right after the import, before any of it is posted");
            requests[0].TmdbId.Should().Be(181808);
            requests[1].Requested.Should().Be(new DateTime(2026, 11, 7, 18, 15, 0, DateTimeKind.Utc));
            requests[1].Seasons.Should().Equal(1, 2);
            requests[1].MonitorFutureSeasons.Should().BeTrue();
            requests[4].Fulfilled.Should().Be(new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc));

            var people = Mocker.Resolve<IUserManagementService>();
            var riley = people.FindByDiscordId(Riley);
            var sam = people.FindByDiscordId(Sam);
            requests.Select(r => r.OwnerUserId).Should().Equal(sam.Id, riley.Id, riley.Id, sam.Id, riley.Id, riley.Id);
            new[] { riley, sam }.Should().OnlyContain(u => u.Status == UserStatus.ImportedElsewhere && u.PrivateChannelId == null && u.DiscordRoleId == null,
                "listed, never given a role or channel, and never seen in this server while the bot was away");
            Mocker.Resolve<IRequestSubscriberRepository>().ForRequest(requests[4].Id).Single().UserId.Should().Be(sam.Id);
            Mocker.Resolve<IRequestSubscriberRepository>().ForRequest(requests[0].Id).Single().UserId.Should().Be(riley.Id);

            var history = Mocker.Resolve<IAuditRepository>().ForTarget("request", requests[4].Id.ToString());
            history.Select(e => (e.Action, e.Timestamp)).Should().Equal(
                (ImportService.ImportedAction, new DateTime(2026, 11, 18, 7, 31, 0, DateTimeKind.Utc)),
                ("request.subscribe", new DateTime(2026, 11, 18, 10, 12, 0, DateTimeKind.Utc)),
                ("request.fulfilled", new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc)));
            Requestarr.Core.Portal.PortalText.Action(history[0].Action).Should().Be("Imported from Requestrr");
            Mocker.Resolve<IAuditRepository>().ForAction(ImportService.ImportAction).Single().Detail.Should().StartWith("6 requests (3 not in the library) and 2 followers from Requestrr");

            var again = await PreviewBoth();
            again.Plan.Requests.Should().BeEmpty();
            again.Plan.Follows.Should().BeEmpty();
            again.Plan.Links.Should().BeEmpty();
            again.Plan.NotRequests.Should().Be(0);
            again.Plan.AlreadyImported.Should().Be(12);

            Mocker.GetMock<IDiscordGuildGateway>().Verify(g => g.SendMessageAsync(It.IsAny<ulong>(), It.IsAny<InteractionReply>()), Times.Never(), "nothing is posted");
            Mocker.GetMock<IDiscordGuildGateway>().Verify(g => g.EditMessageAsync(It.IsAny<ulong>(), It.IsAny<ulong>(), It.IsAny<InteractionReply>()), Times.Never());
            Mocker.GetMock<IDiscordGuildGateway>().Verify(g => g.CreateRoleAsync(It.IsAny<string>()), Times.Never(), "nothing is created in Discord");
        }

        [Test]
        public async Task a_title_the_library_gains_later_is_linked_on_the_next_run()
        {
            await Subject.ConfirmAsync((await PreviewBoth()).Id, Actor.Web("owner"));
            GivenLibrary(Radarr, Crow, Nobody);

            var again = await PreviewBoth();
            again.Plan.Links.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Title = "A Film Nobody Has (2025)", Instance = "Radarr (test)", ItemId = 12 }, o => o.ExcludingMissingMembers());
            var done = await Subject.ConfirmAsync(again.Id, Actor.Web("owner"));

            done.Result.Linked.Should().Be(1);
            var linked = Mocker.Resolve<IRequestRepository>().All().Single(r => r.Title == "A Film Nobody Has");
            (linked.Status, linked.BackendId, linked.ExternalItemId).Should().Be((RequestStatus.Approved, Radarr, 12));
            (linked.FirstCheckDue, linked.SummaryDue).Should().Be((true, true));
            Mocker.Resolve<IAuditRepository>().ForTarget("request", linked.Id.ToString()).Last().Action.Should().Be(ImportService.LinkedAction);
        }

        [Test]
        public async Task a_request_up_for_removal_stays_history_until_the_removal_closes()
        {
            await Subject.ConfirmAsync((await PreviewBoth()).Id, Actor.Web("owner"));
            var history = Mocker.Resolve<IRequestRepository>().All().Single(r => r.Title == "A Film Nobody Has");
            var removals = Mocker.Resolve<IRemovalProposalRepository>();
            var removal = removals.Insert(new RemovalProposal { RequestId = history.Id, ContentType = ContentType.Movie, Title = history.Title, Status = RemovalStatus.Voting, Created = DateTime.UtcNow });
            GivenLibrary(Radarr, Crow, Nobody);

            var during = await PreviewBoth();
            during.Plan.Links.Should().BeEmpty("its vote drops only the record, so linking it now would leave the vote about nothing");
            (await Subject.ConfirmAsync(during.Id, Actor.Web("owner"))).Result.Linked.Should().Be(0);
            Mocker.Resolve<IRequestRepository>().Get(history.Id).Status.Should().Be(RequestStatus.NotInLibrary);

            removal.Status = RemovalStatus.Kept;
            removals.Update(removal);

            (await PreviewBoth()).Plan.Links.Should().ContainSingle().Which.RequestId.Should().Be(history.Id);
        }

        [Test]
        public async Task people_are_listed_by_their_current_name_and_where_their_history_came_from()
        {
            GivenServer(Riley);

            await Subject.ConfirmAsync((await PreviewBoth()).Id, Actor.Web("owner"));

            var people = Mocker.Resolve<IUserManagementService>();
            var riley = people.FindByDiscordId(Riley);
            (riley.DisplayName, riley.Status).Should().Be(("Riley Now", UserStatus.Imported));
            people.FindByDiscordId(Sam).Status.Should().Be(UserStatus.ImportedElsewhere, "never seen in this server: not \"left\"");
            riley.ImportedFrom.Should().Be("#recorded-900000000000100001 in Recorded channels (dev)");
        }

        [Test]
        public async Task left_means_seen_in_this_server_before_and_joining_makes_someone_not_onboarded()
        {
            GivenServer(Riley);
            await Subject.ConfirmAsync((await PreviewBoth()).Id, Actor.Web("owner"));
            var people = Mocker.Resolve<IUserManagementService>();

            await people.HandleMemberLeftAsync(Riley);
            await people.HandleMemberLeftAsync(Sam);
            Mocker.GetMock<Requestarr.Core.Access.IAccessRequestRepository>().Setup(r => r.ForMember(It.IsAny<string>())).Returns(new List<Requestarr.Core.Access.AccessRequest>());
            await Mocker.Resolve<MemberNameService>().RefreshAsync(new GuildMember(Sam, "sam", "Sam", null, false, Array.Empty<ulong>()));

            people.FindByDiscordId(Riley).Status.Should().Be(UserStatus.ImportedLeft, "seen here, then gone");
            people.FindByDiscordId(Sam).Status.Should().Be(UserStatus.Imported, "joined: in the server, not onboarded");
            Mocker.GetMock<IDiscordGuildGateway>().Verify(g => g.SendMessageAsync(It.IsAny<ulong>(), It.IsAny<InteractionReply>()), Times.Never(), "no admin notice for someone who never joined Requestarr");
        }

        // Requestarr's Discord server, with the given people in it (and nobody else).
        private void GivenServer(params ulong[] members)
        {
            var gateway = Mocker.GetMock<IDiscordGuildGateway>();
            gateway.SetupGet(g => g.IsConnected).Returns(true);
            gateway.Setup(g => g.GetMemberAsync(It.IsAny<ulong>())).ReturnsAsync((ulong id) =>
                members.Contains(id) ? new GuildMember(id, "riley", "Riley Now", null, false, Array.Empty<ulong>()) : null);
        }

        [Test]
        public async Task history_stays_history_when_someone_has_requested_the_title_since()
        {
            await Subject.ConfirmAsync((await PreviewBoth()).Id, Actor.Web("owner"));
            var owner = Mocker.Resolve<IUserManagementService>().FindByDiscordId(Sam);
            Mocker.Resolve<IRequestRepository>().Insert(new Request
            {
                OwnerUserId = owner.Id, ContentType = ContentType.Movie, Title = "A Film Nobody Has", TmdbId = 999999901, BackendId = Radarr, ExternalItemId = 12, Status = RequestStatus.Approved, Requested = DateTime.UtcNow
            });
            GivenLibrary(Radarr, Crow, Nobody);

            (await PreviewBoth()).Plan.Links.Should().BeEmpty("the newer request is the live one");
        }

        [Test]
        public async Task an_already_available_reply_never_widens_the_seasons_asked_for()
        {
            GivenChannelA(Sent(900000000001000101, Riley, "season 2"), Available(900000000001000102, Sam));

            var request = (await Preview(ChannelA)).Plan.Requests.Single();

            request.Seasons.Should().Equal(2);
            request.Followers.Select(f => f.Person.Name).Should().Equal("Sam");
        }

        [Test]
        public async Task a_show_named_only_by_the_movie_database_is_found_again_and_takes_its_tvdb_id_when_linked()
        {
            GivenChannelA(Show(900000000001000101, Riley));
            await Subject.ConfirmAsync((await Preview(ChannelA)).Id, Actor.Web("owner"));

            GivenChannelA(Show(900000000001000101, Riley), Show(900000000001000102, Sam));
            var again = (await Preview(ChannelA)).Plan;
            again.Requests.Should().BeEmpty("the earlier import's request is the same show");
            again.Follows.Single().Followers.Select(f => f.Person.Name).Should().Equal("Sam");

            GivenLibrary(Sonarr, Severance, BreakingBad, new LibraryTitle(23, "Lost Show", 2020, 500001, 600001, false, new[] { 1 }, Array.Empty<int>(), null));
            await Subject.ConfirmAsync((await Preview(ChannelA)).Id, Actor.Web("owner"));

            var linked = Mocker.Resolve<IRequestRepository>().All().Single(r => r.Title == "Lost Show");
            (linked.Status, linked.TvdbId, linked.ExternalItemId).Should().Be((RequestStatus.Approved, 600001, 23));
        }

        [Test]
        public async Task someone_only_imported_cant_be_suspended_or_given_access_until_onboarded()
        {
            await Subject.ConfirmAsync((await PreviewBoth()).Id, Actor.Web("owner"));
            var people = Mocker.Resolve<IUserManagementService>();

            (await people.SuspendAsync(Riley, Actor.Web("owner"))).Message.Should().Be(Requestarr.Core.Discord.DiscordText.NotOnboarded);
            people.SetAccess(Riley, ContentType.Movie, AccessState.AutoApprove, Actor.Web("owner")).Success.Should().BeFalse();
            people.FindByDiscordId(Riley).Status.Should().Be(UserStatus.ImportedElsewhere);
        }

        // Requestrr's card for an artist links MusicBrainz: the artist is imported as all its albums, linked to the Lidarr
        // that has it, by Requestarr's number for it.
        [Test]
        public async Task an_artist_asked_for_in_requestrr_is_imported_as_all_its_albums_from_the_lidarr_that_has_it()
        {
            const int Lidarr = 3;
            const string Radiohead = "a74b1b7f-71a5-4011-9441-d0b5e4122711";
            Mocker.SetConstant<IMusicKeyRepository>(Mocker.Resolve<MusicKeyRepository>());
            Mocker.SetConstant<IMusicKeyService>(Mocker.Resolve<MusicKeyService>());
            GivenLibrary(Lidarr, new LibraryTitle(31, "Radiohead", null, null, null, true, new List<int>(), new List<int>(), null) { MusicBrainzId = Radiohead });
            Mocker.GetMock<IBackendService>().Setup(b => b.All()).Returns(new List<BackendInstance>
            {
                new() { Id = Lidarr, Name = "Lidarr (test)", Implementation = BackendImplementations.Lidarr, Enable = true, Settings = new BackendSettings() }
            });
            var card = new HistoryEmbed("Radiohead", $"https://musicbrainz.org/artist/{Radiohead}");
            GivenChannelA(new HistoryMessage(900000000001000501, ChannelA, new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc), 900000000000300001, true, "Your request for **Radiohead** was sent successfully!", new[] { card }, Riley, "Riley", Array.Empty<ulong>(), 3));

            await Subject.ConfirmAsync((await Preview(ChannelA)).Id, Actor.Web("owner"));

            var request = Mocker.Resolve<IRequestRepository>().All().Single();
            (request.ContentType, request.Status, request.BackendId, request.ExternalItemId).Should().Be((ContentType.Music, RequestStatus.Available, Lidarr, 31));
            (request.AllSeasons, request.MusicBrainzId, request.ArtistKey).Should().Be((true, Radiohead, Mocker.Resolve<IMusicKeyService>().KeyFor(Radiohead)));
        }

        // "Already available" for Breaking Bad in channel A, asked by who.
        private static HistoryMessage Available(ulong id, ulong who)
        {
            var at = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc).AddMinutes(id % 1000);
            var embed = new HistoryEmbed("Breaking Bad (2008)", "https://www.thetvdb.com/?tab=series&id=81189");

            return new HistoryMessage(id, ChannelA, at, 900000000000300001, true, "This show is already available, enjoy!", new[] { embed }, who, who == Riley ? "Riley" : "Sam", Array.Empty<ulong>(), 3);
        }

        // A show request in channel A whose card links The Movie Database's TV page only.
        private static HistoryMessage Show(ulong id, ulong who)
        {
            var at = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc).AddMinutes(id % 1000);
            var embed = new HistoryEmbed("Lost Show (2020)", "https://www.themoviedb.org/tv/500001");

            return new HistoryMessage(id, ChannelA, at, 900000000000300001, true, "Your request for **all seasons** of **Lost Show** was sent successfully!", new[] { embed }, who, who == Riley ? "Riley" : "Sam", Array.Empty<ulong>(), 3);
        }

        [Test]
        public async Task asking_for_a_title_requestarr_already_has_a_request_for_follows_it_instead()
        {
            // Waiting for approval (no Sonarr item yet), on another Sonarr: still the same title, by its TheTVDB ID.
            const int OtherSonarr = 3;
            var member = Mocker.Resolve<IUserManagementService>().EnsureAdminUser(900000000000200009, "jo", "Jo");
            var existing = Mocker.Resolve<IRequestRepository>().Insert(new Request
            {
                OwnerUserId = member.Id, ContentType = ContentType.Tv, Title = "Breaking Bad", TvdbId = 81189, BackendId = OtherSonarr, Status = RequestStatus.Pending, Requested = DateTime.UtcNow
            });

            var plan = (await PreviewBoth()).Plan;

            plan.Requests.Select(r => r.Title).Should().NotContain("Breaking Bad");
            plan.Follows.Single().Should().BeEquivalentTo(new { RequestId = existing.Id, Requester = "Jo", Followers = new[] { new { Person = new { Name = "Riley" } } } }, o => o.ExcludingMissingMembers());
        }

        [Test]
        public async Task a_show_recorded_from_a_flag_becomes_the_old_requesters_own_request_with_its_followers()
        {
            var flagger = Mocker.Resolve<IUserManagementService>().EnsureAdminUser(900000000000200010, "kim", "Kim");
            var record = Mocker.Resolve<IRequestRepository>().Insert(new Request
            {
                OwnerUserId = Request.NoRequester, ContentType = ContentType.Tv, Title = "Breaking Bad", TvdbId = 81189, BackendId = Sonarr, ExternalItemId = 22,
                Status = RequestStatus.Available, Requested = DateTime.UtcNow
            });
            Mocker.Resolve<IRequestSubscriberRepository>().Insert(new RequestSubscriber { RequestId = record.Id, UserId = flagger.Id, Added = DateTime.UtcNow });

            var job = await PreviewBoth();

            job.Plan.Requests.Should().Contain(r => r.Title == "Breaking Bad" && r.Requester.Name == "Riley");
            job.Plan.Follows.Should().NotContain(f => f.RequestId == record.Id);

            await Subject.ConfirmAsync(job.Id, Actor.Web("owner"));

            var taken = Mocker.Resolve<IRequestRepository>().ForTitle(ContentType.Tv, 81189).Should().ContainSingle().Subject;
            taken.Id.Should().Be(record.Id, "the same record, so the flag's follow and Unfollow stay with it");
            taken.OwnerUserId.Should().Be(Mocker.Resolve<IUserManagementService>().FindByDiscordId(Riley).Id);
            taken.Imported.Should().BeTrue();
            Mocker.Resolve<IRequestSubscriberRepository>().ForRequest(record.Id).Select(f => f.UserId).Should().Contain(flagger.Id);
        }

        [Test]
        public async Task seasons_asked_for_later_join_the_request_and_a_repeat_adds_nothing()
        {
            GivenChannelA(
                Sent(900000000001000101, Riley, "season 2"),
                Sent(900000000001000102, Riley, "season 3"),
                Sent(900000000001000103, Sam, "season 4"),
                Sent(900000000001000104, Riley, "season 2"),
                Sent(900000000001000105, null, "season 5"));

            var plan = (await Preview(ChannelA)).Plan;

            var request = plan.Requests.Single();
            request.Requester.Name.Should().Be("Riley");
            request.Seasons.Should().Equal(2, 3, 4);
            request.Followers.Select(f => f.Person.Name).Should().Equal("Sam");
            plan.NoRequester.Should().Be(1);
        }

        [Test]
        public async Task confirming_twice_at_once_writes_once()
        {
            var job = await PreviewBoth();

            var both = await Task.WhenAll(Subject.ConfirmAsync(job.Id, Actor.Web("owner")), Subject.ConfirmAsync(job.Id, Actor.Web("owner")));

            Mocker.Resolve<IRequestRepository>().All().Should().HaveCount(6);
            Mocker.Resolve<IAuditRepository>().All().Count(e => e.Action == ImportService.ImportAction).Should().Be(1);
            both.Select(v => v.Result.Requests).Should().Equal(6, 6);
        }

        [Test]
        public async Task a_channel_the_bot_cant_read_is_explained_and_nothing_is_read()
        {
            Mocker.GetMock<IChannelHistory>().Setup(h => h.DescribeAsync(ChannelA)).ReturnsAsync(new ImportChannel(ChannelA, "Old server", "media-requests", false, ImportText.NoMessageContent));

            var job = await Subject.StartPreviewAsync(new[] { ChannelA });

            job.State.Should().Be(ImportJobState.Failed);
            job.Problem.Should().Contain("Message Content Intent").And.Contain("Developer Portal");
            ImportText.CantSee("media-requests", "Old server").Should().Contain("View Channel").And.Contain("Read Message History");
            ImportText.NotFound("https://discord.com/invite").Should().Contain("isn't in that channel's server").And.Contain("https://discord.com/invite");
            Mocker.GetMock<IChannelHistory>().Verify(h => h.ReadAsync(It.IsAny<ulong>(), It.IsAny<ulong?>()), Times.Never());
        }

        [Test]
        public async Task channels_where_requestrr_answered_are_marked_and_each_is_looked_at_once()
        {
            const ulong Chat = 900000000000100099;
            var chatter = new HistoryMessage(900000000001009901, Chat, DateTime.UtcNow, Riley, false, "anyone up for a game?", Array.Empty<HistoryEmbed>(), null, null, Array.Empty<ulong>(), 0);
            Mocker.GetMock<IChannelHistory>().Setup(h => h.ReadableChannelsAsync()).ReturnsAsync(new[]
            {
                new ImportChannel(ChannelA, "Old server", "media-requests", true, null),
                new ImportChannel(Chat, "Old server", "general", true, null)
            });
            Mocker.GetMock<IChannelHistory>().Setup(h => h.ReadAsync(Chat, null)).ReturnsAsync(new[] { chatter });

            var channels = await Subject.ReadableChannelsAsync();
            await Subject.ReadableChannelsAsync();

            channels.Select(c => (c.Name, c.HasSourceReplies)).Should().Equal(("media-requests", true), ("general", false));
            Mocker.GetMock<IChannelHistory>().Verify(h => h.ReadAsync(ChannelA, null), Times.Once());
        }

        [Test]
        public async Task a_channel_picked_again_is_read_once_until_an_import_runs()
        {
            GivenChannelA(Sent(900000000001000001, Riley, "season 1"));

            await Preview(ChannelA);
            await PreviewBoth();
            var again = await Preview(ChannelA);

            again.Channels.Single().Read.Should().Be(1);
            Mocker.GetMock<IChannelHistory>().Verify(h => h.ReadAsync(ChannelA, null), Times.Once());

            await Subject.ConfirmAsync(again.Id, Actor.Web("owner"));
            await Preview(ChannelA);

            Mocker.GetMock<IChannelHistory>().Verify(h => h.ReadAsync(ChannelA, null), Times.Exactly(2));
        }

        [Test]
        public async Task replies_whose_text_discord_withholds_warn_that_message_content_is_off()
        {
            var withheld = new HistoryMessage(900000000001000099, ChannelA, DateTime.UtcNow, 900000000000300001, true, string.Empty, Array.Empty<HistoryEmbed>(), Riley, "Riley", Array.Empty<ulong>(), 0);
            Mocker.GetMock<IChannelHistory>().Setup(h => h.ReadAsync(ChannelA, null)).ReturnsAsync(new[] { withheld });
            Mocker.GetMock<IChannelHistory>().Setup(h => h.ReadAsync(ChannelA, withheld.Id)).ReturnsAsync(Array.Empty<HistoryMessage>());

            var job = await Preview(ChannelA);

            job.Warning.Should().Be(ImportText.NoMessageContent);
        }

        // The old server's Watchers role, held by the people given.
        private void GivenWatchers(params ulong[] holders) => GivenRole(Watchers, "Watchers", holders);

        private void GivenRole(ulong roleId, string name, params ulong[] holders)
        {
            Mocker.GetMock<IChannelHistory>().Setup(h => h.DescribeRoleAsync(roleId)).ReturnsAsync(new ImportRole(roleId, "Old server", name, true, null));
            Mocker.GetMock<IChannelHistory>().Setup(h => h.RoleMembersAsync(roleId))
                .ReturnsAsync(holders.Select(id => new ImportPerson(id, Names.GetValueOrDefault(id, $"Member {id % 1000}"), null)).ToList());
        }

        private Task<ImportJobView> PreviewWithWatchers(params ulong[] channels) => PreviewWithRoles(channels, Watchers);

        private async Task<ImportJobView> PreviewWithRoles(IReadOnlyList<ulong> channels, params ulong[] roles)
        {
            var job = await Subject.StartPreviewAsync(channels, roles);

            for (var i = 0; i < 100 && Subject.Job(job.Id).State == ImportJobState.Reading; i++)
            {
                await Task.Delay(50);
            }

            return Subject.Job(job.Id);
        }

        private void NothingDoneInDiscord()
        {
            Mocker.GetMock<IDiscordGuildGateway>().Verify(g => g.SendMessageAsync(It.IsAny<ulong>(), It.IsAny<InteractionReply>()), Times.Never(), "nobody is messaged");
            Mocker.GetMock<IDiscordGuildGateway>().Verify(g => g.CreateRoleAsync(It.IsAny<string>()), Times.Never(), "nothing is created in Discord");
        }

        [Test]
        public async Task a_role_alone_brings_everyone_holding_it_in_as_imported_with_no_requests()
        {
            GivenServer(Pat);
            GivenWatchers(Pat, Robin);

            var job = await PreviewWithWatchers();
            job.Roles.Single().Should().Be(new ImportRoleProgress(Watchers, 2, true));
            job.Plan.Requests.Should().BeEmpty();
            job.Plan.People.Select(p => (p.Person.Name, p.Source)).Should().Equal(("Pat", "@Watchers in Old server"), ("Robin", "@Watchers in Old server"));

            var done = await Subject.ConfirmAsync(job.Id, Actor.Web("owner"));

            done.Result.Should().Be(new ImportResult(0, 0, 0, 2, 0));
            var people = Mocker.Resolve<IUserManagementService>();
            var pat = people.FindByDiscordId(Pat);
            (pat.Status, pat.ImportedFrom, pat.PrivateChannelId, pat.DiscordRoleId).Should().Be((UserStatus.Imported, "@Watchers in Old server", (string)null, (string)null));
            people.FindByDiscordId(Robin).Status.Should().Be(UserStatus.ImportedElsewhere, "never seen in this server, as for people found in channels");
            Mocker.Resolve<IRequestRepository>().All().Should().BeEmpty();
            Mocker.Resolve<IAuditRepository>().ForAction(ImportService.ImportAction).Single().Detail.Should().Contain("(@Watchers)").And.Contain("2 people not members yet");
            NothingDoneInDiscord();
        }

        [Test]
        public async Task channels_and_a_role_together_list_each_person_once()
        {
            GivenWatchers(Riley, Pat);

            var job = await PreviewWithWatchers(ChannelA, ChannelB);
            job.Plan.People.Select(p => p.Person.DiscordId).Should().Equal(new[] { Pat }, "Riley is already a requester in the channels");
            var done = await Subject.ConfirmAsync(job.Id, Actor.Web("owner"));

            done.Result.People.Should().Be(3, "Riley, Sam and Pat, each once");
            Mocker.Resolve<IRequestarrUserRepository>().All().Should().HaveCount(3);
            Mocker.Resolve<IUserManagementService>().FindByDiscordId(Riley).ImportedFrom.Should().StartWith("#", "where they first asked comes before the role");
            NothingDoneInDiscord();
        }

        [Test]
        public async Task running_again_adds_new_holders_only_and_keeps_anyone_who_lost_the_role()
        {
            GivenWatchers(Pat);
            await Subject.ConfirmAsync((await PreviewWithWatchers()).Id, Actor.Web("owner"));
            var pat = Mocker.Resolve<IUserManagementService>().FindByDiscordId(Pat);

            GivenWatchers(Pat, Robin);
            var again = await PreviewWithWatchers();
            again.Plan.People.Single(p => p.Person.DiscordId == Pat).Person.UserId.Should().Be(pat.Id, "already known");
            (await Subject.ConfirmAsync(again.Id, Actor.Web("owner"))).Result.People.Should().Be(1);

            GivenWatchers(Robin);
            (await Subject.ConfirmAsync((await PreviewWithWatchers()).Id, Actor.Web("owner"))).Result.People.Should().Be(0);

            Mocker.Resolve<IRequestarrUserRepository>().All().Select(u => u.DisplayName).Should().BeEquivalentTo("Pat", "Robin");
        }

        [Test]
        public async Task two_roles_held_by_the_same_person_list_them_once()
        {
            GivenWatchers(Pat, Robin);
            GivenRole(Viewers, "Viewers", Robin, Riley);

            var job = await PreviewWithRoles(Array.Empty<ulong>(), Watchers, Viewers);
            job.Plan.People.Select(p => (p.Person.Name, p.Source)).Should().Equal(("Pat", "@Watchers in Old server"), ("Robin", "@Watchers in Old server"), ("Riley", "@Viewers in Old server"));
            (await Subject.ConfirmAsync(job.Id, Actor.Web("owner"))).Result.People.Should().Be(3);

            Mocker.Resolve<IRequestarrUserRepository>().All().Should().HaveCount(3);
        }

        [Test]
        public async Task a_big_role_is_checked_against_the_servers_member_list_read_once()
        {
            var holders = Enumerable.Range(1, 150).Select(i => 900000000000500000 + (ulong)i).ToArray();
            var inServer = holders.Take(10).Select(id => new GuildMember(id, "member", "Member Now", null, false, Array.Empty<ulong>())).ToList();
            var gateway = Mocker.GetMock<IDiscordGuildGateway>();
            gateway.SetupGet(g => g.IsConnected).Returns(true);
            gateway.Setup(g => g.GetMembersAsync()).ReturnsAsync(inServer);
            GivenWatchers(holders);

            var done = await Subject.ConfirmAsync((await PreviewWithWatchers()).Id, Actor.Web("owner"));

            done.Result.People.Should().Be(150);
            Mocker.Resolve<IRequestarrUserRepository>().All().Count(u => u.Status == UserStatus.Imported).Should().Be(10, "the ones in Requestarr's server");
            gateway.Verify(g => g.GetMembersAsync(), Times.Once());
            gateway.Verify(g => g.GetMemberAsync(It.IsAny<ulong>()), Times.Never(), "not one call a person");
        }

        [Test]
        public async Task nothing_chosen_or_a_role_the_bot_cant_find_is_explained()
        {
            var none = await Subject.StartPreviewAsync(Array.Empty<ulong>(), Array.Empty<ulong>());
            Mocker.GetMock<IChannelHistory>().Setup(h => h.DescribeRoleAsync(Watchers)).ReturnsAsync(new ImportRole(Watchers, null, null, false, ImportText.RoleNotFound));
            var missing = await Subject.StartPreviewAsync(Array.Empty<ulong>(), new[] { Watchers });

            (none.State, none.Problem).Should().Be((ImportJobState.Failed, ImportText.NoChannels));
            (missing.State, missing.Problem).Should().Be((ImportJobState.Failed, ImportText.RoleNotFound));
            Mocker.GetMock<IChannelHistory>().Verify(h => h.RoleMembersAsync(It.IsAny<ulong>()), Times.Never());
        }
    }
}
