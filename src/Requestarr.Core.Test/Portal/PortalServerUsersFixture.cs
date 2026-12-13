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
            _shares = new List<MediaServerShare>
            {
                new("1", "oneradchad", "chad@example.com"),
                new("2", "linked-already", "linked@example.com"),
                new("3", "stranger", "stranger@example.com")
            };
            _accounts = new List<MediaServerAccount> { new() { UserId = 20, Provider = MediaServerProvider.Plex, Username = "LINKED@example.com" } };

            _server = new Mock<IMediaServer>();
            _server.SetupGet(s => s.Provider).Returns(MediaServerProvider.Plex);
            _server.Setup(s => s.Shares()).Returns(() => _shares);
            var plex = new MediaServerDefinition { Id = 1, Name = "Plex", Implementation = "Plex", Enable = true };
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition> { plex });
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.GetInstance(plex)).Returns(_server.Object);
            Mocker.GetMock<IMediaServerAccountRepository>().Setup(r => r.All()).Returns(() => _accounts);
            Mocker.GetMock<IMediaServerAccountRepository>().Setup(r => r.Find(It.IsAny<int>(), MediaServerProvider.Plex))
                .Returns<int, MediaServerProvider>((id, _) => _accounts.FirstOrDefault(a => a.UserId == id));

            Mocker.GetMock<IRequestarrUserRepository>().Setup(r => r.All()).Returns(new List<RequestarrUser>
            {
                Member(10, "Chad", UserStatus.Active),
                Member(20, "Linked", UserStatus.Active),
                Member(30, "Gone", UserStatus.Removed),
                new() { Id = 40, DisplayName = "Imported only", Status = UserStatus.Active },
                Member(50, "Paused", UserStatus.Suspended)
            });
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
                new PortalServerUser("1", "oneradchad", "chad@example.com", 10, ServerUserMatch.Same),
                new PortalServerUser("3", "stranger", "stranger@example.com", null, ServerUserMatch.None));
            list.Members.Select(m => m.Name).Should().Equal("Chad", "Paused");
        }

        [Test]
        public void an_account_renamed_on_the_server_since_it_was_linked_isnt_offered_again()
        {
            _accounts.Add(new MediaServerAccount { UserId = 50, Provider = MediaServerProvider.Plex, Username = "old-name", RemoteShareId = "3" });

            Subject.List().Users.Select(u => u.Username).Should().Equal("oneradchad");
        }

        [Test]
        public void a_server_that_cant_be_read_says_why_instead_of_listing_nobody()
        {
            _server.Setup(s => s.Shares()).Throws(new MediaServerException("plex.tv couldn't be reached."));

            var list = Subject.List();

            list.Error.Should().Be("plex.tv couldn't be reached.");
            list.Users.Should().BeEmpty();
        }

        [Test]
        public void nothing_is_listed_while_no_media_server_is_connected()
        {
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition>());

            Subject.List().Should().BeNull();
            Subject.Link(10, "oneradchad", _admin).Success.Should().BeFalse();
        }

        [Test]
        public void linking_goes_through_the_members_own_link_and_never_replaces_one()
        {
            Mocker.GetMock<IPortalMemberActions>().Setup(m => m.LinkMediaServer(10, MediaServerProvider.Plex, "oneradchad", _admin)).Returns(ServiceResult.Ok("Linked."));

            Subject.Link(10, "oneradchad", _admin).Success.Should().BeTrue();
            Subject.Link(20, "linked-already", _admin).Message.Should().Be("That member is already linked.");
            Mocker.GetMock<IPortalMemberActions>().Verify(m => m.LinkMediaServer(20, It.IsAny<MediaServerProvider>(), It.IsAny<string>(), It.IsAny<Actor>()), Times.Never());
        }

        private static RequestarrUser Member(int id, string name, UserStatus status) =>
            new() { Id = id, DisplayName = name, Status = status, PrivateChannelId = id.ToString(), Added = DateTime.UtcNow };
    }
}
