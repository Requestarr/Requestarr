using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using Requestarr.Core.Audit;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Portal;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Portal
{
    [TestFixture]
    public class PortalServerUsersFixture : CoreTest<PortalServerUsersService>
    {
        private readonly Actor _admin = Actor.System;
        private Mock<IMediaServer> _server;
        private List<MediaServerShare> _shares;
        private List<MediaServerAccount> _accounts;

        [SetUp]
        public void Setup()
        {
            Mocker.SetConstant<IMediaServerDirectory>(Mocker.Resolve<MediaServerDirectory>());
            Mocker.SetConstant<IMediaServerLinks>(Mocker.Resolve<MediaServerLinks>());
            _shares = new List<MediaServerShare>
            {
                new("1", "oneradchad", "chad@example.com") { Downloads = true },
                new("2", "linked-already", "linked@example.com") { Downloads = false },
                new("3", "stranger", "stranger@example.com")
            };
            _accounts = new List<MediaServerAccount> { new() { UserId = 20, Provider = MediaServerProvider.Plex, Username = "LINKED@example.com" } };

            _server = new Mock<IMediaServer>();
            _server.SetupGet(s => s.Provider).Returns(MediaServerProvider.Plex);
            _server.Setup(s => s.Shares()).Returns(() => _shares);
            var plex = new MediaServerDefinition { Id = 1, Name = "Plex", Implementation = "Plex", Enable = true };
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition> { plex });
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.GetInstance(plex)).Returns(_server.Object);
            Mocker.GetMock<IMediaServerAccountRepository>().Setup(r => r.Linked()).Returns(() => _accounts);
            Mocker.GetMock<IMediaServerAccountRepository>().Setup(r => r.Unlinked()).Returns(new List<MediaServerAccount>());
            Mocker.GetMock<IMediaServerAccountRepository>().Setup(r => r.GetForUser(It.IsAny<int>()))
                .Returns<int>(id => _accounts.Where(a => a.UserId == id).ToList());
            Mocker.GetMock<IMediaServerConnections>().Setup(c => c.Connected()).Returns(new[] { MediaServerProvider.Plex });

            Mocker.GetMock<IRequestarrUserRepository>().Setup(r => r.All()).Returns(new List<RequestarrUser>
            {
                Member(10, "Chad", UserStatus.Active),
                Member(20, "Linked", UserStatus.Active),
                Member(30, "Gone", UserStatus.Removed),
                new() { Id = 40, DisplayName = "Imported only", Status = UserStatus.Imported },
                Member(50, "Paused", UserStatus.Suspended)
            });
            Mocker.GetMock<IRequestarrUserRepository>().Setup(r => r.Find(20)).Returns(Member(20, "Linked", UserStatus.Active));
            Mocker.GetMock<IUserIdentityRepository>().Setup(r => r.All()).Returns(new List<UserIdentity>
            {
                new() { UserId = 10, Provider = UserIdentity.DiscordProvider, ExternalId = "1", Username = "oneradchad" }
            });
        }

        [Test]
        public void lists_the_servers_unlinked_users_with_the_member_matched_first()
        {
            var list = Subject.List();

            list.Server.Should().Be("Plex");
            list.Users.Should().Equal(
                new PortalServerUser("1", "oneradchad", "chad@example.com", 10, ServerUserMatch.Same, Downloads: true),
                new PortalServerUser("3", "stranger", "stranger@example.com", null, ServerUserMatch.None));
            list.Members.Select(m => m.Name).Should().Equal("Chad", "Paused");
            list.Linked.Should().Equal(new MediaServerLink(20, "Linked", "LINKED@example.com", false, ShareId: "2", Downloads: false));
        }

        [Test]
        public void the_owner_is_first_with_the_member_who_may_be_them()
        {
            _server.Setup(s => s.Owner()).Returns(MediaServerShare.OwnedBy("7", "paused", "boss@example.com"));

            var list = Subject.List();

            list.OwnerKnown.Should().BeTrue();
            list.Users[0].Should().Be(new PortalServerUser("owner-7", "paused", "boss@example.com", 50, ServerUserMatch.Same, OwnsServer: true));
            list.Users.Skip(1).Should().OnlyContain(u => !u.OwnsServer);
        }

        [Test]
        public void a_friend_who_matches_a_member_as_well_as_the_owner_keeps_the_suggestion()
        {
            _server.Setup(s => s.Owner()).Returns(MediaServerShare.OwnedBy("7", "OneRadChad", "boss@example.com"));

            Subject.List().Users.Select(u => (u.Username, u.MemberId)).Should().StartWith(new (string, int?)[] { ("OneRadChad", null), ("oneradchad", 10) });
        }

        [Test]
        public void a_linked_owner_is_listed_with_their_member_and_their_account_as_plex_has_it()
        {
            var owner = MediaServerShare.OwnedBy("7", "boss", "linked@example.com");
            _server.Setup(s => s.Owner()).Returns(owner);

            var list = Subject.List();

            list.Linked.Should().Equal(new MediaServerLink(20, "Linked", "LINKED@example.com", false, owner));
            list.Users.Should().OnlyContain(u => !u.OwnsServer);
        }

        [Test]
        public void a_server_that_doesnt_say_who_owns_it_has_that_said()
        {
            Subject.List().OwnerKnown.Should().BeFalse();

            _server.Setup(s => s.Owner()).Throws(new MediaServerException("away"));
            Subject.List().OwnerKnown.Should().BeFalse();
        }

        [Test]
        public void someone_plex_gives_no_name_for_is_last_with_whats_known_of_them()
        {
            _shares.Add(new("4", "", "") { Unnamed = "Invite not accepted yet" });

            Subject.List().Users[^1].Should().Be(new PortalServerUser("4", "", "", null, ServerUserMatch.None, Unnamed: "Invite not accepted yet"));
        }

        [Test]
        public void an_account_renamed_on_the_server_since_it_was_linked_isnt_offered_again()
        {
            _accounts.Add(new MediaServerAccount { UserId = 50, Provider = MediaServerProvider.Plex, Username = "old-name", SharedWith = "old-name", RemoteShareId = "3" });

            Subject.List().Users.Select(u => u.Username).Should().Equal("oneradchad");
        }

        [Test]
        public void a_server_that_cant_be_read_says_why_instead_of_listing_nobody()
        {
            _server.Setup(s => s.Shares()).Throws(new MediaServerException("plex.tv couldn't be reached."));

            var list = Subject.List();

            list.Error.Should().Be("plex.tv couldn't be reached.");
            list.Users.Should().BeEmpty();
            list.Linked.Should().ContainSingle();
        }

        [Test]
        public void nothing_is_listed_while_no_media_server_is_connected()
        {
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition>());
            Mocker.GetMock<IMediaServerConnections>().Setup(c => c.Connected()).Returns(Array.Empty<MediaServerProvider>());

            Subject.List().Should().BeNull();
            Subject.Link(10, "oneradchad", _admin).Success.Should().BeFalse();
        }

        [Test]
        public void linking_goes_through_the_members_own_link_and_never_replaces_one()
        {
            Mocker.GetMock<IUserIdentityRepository>().Setup(r => r.GetForUser(10)).Returns(new List<UserIdentity> { new() { UserId = 10, Provider = UserIdentity.DiscordProvider, ExternalId = "1" } });
            Mocker.GetMock<IUserManagementService>().Setup(m => m.LinkMediaServer(1, MediaServerProvider.Plex, "oneradchad", _admin)).Returns(ServiceResult.Ok("Linked."));

            Subject.Link(10, "oneradchad", _admin).Success.Should().BeTrue();
            Subject.Link(20, "linked-already", _admin).Message.Should().Be("That member is already linked.");
            Mocker.GetMock<IUserManagementService>().Verify(m => m.LinkMediaServer(It.IsNotIn(1UL), It.IsAny<MediaServerProvider>(), It.IsAny<string>(), It.IsAny<Actor>()), Times.Never());
        }

        private static RequestarrUser Member(int id, string name, UserStatus status) =>
            new() { Id = id, DisplayName = name, Status = status, PrivateChannelId = id.ToString(), Added = DateTime.UtcNow };
    }
}
