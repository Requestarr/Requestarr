using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Datastore.Events;
using Requestarr.Core.Audit;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.MediaServers
{
    [TestFixture]
    public class MediaServerSharingFixture : CoreTest<MediaServerSharing>
    {
        private const int UserId = 7;
        private const ulong MemberChannel = 555;
        private const ulong AdminChannel = 999;
        private const ulong AdminFeedChannel = 998;
        private const string ShareId = "share-1";

        private static readonly (MediaServerLibrary Library, ContentType Type)[] Mapped =
        {
            (new MediaServerLibrary("1", "Movies"), ContentType.Movie),
            (new MediaServerLibrary("2", "TV Shows"), ContentType.Tv),
            (new MediaServerLibrary("3", "Anime"), ContentType.Tv),
            (new MediaServerLibrary("4", "Music"), ContentType.Music)
        };

        private RequestarrUser _user;
        private MediaServerAccount _account;
        private List<UserMediaAccess> _access;
        private Mock<IMediaServer> _server;

        [SetUp]
        public void Setup()
        {
            _user = new RequestarrUser { Id = UserId, DisplayName = "Alice", Status = UserStatus.Active, PrivateChannelId = MemberChannel.ToString() };
            _account = new MediaServerAccount { Id = 3, UserId = UserId, Provider = MediaServerProvider.Plex, Username = "alice" };
            _access = new List<UserMediaAccess>
            {
                new() { UserId = UserId, ContentType = ContentType.Movie, State = AccessState.AutoApprove },
                new() { UserId = UserId, ContentType = ContentType.Tv, State = AccessState.NeedsApproval },
                new() { UserId = UserId, ContentType = ContentType.Music, State = AccessState.Off }
            };

            _server = new Mock<IMediaServer>();
            _server.SetupGet(s => s.Provider).Returns(MediaServerProvider.Plex);
            _server.Setup(s => s.Shares()).Returns(new List<MediaServerShare>());
            _server.Setup(s => s.EveryShare()).Returns(() => _server.Object.Shares());
            _server.Setup(s => s.LibrariesFor(It.IsAny<IReadOnlyCollection<ContentType>>()))
                .Returns<IReadOnlyCollection<ContentType>>(types => Mapped.Where(m => types.Contains(m.Type)).Select(m => m.Library).ToList());
            _server.Setup(s => s.Share(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>()))
                .Returns<string, string, IReadOnlyCollection<string>, bool?>((_, shareId, libraries, _) => libraries.Count == 0 ? null : shareId ?? ShareId);

            var plex = new MediaServerDefinition { Id = 1, Name = "Plex", Implementation = "Plex" };
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition> { plex });
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.GetInstance(plex)).Returns(_server.Object);

            Mocker.GetMock<IRequestarrUserRepository>().Setup(r => r.Find(UserId)).Returns(() => _user);
            Mocker.GetMock<IUserMediaAccessRepository>().Setup(r => r.GetForUser(UserId)).Returns(() => _access);
            Mocker.GetMock<IMediaServerAccountRepository>().Setup(r => r.GetForUser(UserId)).Returns(() => new List<MediaServerAccount> { _account });
            Mocker.GetMock<IMediaServerAccountRepository>().Setup(r => r.Linked()).Returns(() => new List<MediaServerAccount> { _account });
            Mocker.GetMock<IMediaServerAccountRepository>().Setup(r => r.Unlinked()).Returns(new List<MediaServerAccount>());
            Mocker.GetMock<IGuildSetupService>().Setup(g => g.GetConfig()).Returns(new DiscordGuildConfig { AdminChannelId = AdminChannel.ToString(), AdminFeedChannelId = AdminFeedChannel.ToString() });
            Subject.QuietPeriod = TimeSpan.Zero;
        }

        [Test]
        public void a_linked_member_is_invited_to_every_library_their_access_allows()
        {
            Subject.HandleAsync(new MediaServerLinkedEvent(UserId));

            _server.Verify(s => s.Share("alice", null, Keys("1", "2", "3"), It.IsAny<bool?>()), Times.Once());
            _account.RemoteShareId.Should().Be(ShareId);
            _account.SharedWith.Should().Be("alice");
            _account.SharedLibraries.Should().Equal("1", "2", "3");
            _account.ShareStatus.Should().Be(ShareStatus.Invited);

            Posted(MemberChannel).Should().ContainSingle().Which.Should().Contain("Movies, TV Shows, Anime").And.Contain("Accept it in Plex");
            Posted(AdminFeedChannel).Should().ContainSingle().Which.Should().Contain("**Alice**: Plex invite sent to `alice`");
            Posted(AdminChannel).Should().BeEmpty("nothing needs an admin");
            Audited(MediaServerSharing.InviteAction).Should().Be("Plex alice: Movies, TV Shows, Anime");
        }

        [Test]
        public void an_account_the_server_already_shares_keeps_that_share_and_nobody_hears_of_an_invite()
        {
            _server.Setup(s => s.Shares()).Returns(new List<MediaServerShare> { new("41", "Alice", "alice@example.com") { Accepted = DateTime.UtcNow } });
            _server.Setup(s => s.Adopt("41", It.IsAny<IReadOnlyCollection<string>>())).Returns("41");

            Subject.HandleAsync(new MediaServerLinkedEvent(UserId));

            _server.Verify(s => s.Adopt("41", Keys("1", "2", "3")), Times.Once());
            _server.Verify(s => s.Share(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>()), Times.Never());
            _account.RemoteShareId.Should().Be("41");
            _account.ShareStatus.Should().Be(ShareStatus.Active);
            Posted(MemberChannel).Should().BeEmpty();
            Posted(AdminFeedChannel).Should().BeEmpty();
            Audited(MediaServerSharing.ShareAction).Should().Be("Plex alice: Movies, TV Shows, Anime");
        }

        [Test]
        public void an_invite_the_admin_sent_in_plex_still_waits_after_its_account_is_linked()
        {
            _server.Setup(s => s.Shares()).Returns(new List<MediaServerShare> { new("41", "alice", "", new[] { "1", "2", "3" }) });

            Subject.HandleAsync(new MediaServerLinkedEvent(UserId));

            _account.RemoteShareId.Should().Be("41");
            _account.ShareStatus.Should().Be(ShareStatus.Invited);
        }

        [Test]
        public void a_share_taken_over_keeps_every_library_it_had_and_gains_only_what_access_adds()
        {
            TakenOver("1", "9");

            _server.Verify(s => s.Adopt("41", Keys("1", "2", "3", "9")), Times.Once());
            _account.KeptLibraries.Should().Equal("1", "9");
            _account.SharedLibraries.Should().Equal("1", "2", "3", "9");
            Mocker.GetMock<IMediaServerAccountRepository>().Verify(r => r.SetFields(_account, It.IsAny<System.Linq.Expressions.Expression<Func<MediaServerAccount, object>>[]>()), Times.AtLeastOnce());
        }

        [Test]
        public void a_share_that_already_holds_everything_access_gives_is_left_as_the_admin_set_it()
        {
            TakenOver("1", "2", "3", "9");

            _server.Verify(s => s.Adopt(It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>()), Times.Never());
            _account.RemoteShareId.Should().Be("41");
            _account.ShareStatus.Should().Be(ShareStatus.Active);
            _account.SharedLibraries.Should().Equal("1", "2", "3", "9");
        }

        [Test]
        public void kept_libraries_from_a_take_over_that_failed_are_forgotten_once_the_share_is_gone()
        {
            _account.KeptLibraries = new List<string> { "9" };

            Subject.HandleAsync(new MediaServerLinkedEvent(UserId));

            _account.KeptLibraries.Should().BeEmpty();
            _server.Verify(s => s.Share("alice", null, Keys("1", "2", "3"), It.IsAny<bool?>()), Times.Once());
            _account.SharedLibraries.Should().Equal("1", "2", "3");
        }

        [Test]
        public void access_taken_away_later_removes_only_libraries_requestarr_added()
        {
            TakenOver("1", "9");
            _access.Single(a => a.ContentType == ContentType.Movie).State = AccessState.Off;
            _access.Single(a => a.ContentType == ContentType.Tv).State = AccessState.Off;

            Subject.HandleAsync(new ModelEvent<UserMediaAccess>(_access[1], ModelAction.Updated));

            _server.Verify(s => s.Adopt("41", Keys("1", "9")), Times.Once());
            _account.SharedLibraries.Should().Equal("1", "9");
        }

        [Test]
        public void a_taken_over_share_goes_back_to_the_friends_own_libraries_rather_than_ending()
        {
            TakenOver("9");
            _user.Status = UserStatus.Suspended;

            Subject.SyncAsync(UserId).GetAwaiter().GetResult();

            _server.Verify(s => s.Adopt("41", Keys("9")), Times.Once());
            _server.Verify(s => s.Share(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>()), Times.Never());
            _account.RemoteShareId.Should().Be("41");
            Posted(MemberChannel).Should().BeEmpty();
        }

        [Test]
        public void relinking_away_from_a_taken_over_share_gives_it_back_as_it_was()
        {
            TakenOver("9");
            LinkedTo("bob");

            _server.Verify(s => s.Adopt("41", Keys("9")), Times.Once());
            _server.Verify(s => s.Share("bob", null, Keys("1", "2", "3"), It.IsAny<bool?>()), Times.Once());
            _account.KeptLibraries.Should().BeEmpty();
        }

        [Test]
        public void a_share_the_server_no_longer_has_is_replaced_by_an_invite()
        {
            _server.Setup(s => s.Shares()).Returns(new List<MediaServerShare> { new("41", "alice", "") });
            _server.Setup(s => s.Share("alice", null, It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>())).Returns("42");

            Subject.HandleAsync(new MediaServerLinkedEvent(UserId));

            _account.RemoteShareId.Should().Be("42");
            _account.ShareStatus.Should().Be(ShareStatus.Invited);
        }

        [Test]
        public void a_share_already_up_to_date_is_left_alone()
        {
            Shared("1", "2", "3");

            Subject.HandleAsync(new MediaServerLinkedEvent(UserId));

            _server.Verify(s => s.Share(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>()), Times.Never());
            Mocker.GetMock<IMediaServerAccountRepository>().Verify(r => r.SetFields(It.IsAny<MediaServerAccount>(), It.IsAny<System.Linq.Expressions.Expression<Func<MediaServerAccount, object>>[]>()), Times.Never());
        }

        [Test]
        public void a_type_turned_off_is_unshared_and_the_rest_stays()
        {
            Shared("1", "2", "3");
            _access.Single(a => a.ContentType == ContentType.Tv).State = AccessState.Off;

            Subject.HandleAsync(new ModelEvent<UserMediaAccess>(_access[1], ModelAction.Updated));

            _server.Verify(s => s.Share("alice", ShareId, Keys("1"), It.IsAny<bool?>()), Times.Once());
            _account.SharedLibraries.Should().Equal("1");
            Audited(MediaServerSharing.ShareAction).Should().Be("Plex alice: Movies");
            Posted(MemberChannel).Should().BeEmpty();
        }

        [Test]
        public void suspending_unshares_everything_and_restoring_invites_again()
        {
            Shared("1", "2", "3");

            _user.Status = UserStatus.Suspended;
            Subject.SyncAsync(UserId).GetAwaiter().GetResult();

            _server.Verify(s => s.Share("alice", ShareId, Keys(), It.IsAny<bool?>()), Times.Once());
            _account.RemoteShareId.Should().BeNull();
            _account.ShareStatus.Should().Be(ShareStatus.Revoked);
            Audited(MediaServerSharing.UnshareAction).Should().Be("Plex alice");

            _user.Status = UserStatus.Active;
            Subject.SyncAsync(UserId).GetAwaiter().GetResult();

            _server.Verify(s => s.Share("alice", null, Keys("1", "2", "3"), It.IsAny<bool?>()), Times.Once());
            _account.ShareStatus.Should().Be(ShareStatus.Invited);
            Posted(MemberChannel).Should().ContainSingle();
        }

        [Test]
        public void a_removed_member_is_unshared_and_their_link_is_kept()
        {
            Shared("1", "2", "3");
            _user.Status = UserStatus.Removed;

            Subject.SyncAsync(UserId).GetAwaiter().GetResult();

            _server.Verify(s => s.Share("alice", ShareId, Keys(), It.IsAny<bool?>()), Times.Once());
            _account.Username.Should().Be("alice");
            _account.ShareStatus.Should().Be(ShareStatus.Revoked);
            Mocker.GetMock<IMediaServerAccountRepository>().Verify(r => r.Delete(It.IsAny<MediaServerAccount>()), Times.Never());
        }

        [Test]
        public void relinking_to_another_account_ends_the_old_share_and_invites_the_new_one()
        {
            Shared("1", "2", "3");
            var asked = new List<string>();
            _server.Setup(s => s.Share(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>()))
                .Callback<string, string, IReadOnlyCollection<string>, bool?>((name, _, libraries, _) => asked.Add($"{name}: {string.Join(",", libraries)}"))
                .Returns<string, string, IReadOnlyCollection<string>, bool?>((name, _, libraries, _) => libraries.Count == 0 ? null : name);

            LinkedTo("bob");

            asked.Should().Equal("bob: 1,2,3", "alice: ");
            _account.SharedWith.Should().Be("bob");
            _account.RemoteShareId.Should().Be("bob");
            Posted(MemberChannel).Should().ContainSingle().Which.Should().Contain("`bob`");
        }

        [Test]
        public void a_relink_the_server_refuses_leaves_the_old_share_and_is_told_once()
        {
            Shared("1", "2", "3");
            _account.KeptLibraries = new List<string> { "3" };
            _server.Setup(s => s.Share("bob", null, It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>())).Throws(new MediaServerException("Plex said: \"No such account\""));

            LinkedTo("bob");
            Subject.Execute(new MediaServerShareCheckCommand());

            OldShareIsUntouched();
            _account.KeptLibraries.Should().Equal("3");
            _account.SharedLibraries.Should().Equal("1", "2", "3");
            Posted(AdminChannel).Should().ContainSingle();
            ExceptionVerification.ExpectedWarns(2);

            _server.Setup(s => s.Share("bob", null, It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>())).Returns("share-2");
            _server.Setup(s => s.Adopt(ShareId, It.IsAny<IReadOnlyCollection<string>>())).Returns(ShareId);
            Subject.Execute(new MediaServerShareCheckCommand());

            _server.Verify(s => s.Adopt(ShareId, Keys("3")), Times.Once(), "the old account keeps what was its own");
            _account.RemoteShareId.Should().Be("share-2");
            _account.ShareError.Should().BeNull();
        }

        [Test]
        public void the_old_share_stays_while_the_new_accounts_invite_waits()
        {
            Shared("1", "2", "3");
            var invite = new MediaServerShare("77", "", "bob@example.com", new[] { "1" });
            _server.Setup(s => s.Shares()).Returns(new List<MediaServerShare> { new(ShareId, "alice", "") { Accepted = DateTime.UtcNow }, invite });
            RefusesASecondInvite("bob");

            LinkedTo("bob");
            Subject.Execute(new MediaServerShareCheckCommand());

            OldShareIsUntouched();
            _account.ShareStatus.Should().Be(ShareStatus.Invited);
            Posted(AdminChannel).Should().BeEmpty();

            _server.Setup(s => s.Shares()).Returns(new List<MediaServerShare> { new(ShareId, "alice", "") { Accepted = DateTime.UtcNow }, invite with { Username = "bob", Accepted = DateTime.UtcNow } });
            _server.Setup(s => s.Adopt("77", It.IsAny<IReadOnlyCollection<string>>())).Returns("77");
            Subject.Execute(new MediaServerShareCheckCommand());

            _account.RemoteShareId.Should().Be("77");
            _server.Verify(s => s.Share("alice", ShareId, Keys(), It.IsAny<bool?>()), Times.Once());
        }

        [Test]
        public void while_the_new_account_is_refused_the_old_share_still_loses_what_their_access_does()
        {
            Shared("1", "2", "3");
            _server.Setup(s => s.Share("bob", null, It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>())).Throws(new MediaServerException("Plex said: \"No such account\""));
            LinkedTo("bob");

            _access.Single(a => a.ContentType == ContentType.Movie).State = AccessState.Off;
            Subject.SyncAsync(UserId).GetAwaiter().GetResult();
            Subject.SyncAsync(UserId).GetAwaiter().GetResult();

            _server.Verify(s => s.Adopt(ShareId, Keys("2", "3")), Times.Once());
            _account.SharedLibraries.Should().Equal("2", "3");
            _account.RemoteShareId.Should().Be(ShareId);
            ExceptionVerification.ExpectedWarns(3);
        }

        // The old share is on both records, as when Requestarr stopped halfway: the move ends it, never hands it to bob.
        [Test]
        public void a_move_that_was_cut_short_is_finished_by_the_scheduled_check()
        {
            Shared("1", "2", "3");
            _account.Username = "bob";
            var left = new MediaServerAccount { Id = 9, Provider = MediaServerProvider.Plex, Username = "alice", RemoteShareId = ShareId, SharedWith = "alice", SharedLibraries = _account.SharedLibraries };
            Mocker.GetMock<IMediaServerAccountRepository>().Setup(r => r.Unlinked()).Returns(new List<MediaServerAccount> { left });
            _server.Setup(s => s.Share("bob", null, It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>())).Returns("share-2");

            Subject.Execute(new MediaServerShareCheckCommand());

            _server.Verify(s => s.Share("bob", ShareId, It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>()), Times.Never());
            _server.Verify(s => s.Share("alice", ShareId, Keys(), It.IsAny<bool?>()), Times.Once());
            (_account.RemoteShareId, _account.SharedWith).Should().Be(("share-2", "bob"));
        }

        [Test]
        public void an_old_share_the_server_cant_end_now_is_left_for_the_scheduled_check()
        {
            Shared("1", "2", "3");
            _server.Setup(s => s.Share("bob", null, It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>())).Returns("share-2");
            _server.Setup(s => s.Share("alice", ShareId, Keys(), It.IsAny<bool?>())).Throws(new MediaServerException("away"));

            LinkedTo("bob");

            _account.RemoteShareId.Should().Be("share-2");
            _account.ShareError.Should().BeNull();
            Mocker.GetMock<IMediaServerAccountRepository>().Verify(r => r.Insert(It.Is<MediaServerAccount>(a => a.UserId == null && a.Username == "alice" && a.RemoteShareId == ShareId)), Times.Once());
            Mocker.GetMock<IMediaServerAccountRepository>().Verify(r => r.Delete(It.IsAny<int>()), Times.Never());
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void someone_suspended_and_relinked_has_no_share_left()
        {
            Shared("1", "2", "3");
            _user.Status = UserStatus.Suspended;

            LinkedTo("bob");

            _server.Verify(s => s.Share("alice", ShareId, Keys(), It.IsAny<bool?>()), Times.Once());
            _account.RemoteShareId.Should().BeNull();
            _account.ShareStatus.Should().Be(ShareStatus.Revoked);
        }

        [Test]
        public void someone_already_connected_has_the_libraries_at_once_and_isnt_told_to_accept_anything()
        {
            _server.Setup(s => s.Share("alice", null, It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>()))
                .Callback(() => _server.Setup(s => s.Shares()).Returns(new List<MediaServerShare> { new(ShareId, "alice", "") { Accepted = DateTime.UtcNow } }))
                .Returns(ShareId);

            Subject.HandleAsync(new MediaServerLinkedEvent(UserId));

            Posted(MemberChannel).Should().Equal("**Plex libraries shared** with `alice`: Movies, TV Shows, Anime. They're in your Plex now.");
            Posted(AdminFeedChannel).Should().Equal("**Alice**: Plex libraries shared with `alice`: Movies, TV Shows, Anime.");
            _account.ShareStatus.Should().Be(ShareStatus.Invited, "the setup steps are still to come");
        }

        [Test]
        public void a_member_who_left_the_share_is_invited_again_and_told()
        {
            Shared("1", "2", "3");
            _access.Single(a => a.ContentType == ContentType.Tv).State = AccessState.Off;
            _server.Setup(s => s.Share("alice", ShareId, It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>())).Returns("share-2");

            Subject.HandleAsync(new ModelEvent<UserMediaAccess>(_access[1], ModelAction.Updated));

            _account.RemoteShareId.Should().Be("share-2");
            Posted(MemberChannel).Should().ContainSingle().Which.Should().Contain("Accept it in Plex");
            Audited(MediaServerSharing.InviteAction).Should().Be("Plex alice: Movies");
        }

        [Test]
        public void changes_close_together_are_followed_once_they_settle()
        {
            Subject.QuietPeriod = TimeSpan.FromMilliseconds(500);

            var first = Task.Run(() => Subject.HandleAsync(new ModelEvent<UserMediaAccess>(_access[0], ModelAction.Updated)));
            Thread.Sleep(100);
            var second = Task.Run(() => Subject.HandleAsync(new ModelEvent<UserMediaAccess>(_access[1], ModelAction.Updated)));
            Task.WaitAll(first, second);

            _server.Verify(s => s.Share(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>()), Times.Once());
        }

        [Test]
        public void a_member_without_a_linked_account_is_never_synced()
        {
            Mocker.GetMock<IMediaServerAccountRepository>().Setup(r => r.GetForUser(UserId)).Returns(new List<MediaServerAccount>());

            Subject.HandleAsync(new ModelEvent<RequestarrUser>(_user, ModelAction.Updated));

            Mocker.GetMock<IRequestarrUserRepository>().Verify(r => r.Find(UserId), Times.Never());
        }

        [Test]
        public void a_failed_update_is_kept_told_once_and_tried_again()
        {
            _server.Setup(s => s.Share(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>()))
                .Throws(new MediaServerException("Plex's account service refused the request (500)."));

            Subject.HandleAsync(new MediaServerLinkedEvent(UserId));
            Subject.Execute(new MediaServerShareCheckCommand());

            _account.ShareError.Should().Contain("refused");
            Posted(AdminChannel).Should().ContainSingle().Which.Should().Contain("tries again every 15 minutes");
            Audited(MediaServerSharing.FailedAction).Should().Contain("refused");

            _server.Setup(s => s.Share("alice", null, It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>())).Returns(ShareId);
            Subject.Execute(new MediaServerShareCheckCommand());

            _account.ShareError.Should().BeNull();
            _account.RemoteShareId.Should().Be(ShareId);
            ExceptionVerification.ExpectedWarns(2);
        }

        [Test]
        public void nobody_is_invited_or_loses_their_share_while_the_server_cant_list_every_share()
        {
            _server.Setup(s => s.EveryShare()).Throws(new MediaServerException("away"));
            Subject.HandleAsync(new MediaServerLinkedEvent(UserId));

            Shared("1");
            _account.Username = "ALICE";
            Subject.HandleAsync(new MediaServerLinkedEvent(UserId));

            _server.Verify(s => s.Share(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>()), Times.Never());
            _account.RemoteShareId.Should().Be(ShareId);
            ExceptionVerification.ExpectedWarns(2);
        }

        [TestCase(null)]
        [TestCase("Plex's account service refused the request (400).")]
        public void an_invite_that_waits_under_another_name_is_no_failure_and_is_put_right_once_accepted(string earlierError)
        {
            _account.ShareError = earlierError;
            _account.ShareStatus = ShareStatus.Invited;
            var invite = new MediaServerShare("77", "", "alice@example.com", new[] { "1" });
            _server.Setup(s => s.Shares()).Returns(new List<MediaServerShare> { invite });
            RefusesASecondInvite();

            Subject.Execute(new MediaServerShareCheckCommand());
            Subject.HandleAsync(new ModelEvent<UserMediaAccess>(_access[0], ModelAction.Updated));
            Subject.Execute(new MediaServerShareCheckCommand());

            Posted(AdminChannel).Should().BeEmpty();
            Posted(MemberChannel).Should().BeEmpty();
            _account.ShareStatus.Should().Be(ShareStatus.Invited);

            _server.Setup(s => s.Shares()).Returns(new List<MediaServerShare> { invite with { Username = "alice", Accepted = DateTime.UtcNow } });
            _server.Setup(s => s.Adopt("77", It.IsAny<IReadOnlyCollection<string>>())).Returns("77");
            Subject.Execute(new MediaServerShareCheckCommand());

            _server.Verify(s => s.Adopt("77", Keys("1", "2", "3")), Times.Once());
            _account.RemoteShareId.Should().Be("77");
            _account.ShareError.Should().BeNull();
            _account.ShareStatus.Should().Be(ShareStatus.Invited, "the setup steps are still to come");
            Posted(AdminFeedChannel).Should().BeEmpty("nobody was invited again");
        }

        [Test]
        public void a_refused_second_invite_is_a_failure_when_none_of_the_waiting_ones_can_be_theirs()
        {
            var bob = new MediaServerAccount { Id = 4, UserId = 9, Provider = MediaServerProvider.Plex, Username = "bob", RemoteShareId = "50", SharedWith = "bob" };
            Mocker.GetMock<IMediaServerAccountRepository>().Setup(r => r.Linked()).Returns(() => new List<MediaServerAccount> { _account, bob });
            _server.Setup(s => s.Shares()).Returns(new List<MediaServerShare> { new("50", "", "bob@example.com") });
            RefusesASecondInvite();

            Subject.HandleAsync(new MediaServerLinkedEvent(UserId));

            Posted(AdminChannel).Should().ContainSingle().Which.Should().Contain("already sharing this server");
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void while_the_invite_waits_a_refusal_is_told_once_and_the_server_being_away_is_not()
        {
            var invite = new List<MediaServerShare> { new("77", "", "alice@example.com", new[] { "1" }) };
            _server.Setup(s => s.Shares()).Returns(invite);
            RefusesASecondInvite();
            Subject.HandleAsync(new MediaServerLinkedEvent(UserId));

            foreach (var failure in new[] { new MediaServerException("away"), Answered(HttpStatusCode.BadGateway), Answered(HttpStatusCode.TooManyRequests) })
            {
                CheckedWhile(failure);
            }

            Posted(AdminChannel).Should().BeEmpty();
            CheckedWhile(Answered(HttpStatusCode.Unauthorized));
            CheckedWhile(Answered(HttpStatusCode.Unauthorized));
            Posted(AdminChannel).Should().ContainSingle();
            ExceptionVerification.ExpectedWarns(5);

            static MediaServerException Answered(HttpStatusCode status)
            {
                var request = new HttpRequest("http://plex.test");

                return new MediaServerException("refused", new HttpException(request, new HttpResponse(request, new HttpHeader(), new CookieCollection(), string.Empty, 0, status)));
            }

            // A check that fails so, then one that finds the invite still waiting.
            void CheckedWhile(MediaServerException failure)
            {
                _server.Setup(s => s.EveryShare()).Throws(failure);
                Subject.Execute(new MediaServerShareCheckCommand());
                _server.Setup(s => s.EveryShare()).Returns(invite);
                Subject.Execute(new MediaServerShareCheckCommand());
                _account.ShareStatus.Should().Be(ShareStatus.Invited);
            }
        }

        [Test]
        public void an_invite_accepted_while_they_were_suspended_still_gets_its_setup_steps()
        {
            var invite = new MediaServerShare("77", "", "alice@example.com", new[] { "1" });
            _server.Setup(s => s.Shares()).Returns(new List<MediaServerShare> { invite });
            RefusesASecondInvite();
            Subject.HandleAsync(new MediaServerLinkedEvent(UserId));

            _user.Status = UserStatus.Suspended;
            Subject.HandleAsync(new ModelEvent<RequestarrUser>(_user, ModelAction.Updated));
            _user.Status = UserStatus.Active;
            _server.Setup(s => s.Shares()).Returns(new List<MediaServerShare> { invite with { Username = "alice", Accepted = DateTime.UtcNow.AddMinutes(1) } });
            _server.Setup(s => s.Adopt("77", It.IsAny<IReadOnlyCollection<string>>())).Returns("77");
            Subject.HandleAsync(new ModelEvent<RequestarrUser>(_user, ModelAction.Updated));

            _account.RemoteShareId.Should().Be("77");
            _account.ShareStatus.Should().Be(ShareStatus.Invited);
            _account.SetupFrom.Should().BeBefore(DateTime.UtcNow.AddMinutes(1), "they accepted after it was noticed, so the steps are posted");
        }

        [Test]
        public void what_the_server_said_pings_nobody_and_formats_nothing()
        {
            _server.Setup(s => s.Share(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>()))
                .Throws(new MediaServerException("Plex said: \"Ask <@123> about **this**.\""));

            Subject.HandleAsync(new MediaServerLinkedEvent(UserId));

            Posted(AdminChannel).Should().ContainSingle().Which.Should().Contain("Plex said: \"Ask \\<@\u200b123\\> about \\*\\*this\\*\\*.\" It tries again every 15 minutes.");
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void without_a_media_server_connected_nothing_is_shared()
        {
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition>());

            Subject.HandleAsync(new MediaServerLinkedEvent(UserId));

            _server.Verify(s => s.Share(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>()), Times.Never());
            _account.ShareStatus.Should().Be(ShareStatus.None);
        }

        private void LinkedTo(string username)
        {
            _account.Username = username;
            Subject.HandleAsync(new MediaServerLinkedEvent(UserId));
        }

        private void OldShareIsUntouched()
        {
            _account.RemoteShareId.Should().Be(ShareId);
            _account.SharedWith.Should().Be("alice");
            _server.Verify(s => s.Share("alice", It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>()), Times.Never());
            _server.Verify(s => s.Adopt(It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>()), Times.Never());
        }

        private void RefusesASecondInvite(string username = "alice") =>
            _server.Setup(s => s.Share(username, null, It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<bool?>()))
                .Throws(new AlreadySharedException("Plex said: \"You're already sharing this server with alice. Please edit your existing share.\""));

        // Alice's account, already shared these libraries by the admin, linked and taken over.
        private void TakenOver(params string[] libraries)
        {
            _server.Setup(s => s.Shares()).Returns(new List<MediaServerShare> { new("41", "alice", "", libraries) { Accepted = DateTime.UtcNow } });
            _server.Setup(s => s.Adopt("41", It.IsAny<IReadOnlyCollection<string>>())).Returns("41");

            Subject.HandleAsync(new MediaServerLinkedEvent(UserId));
        }

        private static IReadOnlyCollection<string> Keys(params string[] keys) =>
            It.Is<IReadOnlyCollection<string>>(l => l.SequenceEqual(keys));

        private void Shared(params string[] keys)
        {
            _account.RemoteShareId = ShareId;
            _account.SharedWith = _account.Username;
            _account.SharedLibraries = keys.ToList();
            _account.ShareStatus = ShareStatus.Invited;
        }

        private List<string> Posted(ulong channel) =>
            Mocker.GetMock<IDiscordGuildGateway>().Invocations
                .Where(i => i.Method.Name == nameof(IDiscordGuildGateway.SendMessageAsync) && (ulong)i.Arguments[0] == channel)
                .Select(i => ((InteractionReply)i.Arguments[1]).Content)
                .ToList();

        private string Audited(string action) =>
            Mocker.GetMock<IAuditService>().Invocations
                .Where(i => i.Method.Name == nameof(IAuditService.Record) && (string)i.Arguments[1] == action)
                .Select(i => (string)i.Arguments[4])
                .LastOrDefault() ?? throw new InvalidOperationException($"{action} wasn't audited");
    }
}
