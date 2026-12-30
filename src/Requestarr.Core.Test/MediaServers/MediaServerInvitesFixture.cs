using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.MediaServers
{
    // The setup steps reach a member once, when their invite is accepted, and nobody who was in already.
    [TestFixture]
    public class MediaServerInvitesFixture : CoreTest<MediaServerInvites>
    {
        private const ulong Channel = 555;

        private static readonly MediaServerSetup Steps = new("You're in", "Pin them.", new[] { new MediaServerSetupLink("Open", "https://example.com/") });

        private RequestarrUser _user;
        private MediaServerAccount _account;
        private DateTime? _accepted;
        private bool _online;
        private Mock<IMediaServer> _server;

        [SetUp]
        public void Setup()
        {
            _online = true;
            _accepted = null;
            _user = new RequestarrUser { Id = 7, Status = UserStatus.Active, PrivateChannelId = Channel.ToString() };
            _account = new MediaServerAccount { Id = 3, UserId = 7, Provider = MediaServerProvider.Plex, Username = "alice", SharedWith = "alice", RemoteShareId = "41", ShareStatus = ShareStatus.Invited };

            _server = new Mock<IMediaServer>();
            _server.SetupGet(s => s.Provider).Returns(MediaServerProvider.Plex);
            _server.Setup(s => s.Shares()).Returns(() => new List<MediaServerShare> { new("40", "bob", "", new[] { "9" }) { Accepted = DateTime.UtcNow }, new("41", "alice", "", new[] { "1", "2" }) { Accepted = _accepted } });
            _server.Setup(s => s.Setup(It.Is<IReadOnlyCollection<string>>(l => l.SequenceEqual(new[] { "1", "2" })))).Returns(Steps);

            var plex = new MediaServerDefinition { Id = 1, Name = "Plex", Implementation = "Plex" };
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition> { plex });
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.GetInstance(plex)).Returns(_server.Object);
            Mocker.GetMock<IRequestarrUserRepository>().Setup(r => r.Find(7)).Returns(() => _user);
            Mocker.GetMock<IMediaServerAccountRepository>().Setup(r => r.Linked()).Returns(() => new List<MediaServerAccount> { _account });
            Mocker.GetMock<IDiscordGuildGateway>().SetupGet(g => g.IsConnected).Returns(() => _online);
        }

        [Test]
        public async Task an_accepted_invite_gets_the_steps_once()
        {
            await Subject.CheckAsync();
            Posted().Should().BeEmpty();
            _account.ShareStatus.Should().Be(ShareStatus.Invited);

            _accepted = DateTime.UtcNow;
            await Subject.CheckAsync();
            await Subject.CheckAsync();

            var steps = Posted().Should().ContainSingle().Subject;
            steps.Content.Should().Be("**You're in**\nPin them.");
            steps.Buttons.Single().Url.Should().Be("https://example.com/");
            _account.ShareStatus.Should().Be(ShareStatus.Active);
            _server.Verify(s => s.Shares(), Times.Exactly(2), "nothing is asked once no invite waits");
        }

        [Test]
        public async Task one_accepted_while_the_bot_was_off_gets_them_when_its_back()
        {
            _accepted = DateTime.UtcNow.AddDays(-3);
            _online = false;
            await Subject.CheckAsync();
            _account.ShareStatus.Should().Be(ShareStatus.Invited);

            _online = true;
            await Subject.CheckAsync();

            Posted().Should().ContainSingle();
        }

        [Test]
        public async Task one_accepted_before_the_update_is_only_noted()
        {
            _account.SetupFrom = DateTime.UtcNow;
            _accepted = DateTime.UtcNow.AddHours(-1);

            await Subject.CheckAsync();

            Posted().Should().BeEmpty();
            _account.ShareStatus.Should().Be(ShareStatus.Active);
        }

        [Test]
        public async Task one_still_waiting_at_the_update_gets_them_when_accepted()
        {
            _account.SetupFrom = DateTime.UtcNow.AddDays(-1);
            _accepted = DateTime.UtcNow;

            await Subject.CheckAsync();

            Posted().Should().ContainSingle();
            _account.SetupFrom.Should().BeNull();
        }

        [Test]
        public async Task a_server_without_steps_posts_nothing()
        {
            _accepted = DateTime.UtcNow;
            _server.Setup(s => s.Setup(It.IsAny<IReadOnlyCollection<string>>())).Returns((MediaServerSetup)null);

            await Subject.CheckAsync();

            Posted().Should().BeEmpty();
            _account.ShareStatus.Should().Be(ShareStatus.Active);
        }

        [Test]
        public async Task a_post_that_fails_is_tried_again_however_long_ago_the_invite_was_accepted()
        {
            _accepted = DateTime.UtcNow.AddDays(-3);
            Mocker.GetMock<IDiscordGuildGateway>().Setup(g => g.SendMessageAsync(Channel, It.IsAny<InteractionReply>())).ThrowsAsync(new InvalidOperationException("gone"));
            await Subject.CheckAsync();
            _account.ShareStatus.Should().Be(ShareStatus.Invited);

            Mocker.GetMock<IDiscordGuildGateway>().Setup(g => g.SendMessageAsync(Channel, It.IsAny<InteractionReply>())).ReturnsAsync(1UL);
            await Subject.CheckAsync();
            _account.ShareStatus.Should().Be(ShareStatus.Active);

            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public async Task someone_suspended_gets_them_once_theyre_back()
        {
            _accepted = DateTime.UtcNow;
            _user.Status = UserStatus.Suspended;
            await Subject.CheckAsync();
            Posted().Should().BeEmpty();

            _user.Status = UserStatus.Active;
            await Subject.CheckAsync();
            Posted().Should().ContainSingle();
        }

        [Test]
        public async Task a_server_that_doesnt_answer_is_asked_again_later()
        {
            _server.Setup(s => s.Shares()).Throws(new MediaServerException("away"));

            await Subject.CheckAsync();

            _account.ShareStatus.Should().Be(ShareStatus.Invited);
        }

        private List<InteractionReply> Posted() =>
            Mocker.GetMock<IDiscordGuildGateway>().Invocations
                .Where(i => i.Method.Name == nameof(IDiscordGuildGateway.SendMessageAsync) && (ulong)i.Arguments[0] == Channel)
                .Select(i => (InteractionReply)i.Arguments[1])
                .ToList();
    }
}
