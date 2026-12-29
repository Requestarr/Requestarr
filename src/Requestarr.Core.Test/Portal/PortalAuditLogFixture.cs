using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using Requestarr.Core.Access;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Library;
using Requestarr.Core.Portal;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Portal
{
    // The audit log page and the header search, from a real database.
    [TestFixture]
    public class PortalAuditLogFixture : DbTest
    {
        private static readonly DateTime Start = new(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);

        private RequestarrUser _alice;
        private Request _dune;

        private PortalAuditLog Subject => Mocker.Resolve<PortalAuditLog>();

        [SetUp]
        public void SetUp()
        {
            Mocker.SetConstant<IRequestRepository>(Mocker.Resolve<RequestRepository>());
            Mocker.SetConstant<IRequestSubscriberRepository>(Mocker.Resolve<RequestSubscriberRepository>());
            Mocker.SetConstant<IRequestarrUserRepository>(Mocker.Resolve<RequestarrUserRepository>());
            Mocker.SetConstant<IUserIdentityRepository>(Mocker.Resolve<UserIdentityRepository>());
            Mocker.SetConstant<IUserMediaAccessRepository>(Mocker.Resolve<UserMediaAccessRepository>());
            Mocker.SetConstant<IBackendRepository>(Mocker.Resolve<BackendRepository>());
            Mocker.SetConstant<IAuditRepository>(Mocker.Resolve<AuditRepository>());
            Mocker.SetConstant<IRemovalProposalRepository>(Mocker.Resolve<RemovalProposalRepository>());
            Mocker.SetConstant<IRemovalFlagRepository>(Mocker.Resolve<RemovalFlagRepository>());
            Mocker.SetConstant<IAccessRequestRepository>(Mocker.Resolve<AccessRequestRepository>());
            Mocker.SetConstant<Requestarr.Core.Anime.ILanguageSwitchRepository>(Mocker.Resolve<Requestarr.Core.Anime.LanguageSwitchRepository>());
            Mocker.SetConstant<Requestarr.Core.Music.IQualitySwitchRepository>(Mocker.Resolve<Requestarr.Core.Music.QualitySwitchRepository>());
            Mocker.SetConstant<Requestarr.Core.MediaServers.IMediaServerAccountRepository>(Mocker.Resolve<Requestarr.Core.MediaServers.MediaServerAccountRepository>());
            Mocker.GetMock<ILibraryTitles>().Setup(t => t.KnownAsync(It.IsAny<IReadOnlyCollection<BackendInstance>>())).ReturnsAsync(new[]
            {
                new KnownLibrary(new BackendInstance { Id = 4 }, new[] { new LibraryTitle(9, "Heat", 1995, 1, null, true, null, null, null) })
            });
            Mocker.SetConstant<IPortalQueries>(Mocker.Resolve<PortalQueries>());

            _alice = Db.Insert(new RequestarrUser { DisplayName = "Alice", Status = UserStatus.Active, Added = Start });
            _dune = Db.Insert(new Request { Title = "Dune", Year = 2021, ContentType = ContentType.Movie, OwnerUserId = _alice.Id, Status = RequestStatus.Pending, Requested = Start });

            Audited("request", _dune.Id, "request.create", $"discord:1 (alice)", 0, _alice.Id);
            Audited("request", _dune.Id, "request.approve", "web:owner", 24);
            Audited("user", _alice.Id, "user.quota", "web:owner", 48);
            Audited("settings", 0, "settings.change", "web:owner", 72);
        }

        private void Audited(string target, int id, string action, string actor, int hours, int? actorUserId = null) =>
            Db.Insert(new AuditEntry { TargetType = target, TargetId = id.ToString(), Action = action, Actor = actor, ActorUserId = actorUserId, Timestamp = Start.AddHours(hours) });

        private static PortalAuditFilter Filter(string member = null, string title = null, string action = null, DateTime? from = null, DateTime? to = null, string kind = null) =>
            new(member, title, action, from, to, kind);

        [Test]
        public void everything_shows_newest_first_with_the_page_it_opens()
        {
            var entries = Subject.Find(Filter());

            entries.Select(e => e.What).Should().Equal("Setting changed", "Limit changed", "Approved", "Requested");
            entries[2].About.Should().Be("Dune (2021)");
            entries[2].RequestId.Should().Be(_dune.Id);
            entries[1].MemberId.Should().Be(_alice.Id);
        }

        [TestCase("title", "4:9", "Heat (1995) on Plex: it's missing", "Heat (1995)", 9)]
        [TestCase("title", "4:8", "Mission: Impossible (1996) on Plex: it's missing", "Mission: Impossible (1996)", null)]
        [TestCase("title", "4:8", "Radiohead: moved back from Somebody (2020)", "Radiohead", null)]
        [TestCase("episode", "3", "Severance (2022) S1E2 on Sonarr: Picture problem; NoRecord; Searching", "Severance (2022)", null)]
        public void what_a_member_asked_for_a_title_names_it_and_opens_its_page_while_its_there(string type, string target, string detail, string about, int? item)
        {
            Db.Insert(new AuditEntry { TargetType = type, TargetId = target, Action = "episode.flag", Actor = "discord:1 (alice)", ActorUserId = _alice.Id, Detail = detail, Timestamp = Start.AddHours(90) });

            var entry = Subject.Find(Filter(title: about))[0];

            entry.Should().BeEquivalentTo(new { What = "Asked to replace", Who = "Alice", About = about, RequestId = (int?)null });
            entry.Library.Should().Be(item == null ? null : new PortalLibraryRef(4, item.Value));
            entry.Detail.Should().NotContain("; ");
        }

        [Test]
        public void a_requested_titles_entry_opens_its_request()
        {
            _dune.BackendId = 4;
            _dune.ExternalItemId = 9;
            Db.Update(_dune);
            Db.Insert(new AuditEntry { TargetType = "title", TargetId = "4:9", Action = "mediaserver.fix", Actor = "discord:1 (alice)", Detail = "Dune (2021) on Plex", Timestamp = Start.AddHours(90) });

            Subject.Find(Filter())[0].Should().BeEquivalentTo(new { About = "Dune (2021)", RequestId = _dune.Id, Library = (PortalLibraryRef)null });
        }

        [Test]
        public void filters_find_by_member_title_action_and_day()
        {
            Subject.Find(Filter(member: "alice")).Select(e => e.What).Should().Equal("Limit changed", "Requested");
            Subject.Find(Filter(title: "dune")).Select(e => e.What).Should().Equal("Approved", "Requested");
            Subject.Find(Filter(action: "approved")).Should().ContainSingle();
            Subject.Find(Filter(from: Start.AddHours(24), to: Start.AddHours(49))).Select(e => e.What).Should().Equal("Limit changed", "Approved");
        }

        [Test]
        public void settings_changes_are_the_changes_to_the_settings_and_the_instances()
        {
            Audited("instance", 1, "instance.change", "web:owner", 96);

            Subject.Find(Filter(kind: PortalAuditLog.SettingsChanges)).Select(e => e.What).Should().Equal("Instance changed", "Setting changed");
        }

        [Test]
        public void a_deleted_records_entries_keep_its_title_and_are_found_by_it()
        {
            Db.Insert(new AuditEntry { TargetType = "request", TargetId = _dune.Id.ToString(), Action = RequestService.DeleteRecordAction, Actor = "web:owner", Detail = "Dune (2021)", Timestamp = Start.AddHours(96) });
            Db.Delete(_dune);

            var found = Subject.Find(Filter(title: "dune"));

            found.Select(e => e.What).Should().Equal("Record deleted", "Approved", "Requested");
            found.Select(e => e.About).Should().OnlyContain(about => about == "Dune (2021)");
        }

        [Test]
        public void the_header_search_finds_requests_by_title_and_members_by_name()
        {
            var found = Subject.Search("du");

            found.Requests.Should().ContainSingle().Which.Id.Should().Be(_dune.Id);
            found.Members.Should().BeEmpty();
            Subject.Search("ali").Members.Should().ContainSingle().Which.Name.Should().Be("Alice");
        }

        [Test]
        public void a_member_is_found_by_their_discord_id_and_by_a_name_they_had_before()
        {
            Db.Insert(new UserIdentity { UserId = _alice.Id, Provider = UserIdentity.DiscordProvider, ExternalId = "1", Username = "alice", Linked = Start });
            Audited("user", _alice.Id, MemberNameService.RenameAction, "discord:1 (alice)", 96, _alice.Id);
            var rename = Mocker.Resolve<IAuditRepository>().All().Last();
            rename.Detail = "from \"Ally\" to \"Alice\"; Discord username from @ally to @alice";
            Mocker.Resolve<IAuditRepository>().Update(rename);

            Subject.Search("1").Members.Should().ContainSingle().Which.DiscordId.Should().Be("1");
            Subject.Search("ally").Members.Should().ContainSingle().Which.Name.Should().Be("Alice", "a former name finds them as they're called now");
            Subject.Search("12").Members.Should().BeEmpty("a Discord ID is matched whole");
        }

        [Test]
        public void an_entry_that_recorded_only_a_discord_account_shows_that_members_name_now()
        {
            Db.Insert(new UserIdentity { UserId = _alice.Id, Provider = UserIdentity.DiscordProvider, ExternalId = "1", Username = "alice", Linked = Start });
            Audited("settings", 0, "qa.pass", "discord:1 (ally)", 120);

            Subject.Find(Filter())[0].Who.Should().Be("Alice");
        }
    }
}
