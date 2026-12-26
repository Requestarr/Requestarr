using System;
using System.Collections.Generic;
using System.Linq;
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
        private bool _isDown;
        private int _invites;
        private MediaServerSharing _sharing;

        [SetUp]
        public void Setup()
        {
            _shares = new Dictionary<string, MediaServerShare>();
            _isDown = false;
            _invites = 0;

            Mocker.SetConstant<IRequestarrUserRepository>(Mocker.Resolve<RequestarrUserRepository>());
            Mocker.SetConstant<IUserIdentityRepository>(Mocker.Resolve<UserIdentityRepository>());
            Mocker.SetConstant<IUserMediaAccessRepository>(Mocker.Resolve<UserMediaAccessRepository>());
            Mocker.SetConstant<IMediaServerAccountRepository>(Mocker.Resolve<MediaServerAccountRepository>());
            Mocker.SetConstant<IAuditRepository>(Mocker.Resolve<AuditRepository>());
            Mocker.SetConstant<IAuditService>(Mocker.Resolve<AuditService>());
            Mocker.SetConstant<IUserManagementService>(Mocker.Resolve<UserManagementService>());
            UseServer();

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
        public void a_link_only_goes_to_a_member_with_a_channel_and_no_link()
        {
            var linked = Member("Bob", ContentType.Movie);
            var taken = Member("Alice", ContentType.Movie);
            var importedOnly = Mocker.Resolve<IRequestarrUserRepository>().Insert(new RequestarrUser { DisplayName = "Imported", Status = UserStatus.Active, Added = DateTime.UtcNow }).Id;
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
            server.Setup(s => s.Adopt(It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>())).Returns<string, IReadOnlyCollection<string>>((id, libraries) => Answer(() => Hold(id, libraries)));
            server.Setup(s => s.Share(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>()))
                .Returns<string, string, IReadOnlyCollection<string>>((account, id, libraries) => Answer(() => Share(account, id, libraries)));

            var plex = new MediaServerDefinition { Id = 1, Name = "Plex", Implementation = "Plex", Enable = true };
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition> { plex });
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.GetInstance(plex)).Returns(server.Object);
            Mocker.GetMock<IMediaServerConnections>().Setup(c => c.Connected()).Returns(new[] { MediaServerProvider.Plex });
        }

        private T Answer<T>(Func<T> answer) => _isDown ? throw new MediaServerException("down") : answer();

        private string Hold(string id, IReadOnlyCollection<string> libraries)
        {
            if (!_shares.TryGetValue(id, out var share))
            {
                return null;
            }

            _shares[id] = share with { Libraries = libraries.OrderBy(l => l).ToList() };

            return id;
        }

        private string Share(string account, string id, IReadOnlyCollection<string> libraries)
        {
            if (libraries.Count == 0)
            {
                _shares.Remove(id ?? string.Empty);

                return null;
            }

            if (id == null)
            {
                id = $"invite-{++_invites}";
                _shares[id] = new MediaServerShare(id, account, null);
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
