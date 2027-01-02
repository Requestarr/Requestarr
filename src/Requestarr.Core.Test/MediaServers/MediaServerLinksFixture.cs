using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Audit;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.MediaServers
{
    // Links changed and undone, with the sharing that follows them, on a server that keeps its shares: every test reads
    // back what the server is left with.
    [TestFixture]
    public class MediaServerLinksFixture : DbTest<MediaServerLinks, MediaServerAccount>
    {
        private static readonly Actor Admin = Actor.Web("admin");

        private Dictionary<string, MediaServerShare> _shares;
        private MediaServerShare _owner;

        // Shares changed, ended or made on the server.
        private int _changes;
        private bool _isDown;
        private int _invites;

        // The connection's own setting for someone new.
        private bool _allowsDownloads;

        // Ending a share is done, but its answer never comes.
        private bool _losesAnswer;

        // An account the server won't share with.
        private string _refused;
        private MediaServerSharing _sharing;

        [SetUp]
        public void Setup()
        {
            _shares = new Dictionary<string, MediaServerShare>();
            _owner = null;
            _changes = 0;
            _isDown = false;
            _invites = 0;
            _allowsDownloads = false;
            _losesAnswer = false;
            _refused = null;

            Mocker.SetConstant<IRequestarrUserRepository>(Mocker.Resolve<RequestarrUserRepository>());
            Mocker.SetConstant<IUserIdentityRepository>(Mocker.Resolve<UserIdentityRepository>());
            Mocker.SetConstant<IUserMediaAccessRepository>(Mocker.Resolve<UserMediaAccessRepository>());
            Mocker.SetConstant<IMediaServerAccountRepository>(Mocker.Resolve<MediaServerAccountRepository>());
            Mocker.SetConstant<IAuditRepository>(Mocker.Resolve<AuditRepository>());
            Mocker.SetConstant<IAuditService>(Mocker.Resolve<AuditService>());
            UseServer();
            Mocker.SetConstant<IMediaServerDirectory>(Mocker.Resolve<MediaServerDirectory>());
            Mocker.SetConstant<IMediaServerAccessRequestRepository>(Mocker.Resolve<MediaServerAccessRequestRepository>());
            Mocker.SetConstant<IUserManagementService>(Mocker.Resolve<UserManagementService>());

            // Links are followed at once, as the app does it.
            _sharing = Mocker.Resolve<MediaServerSharing>();
            _sharing.QuietPeriod = TimeSpan.Zero;
            Mocker.GetMock<IEventAggregator>().Setup(e => e.PublishEvent(It.IsAny<MediaServerLinkedEvent>())).Callback<MediaServerLinkedEvent>(_sharing.HandleAsync);
            Mocker.GetMock<IEventAggregator>().Setup(e => e.PublishEvent(It.IsAny<MediaServerUnlinkedEvent>())).Callback<MediaServerUnlinkedEvent>(_sharing.HandleAsync);
        }

        [Test]
        public void a_wrong_link_goes_to_the_right_member_with_its_share_and_nobody_is_invited()
        {
            AdminShared("41", "bob", "9");
            var wrong = Member("Alice", ContentType.Movie, ContentType.Tv);
            var right = Member("Bob", ContentType.Movie);
            Subject.Link(wrong, "bob", Admin);

            var result = Subject.Move(wrong, right, Admin);

            result.Message.Should().Be("`bob` is now linked to Bob.");
            Subject.Of(wrong).Should().BeNull();
            Subject.Of(right).Account.Should().Be("bob");
            _shares.Values.Should().ContainSingle().Which.Libraries.Should().Equal("1", "9");
            _invites.Should().Be(0);
            Audited(wrong).Should().Contain((MediaServerLinks.UnlinkAction, "Plex bob, now Bob's"));
            Audited(right).Should().Contain((MediaServerLinks.RelinkAction, "Plex bob, was Alice's"));
        }

        [Test]
        public void a_friend_unlinked_gets_back_exactly_the_libraries_they_had()
        {
            AdminShared("41", "bob", "1", "9");
            var member = Member("Bob", ContentType.Movie, ContentType.Tv);
            Subject.Link(member, "bob", Admin);
            _shares["41"].Libraries.Should().Equal("1", "2", "9");
            Subject.Of(member).LosesLibraries.Should().BeFalse();

            var result = Subject.Unlink(member, Admin);

            result.Message.Should().Be("`bob` is unlinked and back in the list to match.");
            _shares["41"].Libraries.Should().Equal("1", "9");
            Subject.All().Unlinked.Select(s => s.Account).Should().Equal("bob");
            AllStoredModels.Should().BeEmpty();
            Audited(member).Should().Contain((MediaServerLinks.UnlinkAction, "Plex bob"));
        }

        [Test]
        public void someone_requestarr_invited_loses_the_share_with_the_link()
        {
            var member = Member("Bob", ContentType.Movie);
            Subject.Link(member, "bob", Admin);
            _shares.Should().HaveCount(1);
            Subject.Of(member).LosesLibraries.Should().BeTrue();

            Subject.Unlink(member, Admin).Message.Should().Be("`bob` is unlinked.");

            _shares.Should().BeEmpty();
            Subject.All().Unlinked.Should().BeEmpty();
            AllStoredModels.Should().BeEmpty();
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task linking_changed_libraries_and_unlinking_leave_a_friends_downloads_as_they_were(bool before)
        {
            _allowsDownloads = !before;
            AdminShared("41", "bob", "9");
            _shares["41"] = _shares["41"] with { Downloads = before };
            var member = Member("Bob", ContentType.Movie);

            Subject.Link(member, "bob", Admin);
            Subject.All().Linked.Should().ContainSingle().Which.Downloads.Should().Be(before);
            SetAccess(member, ContentType.Tv, AccessState.AutoApprove);
            await _sharing.SyncAsync(member);
            _shares["41"].Should().BeEquivalentTo(new { Downloads = before, Libraries = new[] { "1", "2", "9" } });
            Subject.Unlink(member, Admin);

            _shares["41"].Should().BeEquivalentTo(new { Downloads = before, Libraries = new[] { "9" } });
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task someone_suspended_and_back_can_download_or_not_as_before(bool before)
        {
            _allowsDownloads = !before;
            var member = Member("Bob", ContentType.Movie);
            Subject.Link(member, "bob", Admin);
            var first = _shares.Single();
            _shares[first.Key] = first.Value with { Downloads = before };

            SetStatus(member, UserStatus.Suspended);
            await _sharing.SyncAsync(member);
            _shares.Should().BeEmpty();
            SetStatus(member, UserStatus.Active);
            await _sharing.SyncAsync(member);

            _shares.Values.Should().ContainSingle().Which.Downloads.Should().Be(before);
            AllStoredModels.Single().Downloads.Should().BeNull("the server keeps it again");
        }

        [Test]
        public async Task someone_whose_share_ended_without_an_answer_still_comes_back_as_they_were()
        {
            var member = Member("Bob", ContentType.Movie);
            Subject.Link(member, "bob", Admin);
            var first = _shares.Single();
            _shares[first.Key] = first.Value with { Downloads = true };

            _losesAnswer = true;
            SetStatus(member, UserStatus.Suspended);
            await _sharing.SyncAsync(member);
            AllStoredModels.Single().ShareError.Should().NotBeNull();
            ExceptionVerification.ExpectedWarns(1);
            _losesAnswer = false;
            await _sharing.SyncAsync(member);
            SetStatus(member, UserStatus.Active);
            await _sharing.SyncAsync(member);

            _shares.Values.Should().ContainSingle().Which.Downloads.Should().BeTrue();
        }

        [Test]
        public void the_same_account_linked_by_its_email_keeps_its_share_and_downloads()
        {
            var member = Member("Bob", ContentType.Movie);
            Subject.Link(member, "bob", Admin);
            var first = _shares.Single();
            _shares[first.Key] = first.Value with { Email = "bob@example.com", Downloads = true };

            Subject.Link(member, "Bob@example.com", Admin);

            _shares.Should().ContainSingle().Which.Should().BeEquivalentTo(new { first.Key, Value = new { Downloads = true } });
            Subject.All().Linked.Should().ContainSingle().Which.ShareId.Should().Be(first.Key);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task someone_removed_and_invited_again_is_new_and_gets_the_connections_setting(bool wasSuspended)
        {
            var member = Member("Bob", ContentType.Movie);
            Subject.Link(member, "bob", Admin);
            var first = _shares.Single();
            _shares[first.Key] = first.Value with { Downloads = true };

            if (wasSuspended)
            {
                SetStatus(member, UserStatus.Suspended);
                await _sharing.SyncAsync(member);
            }

            SetStatus(member, UserStatus.Removed);
            await _sharing.SyncAsync(member);
            _shares.Should().BeEmpty();
            SetStatus(member, UserStatus.Active);
            await _sharing.SyncAsync(member);

            _shares.Values.Should().ContainSingle().Which.Downloads.Should().BeFalse();
        }

        [Test]
        public async Task another_account_linked_while_suspended_doesnt_get_the_first_ones_downloads()
        {
            var member = Member("Bob", ContentType.Movie);
            Subject.Link(member, "bob", Admin);
            var first = _shares.Single();
            _shares[first.Key] = first.Value with { Downloads = true };
            SetStatus(member, UserStatus.Suspended);
            await _sharing.SyncAsync(member);

            Subject.Link(member, "robert", Admin);
            SetStatus(member, UserStatus.Active);
            await _sharing.SyncAsync(member);

            _shares.Values.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Username = "robert", Downloads = false });
        }

        [Test]
        public void a_server_that_cant_be_reached_has_the_share_let_go_once_it_answers()
        {
            AdminShared("41", "bob", "9");
            var member = Member("Bob", ContentType.Movie);
            Subject.Link(member, "bob", Admin);
            _isDown = true;

            Subject.ChoicesFor(member).Error.Should().Be("down");
            Subject.Unlink(member, Admin).Success.Should().BeTrue();
            Subject.Of(member).Should().BeNull();
            _shares["41"].Libraries.Should().Equal("1", "9");

            _isDown = false;
            _sharing.Execute(new MediaServerShareCheckCommand());

            _shares["41"].Libraries.Should().Equal("9");
            AllStoredModels.Should().BeEmpty();
            ExceptionVerification.ExpectedWarns(1);
        }

        // What Requestarr added must never pass for the friend's own.
        [Test]
        public void an_account_linked_again_before_its_share_was_let_go_still_knows_which_libraries_were_its_own()
        {
            AdminShared("41", "bob", "9");
            var first = Member("Alice", ContentType.Movie);
            var second = Member("Bob", ContentType.Tv);
            Subject.Link(first, "bob", Admin);
            _isDown = true;
            Subject.Unlink(first, Admin);
            _isDown = false;

            Subject.Link(second, "bob", Admin);
            _shares["41"].Libraries.Should().Equal("2", "9");

            Subject.Unlink(second, Admin);
            _shares["41"].Libraries.Should().Equal("9");
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void a_share_about_to_end_isnt_offered_to_match()
        {
            var member = Member("Bob", ContentType.Movie);
            Subject.Link(member, "bob", Admin);
            Mocker.GetMock<IEventAggregator>().Setup(e => e.PublishEvent(It.IsAny<MediaServerUnlinkedEvent>()));

            Subject.Unlink(member, Admin);

            _shares.Should().HaveCount(1);
            Subject.All().Unlinked.Should().BeEmpty();
        }

        [Test]
        public void changing_a_members_account_gives_the_old_one_back_and_takes_over_the_new_one()
        {
            AdminShared("41", "bob", "9");
            AdminShared("42", "bobby", "8");
            var member = Member("Bob", ContentType.Movie);
            Subject.Link(member, "bob", Admin);

            Subject.Link(member, "bobby", Admin).Message.Should().Be("`bobby` is now linked to Bob.");

            _shares["41"].Libraries.Should().Equal("9");
            _shares["42"].Libraries.Should().Equal("1", "8");
            _invites.Should().Be(0);
            Audited(member).Should().Contain((MediaServerLinks.RelinkAction, "Plex bobby, was bob"));
        }

        [Test]
        public void the_account_a_member_is_moving_away_from_can_be_linked_to_whoever_it_is()
        {
            AdminShared("41", "bob", "9");
            var (wrong, right) = (Member("Alice", ContentType.Movie), Member("Bob", ContentType.Movie));
            Subject.Link(wrong, "bob", Admin);

            _refused = "typo";
            Subject.Link(wrong, "typo", Admin);
            Mocker.Resolve<IMediaServerAccountRepository>().Find(wrong, MediaServerProvider.Plex).ShareError.Should().NotBeNull();

            Subject.Link(right, "bob", Admin).Message.Should().Be("`bob` is now linked to Bob.");
            _shares["41"].Libraries.Should().Equal("1", "9");

            // Another name that's refused is news again: the admins hear why each time.
            _refused = "another typo";
            Subject.Link(wrong, "another typo", Admin);
            Audited(wrong).Count(a => a.Action == MediaServerSharing.FailedAction).Should().Be(2);

            Subject.Link(wrong, "alice", Admin);

            _shares["41"].Libraries.Should().Equal(new[] { "1", "9" }, "it's Bob's now");
            _shares["invite-1"].Libraries.Should().Equal("1");
            ExceptionVerification.ExpectedWarns(2);
        }

        [Test]
        public void an_account_is_one_members_only_by_whichever_name_its_given()
        {
            AdminShared("41", "bob", "9");
            Subject.Link(Member("Bob", ContentType.Movie), "bob", Admin);
            var other = Member("Alice", ContentType.Movie);

            Subject.Link(other, "BOB", Admin).Message.Should().Be("`bob` is already linked to Bob.");
            Subject.Link(other, "bob@example.com", Admin).Message.Should().Be("`bob` is already linked to Bob.");
            Subject.Of(other).Should().BeNull();
        }

        [Test]
        public async Task a_members_own_request_for_someone_elses_account_waits_until_thats_put_right()
        {
            AdminShared("41", "bob", "9");
            var wrong = Member("Alice", ContentType.Movie);
            var right = Member("Bob", ContentType.Movie);
            Subject.Link(wrong, "bob", Admin);
            var requests = Mocker.Resolve<IMediaServerAccessRequestRepository>();
            var request = requests.Insert(new MediaServerAccessRequest { UserId = right, Provider = MediaServerProvider.Plex, Username = "bob@example.com", Requested = DateTime.UtcNow });
            var members = Mocker.Resolve<IUserManagementService>();

            (await members.DecideAccessRequestAsync(request.Id, true, Admin, "admin")).Message.Should().Be("`bob` is already linked to Alice.");
            requests.Get(request.Id).Status.Should().Be(AccessRequestStatus.Pending);
            Subject.Of(right).Should().BeNull();

            Subject.Unlink(wrong, Admin);
            (await members.DecideAccessRequestAsync(request.Id, true, Admin, "admin")).Success.Should().BeTrue();

            _shares["41"].Libraries.Should().Equal("1", "9");
            Subject.Unlink(right, Admin);
            _shares["41"].Libraries.Should().Equal("9");
        }

        // Linked to both before Requestarr refused that: the second counts what was added for the first as the account's own.
        [TestCase(true)]
        [TestCase(false)]
        public void unlinking_one_of_two_members_on_an_account_leaves_the_other_theirs(bool unlinkFirst)
        {
            AdminShared("41", "bob", "9");
            var first = Member("Alice", ContentType.Movie);
            var second = Member("Bob", ContentType.Tv);
            Subject.Link(first, "bob", Admin);
            LinkedBefore(second, "bob", "41", "1", "9");
            var (gone, left) = unlinkFirst ? (first, second) : (second, first);

            Subject.Unlink(gone, Admin);

            _shares["41"].Libraries.Should().Equal(unlinkFirst ? "2" : "1", "9");
            Subject.Unlink(left, Admin);
            _shares["41"].Libraries.Should().Equal("9");
        }

        [Test]
        public void an_invited_account_two_members_have_ends_with_the_last_link()
        {
            var first = Member("Alice", ContentType.Movie);
            var second = Member("Bob", ContentType.Movie);
            Subject.Link(first, "bob", Admin);
            LinkedBefore(second, "bob", "invite-1", "1");

            Subject.Unlink(first, Admin);

            _shares["invite-1"].Libraries.Should().Equal("1");
            Subject.Of(second).LosesLibraries.Should().BeTrue();
            Subject.Unlink(second, Admin);
            _shares.Should().BeEmpty();
        }

        // The share is still the old account's then: the question and the answer are about the new one.
        [Test]
        public void an_account_changed_and_unlinked_before_its_share_followed_is_told_as_it_is()
        {
            var member = Member("Bob", ContentType.Movie);
            Subject.Link(member, "invited", Admin);
            AdminShared("42", "friend", "9");
            Mocker.GetMock<IEventAggregator>().Setup(e => e.PublishEvent(It.IsAny<MediaServerLinkedEvent>()));
            Subject.Link(member, "friend", Admin);

            Subject.Of(member).LosesLibraries.Should().BeFalse();
            Subject.Unlink(member, Admin).Message.Should().Be("`friend` is unlinked and back in the list to match.");

            _shares.Values.Should().ContainSingle().Which.Libraries.Should().Equal("9");
        }

        [Test]
        public void someone_unlinked_before_their_invite_went_out_is_told_they_lose_access()
        {
            Mocker.GetMock<IEventAggregator>().Setup(e => e.PublishEvent(It.IsAny<MediaServerLinkedEvent>()));
            var member = Member("Bob", ContentType.Movie);
            Subject.Link(member, "new", Admin);

            Subject.Of(member).LosesLibraries.Should().BeTrue();
            Subject.All().Linked.Single().LosesLibraries.Should().BeTrue();
            Subject.Unlink(member, Admin).Message.Should().Be("`new` is unlinked.");
        }

        [Test]
        public void a_link_only_goes_to_an_onboarded_member_with_no_link()
        {
            var linked = Member("Bob", ContentType.Movie);
            var taken = Member("Alice", ContentType.Movie);
            var importedOnly = Mocker.Resolve<IRequestarrUserRepository>().Insert(new RequestarrUser { DisplayName = "Imported", Status = UserStatus.Imported, Added = DateTime.UtcNow }).Id;
            Subject.Link(linked, "bob", Admin);
            Subject.Link(taken, "alice", Admin);

            Subject.Move(linked, taken, Admin).Message.Should().Be("That member is already linked.");
            Subject.Move(linked, importedOnly, Admin).Success.Should().BeFalse();
            Subject.Move(importedOnly, linked, Admin).Success.Should().BeFalse();
            Subject.Unlink(importedOnly, Admin).Success.Should().BeFalse();
            Subject.Of(linked).Account.Should().Be("bob");
        }

        [Test]
        public void everyone_linked_is_listed_while_the_server_cant_be_reached()
        {
            var member = Member("Bob", ContentType.Movie);
            Subject.Link(member, "bob", Admin);
            _isDown = true;

            var all = Subject.All();

            all.Error.Should().Be("down");
            all.Unlinked.Should().BeEmpty();
            all.Linked.Should().Equal(new MediaServerLink(member, "Bob", "bob", true));
        }

        // Whoever the member is, and by whichever of the owner's names.
        [TestCase("boss")]
        [TestCase("Boss@Example.com")]
        public void nothing_done_to_the_owners_member_changes_anything_on_the_server(string name)
        {
            AdminShared("41", "bob", "9");
            _owner = MediaServerShare.OwnedBy("7", "boss", "boss@example.com");
            var member = Member("Alice", ContentType.Movie, ContentType.Tv);

            Subject.Link(member, name, Admin).Message.Should().Be($"`{name}` is now linked to Alice.");
            var link = Subject.Of(member);
            link.Owner.Should().Be(_owner);
            link.LosesLibraries.Should().BeFalse();

            Allow(member, AccessState.Off);
            Follow(member);
            Allow(member, AccessState.AutoApprove);
            Follow(member);
            SetStatus(member, UserStatus.Suspended);
            Follow(member);
            SetStatus(member, UserStatus.Active);
            Follow(member);
            SetStatus(member, UserStatus.Removed);
            Follow(member);
            _sharing.Execute(new MediaServerShareCheckCommand());
            Subject.Unlink(member, Admin).Message.Should().Be($"`{name}` is unlinked and back in the list to match.");

            _changes.Should().Be(0);
            _invites.Should().Be(0);
            _shares.Values.Should().ContainSingle().Which.Libraries.Should().Equal("9");
            AllStoredModels.Should().BeEmpty();
            Audited(member).Select(a => a.Action).Should().Equal("mediaserver.link", MediaServerLinks.UnlinkAction);
        }

        [Test]
        public void the_owner_is_first_to_match_until_linked_and_then_only_one_members()
        {
            AdminShared("41", "anna", "9");
            _owner = MediaServerShare.OwnedBy("7", "boss", "boss@example.com");
            var first = Member("Alice", ContentType.Movie);
            var second = Member("Bob", ContentType.Movie);
            Subject.ChoicesFor(first).Accounts.Select(a => (a.Account, a.OwnsServer)).Should().Equal(("boss", true), ("anna", false));

            Subject.Link(first, "boss", Admin);

            Subject.All().Unlinked.Select(a => a.Account).Should().Equal("anna");
            Subject.Link(second, "boss@example.com", Admin).Message.Should().Be("`boss` is already linked to Alice.");
            Subject.Move(first, second, Admin).Success.Should().BeTrue();
            Subject.Of(second).Owner.Should().Be(_owner);
            _changes.Should().Be(0);
        }

        [Test]
        public void a_member_changed_to_the_owners_account_and_back_only_moves_their_other_accounts_share()
        {
            AdminShared("41", "bob", "9");
            _owner = MediaServerShare.OwnedBy("7", "boss", "boss@example.com");
            var member = Member("Bob", ContentType.Movie);
            Subject.Link(member, "bob", Admin);

            Subject.Link(member, "boss", Admin);
            _shares["41"].Libraries.Should().Equal("9");
            Audited(member).Should().Contain((MediaServerSharing.UnshareAction, "Plex bob"));

            Subject.Link(member, "bob", Admin);
            _shares["41"].Libraries.Should().Equal("1", "9");
            _invites.Should().Be(0);
        }

        [Test]
        public void an_owner_who_renames_their_account_is_never_invited_by_the_old_name()
        {
            _owner = MediaServerShare.OwnedBy("7", "boss", "boss@example.com");
            var member = Member("Alice", ContentType.Movie);
            Subject.Link(member, "boss", Admin);
            _owner = MediaServerShare.OwnedBy("7", "chief", "chief@example.com");

            Allow(member, AccessState.AutoApprove);
            Follow(member);

            _changes.Should().Be(0);
            _invites.Should().Be(0);
            Subject.Of(member).Owner.Username.Should().Be("chief");
            Subject.All().Unlinked.Should().BeEmpty();
        }

        // Nothing was shared with them when they were linked, so nothing else would have asked who they are.
        [Test]
        public void an_owner_linked_to_a_member_without_access_is_remembered_before_they_rename()
        {
            _owner = MediaServerShare.OwnedBy("7", "boss", "boss@example.com");
            var member = Member("Alice");
            Subject.Link(member, "boss", Admin);
            _owner = MediaServerShare.OwnedBy("7", "chief", "chief@example.com");

            Allow(member, AccessState.AutoApprove);
            Follow(member);

            _changes.Should().Be(0);
            Subject.Of(member).Owner.Username.Should().Be("chief");
            Subject.Link(Member("Bob"), "chief", Admin).Message.Should().Be("`boss` is already linked to Alice.");
        }

        [Test]
        public void an_owner_linked_without_access_while_the_server_is_away_is_asked_about_later_and_nobody_is_told()
        {
            _owner = MediaServerShare.OwnedBy("7", "boss", "boss@example.com");
            var member = Member("Alice");
            _isDown = true;
            Subject.Link(member, "boss", Admin);
            Audited(member).Select(a => a.Action).Should().NotContain(MediaServerSharing.FailedAction);

            _isDown = false;
            _sharing.Execute(new MediaServerShareCheckCommand());

            AllStoredModels.Single().Should().Match<MediaServerAccount>(a => a.OwnerId == "owner-7" && a.ShareError == null);
            ExceptionVerification.ExpectedWarns(1);
        }

        // Signed in with another account, the server gives only its owner's name, if that.
        [TestCase("boss", false)]
        [TestCase("chief", true)]
        [TestCase(null, false)]
        public void an_owner_known_by_id_is_still_known_after_another_sign_in(string saidMeanwhile, bool isAsked)
        {
            _owner = MediaServerShare.OwnedBy("7", "boss", "boss@example.com");
            var member = Member("Alice", ContentType.Movie);
            Subject.Link(member, "boss", Admin);

            _owner = saidMeanwhile == null ? null : MediaServerShare.OwnedBy(null, saidMeanwhile, string.Empty);
            Follow(member);
            (AllStoredModels.Single().ShareError != null).Should().Be(isAsked);
            SetStatus(member, UserStatus.Suspended);
            Follow(member);
            SetStatus(member, UserStatus.Active);

            _owner = MediaServerShare.OwnedBy("7", "chief", "chief@example.com");
            Follow(member);

            _changes.Should().Be(0);
            _invites.Should().Be(0);
            Subject.Of(member).Owner.Username.Should().Be("chief");
            AllStoredModels.Single().ShareError.Should().BeNull();
            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void an_owner_only_ever_known_by_name_is_asked_about_once_the_name_is_another()
        {
            _owner = MediaServerShare.OwnedBy(null, "boss", string.Empty);
            var member = Member("Alice", ContentType.Movie);
            Subject.Link(member, "boss", Admin);
            _owner = MediaServerShare.OwnedBy("7", "chief", "chief@example.com");

            Follow(member);

            _changes.Should().Be(0);
            AllStoredModels.Single().ShareError.Should().Contain("boss").And.Contain("Unlink");
            Audited(member).Select(a => a.Action).Should().Contain(MediaServerSharing.FailedAction);

            // The admin's answer: that account is somebody else's.
            Subject.Unlink(member, Admin);
            Subject.Link(member, "boss", Admin);
            _invites.Should().Be(1);
            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void changing_the_owners_member_while_the_server_is_away_is_no_failure()
        {
            _owner = MediaServerShare.OwnedBy("7", "boss", "boss@example.com");
            var member = Member("Alice", ContentType.Movie);
            Subject.Link(member, "boss", Admin);
            _isDown = true;

            Allow(member, AccessState.AutoApprove);
            Follow(member);

            AllStoredModels.Single().ShareError.Should().BeNull();
        }

        // The account keeps its link, and is what it is now: nobody's owner, so shared with like any other.
        [Test]
        public void a_server_with_another_owner_keeps_the_links_and_treats_them_as_they_are_now()
        {
            _owner = MediaServerShare.OwnedBy("7", "boss", "boss@example.com");
            var member = Member("Alice", ContentType.Movie);
            Subject.Link(member, "boss", Admin);

            _owner = MediaServerShare.OwnedBy("8", "heir", "heir@example.com");
            Follow(member);

            Subject.Of(member).Owner.Should().BeNull();
            Subject.All().Unlinked.Select(a => a.Account).Should().Equal("heir");
            _shares.Values.Should().ContainSingle().Which.Username.Should().Be("boss");
        }

        [Test]
        public void an_account_that_comes_to_own_the_server_is_let_be_from_then_on()
        {
            AdminShared("41", "bob", "9");
            var member = Member("Bob", ContentType.Movie);
            Subject.Link(member, "bob", Admin);
            _owner = MediaServerShare.OwnedBy("7", "bob", "bob@example.com");
            _changes = 0;

            Allow(member, AccessState.Off);
            Follow(member);
            Subject.Unlink(member, Admin);

            _changes.Should().Be(0);
        }

        [Test]
        public void the_owners_link_is_told_as_it_is_while_the_server_cant_be_reached()
        {
            _owner = MediaServerShare.OwnedBy("7", "boss", "boss@example.com");
            var member = Member("Alice", ContentType.Movie);
            Subject.Link(member, "boss", Admin);
            _isDown = true;

            Subject.Of(member).Owner.Username.Should().Be("boss");
            Subject.Unlink(member, Admin).Message.Should().Be("`boss` is unlinked and back in the list to match.");
        }

        // Without knowing whose server it is, nothing is sent about the account: it's asked again until it answers.
        [Test]
        public void an_account_isnt_shared_with_until_its_known_whether_it_owns_the_server()
        {
            _owner = MediaServerShare.OwnedBy("7", "boss", "boss@example.com");
            var member = Member("Alice", ContentType.Movie);
            _isDown = true;
            Subject.Link(member, "boss", Admin);
            AllStoredModels.Single().ShareError.Should().Be("down");

            _isDown = false;
            _sharing.Execute(new MediaServerShareCheckCommand());

            AllStoredModels.Single().ShareError.Should().BeNull();
            _changes.Should().Be(0);
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void someone_without_a_name_is_listed_last_and_cant_be_picked_for_a_member()
        {
            _shares["41"] = new MediaServerShare("41", "", "") { Unnamed = "No name from Plex" };
            AdminShared("42", "zed", "9");

            Subject.All().Unlinked.Select(a => a.Id).Should().Equal("42", "41");
            Subject.ChoicesFor(Member("Alice", ContentType.Movie)).Accounts.Select(a => a.Id).Should().Equal("42");
        }

        private void Follow(int memberId) => _sharing.SyncAsync(memberId).GetAwaiter().GetResult();

        private void Allow(int memberId, AccessState state)
        {
            var repository = Mocker.Resolve<IUserMediaAccessRepository>();

            foreach (var access in repository.GetForUser(memberId))
            {
                access.State = state;
                repository.Update(access);
            }
        }

        private void SetStatus(int memberId, UserStatus status)
        {
            var users = Mocker.Resolve<IRequestarrUserRepository>();
            var user = users.Get(memberId);
            user.Status = status;
            users.Update(user);
        }

        private void SetAccess(int memberId, ContentType type, AccessState state)
        {
            var levels = Mocker.Resolve<IUserMediaAccessRepository>();
            var level = levels.GetForUser(memberId).Single(a => a.ContentType == type);
            level.State = state;
            levels.Update(level);
        }

        // A second link to an account, as an install from before could have it.
        private void LinkedBefore(int memberId, string username, string shareId, params string[] kept) =>
            Mocker.Resolve<IMediaServerAccountRepository>().Insert(new MediaServerAccount
            {
                UserId = memberId,
                Provider = MediaServerProvider.Plex,
                Username = username,
                RemoteShareId = shareId,
                SharedWith = username,
                KeptLibraries = kept.ToList(),
                SharedLibraries = kept.ToList(),
                Added = DateTime.UtcNow
            });

        // As the admin shares a friend on the server itself.
        private void AdminShared(string id, string username, params string[] libraries) =>
            _shares[id] = new MediaServerShare(id, username, $"{username}@example.com", libraries);

        private void UseServer()
        {
            var server = new Mock<IMediaServer>();
            server.SetupGet(s => s.Provider).Returns(MediaServerProvider.Plex);
            server.Setup(s => s.LibrariesFor(It.IsAny<IReadOnlyCollection<ContentType>>())).Returns<IReadOnlyCollection<ContentType>>(types =>
                new[] { (Type: ContentType.Movie, Library: new MediaServerLibrary("1", "Movies")), (Type: ContentType.Tv, Library: new MediaServerLibrary("2", "TV Shows")) }
                    .Where(l => types.Contains(l.Type)).Select(l => l.Library).ToList());
            server.Setup(s => s.Shares()).Returns(() => Answer(() => _shares.Values.ToList()));
            server.Setup(s => s.EveryShare()).Returns(() => Answer(() => _shares.Values.ToList()));
            server.Setup(s => s.Owner()).Returns(() => Answer(() => _owner));
            server.Setup(s => s.Adopt(It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>())).Returns<string, IReadOnlyCollection<string>>((id, libraries) => Answer(() => Hold(id, libraries)));
            server.Setup(s => s.Share(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>()))
                .Returns<string, string, IReadOnlyCollection<string>, bool?>((account, id, libraries, downloads) => Answer(() => Share(account, id, libraries, downloads)));

            var plex = new MediaServerDefinition { Id = 1, Name = "Plex", Implementation = "Plex", Enable = true };
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition> { plex });
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.GetInstance(plex)).Returns(server.Object);
            Mocker.GetMock<IMediaServerConnections>().Setup(c => c.Connected()).Returns(new[] { MediaServerProvider.Plex });
        }

        private T Answer<T>(Func<T> answer) => _isDown ? throw new MediaServerException("down") : answer();

        private string Hold(string id, IReadOnlyCollection<string> libraries)
        {
            _changes++;

            if (!_shares.TryGetValue(id, out var share))
            {
                return null;
            }

            _shares[id] = share with { Libraries = libraries.OrderBy(l => l).ToList() };

            return id;
        }

        private string Share(string account, string id, IReadOnlyCollection<string> libraries, bool? downloads)
        {
            if (libraries.Count == 0)
            {
                _changes++;
                _shares.Remove(id ?? string.Empty);

                return _losesAnswer ? throw new MediaServerException("no answer") : null;
            }

            if (id == null)
            {
                if (account == _refused)
                {
                    throw new MediaServerException("Plex said: \"No such account\"");
                }

                id = $"invite-{++_invites}";
                _shares[id] = new MediaServerShare(id, account, null) { Downloads = downloads ?? _allowsDownloads };
            }

            return Hold(id, libraries);
        }

        private int Member(string name, params ContentType[] access)
        {
            var user = Mocker.Resolve<IRequestarrUserRepository>().Insert(new RequestarrUser { DisplayName = name, Status = UserStatus.Active, PrivateChannelId = "1000", Added = DateTime.UtcNow });
            Mocker.Resolve<IUserIdentityRepository>().Insert(new UserIdentity { UserId = user.Id, Provider = UserIdentity.DiscordProvider, ExternalId = (2000 + user.Id).ToString(), Username = name, Linked = DateTime.UtcNow });

            foreach (var type in ContentTypes.Offered)
            {
                Mocker.Resolve<IUserMediaAccessRepository>().Insert(new UserMediaAccess { UserId = user.Id, ContentType = type, State = access.Contains(type) ? AccessState.AutoApprove : AccessState.Off });
            }

            return user.Id;
        }

        private List<(string Action, string Detail)> Audited(int memberId) =>
            Mocker.Resolve<IAuditRepository>().All().Where(a => a.TargetId == memberId.ToString()).Select(a => (a.Action, a.Detail)).ToList();
    }
}
