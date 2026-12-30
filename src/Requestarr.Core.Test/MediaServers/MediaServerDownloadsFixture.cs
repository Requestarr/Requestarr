using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using Requestarr.Core.Audit;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.MediaServers
{
    [TestFixture]
    public class MediaServerDownloadsFixture : CoreTest<MediaServerDownloads>
    {
        private const int MemberId = 7;
        private const int ServerId = 3;
        private static readonly Actor Admin = Actor.Web("admin");

        private readonly MediaServerAccount _linked = new() { Id = 1, UserId = MemberId, Provider = MediaServerProvider.Plex, Username = "alice", RemoteShareId = "41", SharedWith = "alice" };

        private RequestarrUser _member;
        private Mock<IMediaServer> _server;
        private List<MediaServerShare> _shares;

        [SetUp]
        public void Setup()
        {
            _linked.Downloads = null;
            _linked.RemoteShareId = "41";
            _linked.ShareStatus = ShareStatus.Active;
            _member = new RequestarrUser { Id = MemberId, Status = UserStatus.Suspended };
            _shares = new List<MediaServerShare>
            {
                new("41", "alice", "alice@example.com") { Downloads = true },
                new("42", "bob", "") { Downloads = true },
                new("43", "", "new@example.com") { Downloads = true },
                new("44", "carol", "") { Downloads = false },
                new("45", "", "") { Unnamed = "Kids" }
            };

            var plex = new MediaServerDefinition { Id = ServerId, Name = "Plex", Implementation = "Plex", Enable = true };
            _server = new Mock<IMediaServer>();
            _server.SetupGet(s => s.Provider).Returns(MediaServerProvider.Plex);
            _server.SetupGet(s => s.OffersDownloads).Returns(true);
            _server.SetupGet(s => s.Definition).Returns(plex);
            _server.Setup(s => s.Shares()).Returns(() => _shares.ToList());
            _server.Setup(s => s.EveryShare()).Returns(() => _shares.ToList());
            Mocker.GetMock<IRequestarrUserRepository>().Setup(r => r.All()).Returns(new List<RequestarrUser> { _member });
            _server.Setup(s => s.SetDownloads(It.IsAny<MediaServerShare>(), It.IsAny<bool>()))
                .Callback((MediaServerShare share, bool allowed) => _shares[_shares.FindIndex(s => s.Id == share.Id)] = share with { Downloads = allowed });
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition> { plex });
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.GetInstance(plex)).Returns(_server.Object);
            Mocker.GetMock<IMediaServerAccountRepository>().Setup(r => r.Linked()).Returns(new List<MediaServerAccount> { _linked });
        }

        [Test]
        public void one_person_is_changed_and_the_history_says_who_for_whom_and_to_what()
        {
            Subject.Set("41", false, Admin).Should().BeEquivalentTo(new { Success = true, Message = "Downloads are off for alice." });
            Subject.Set("44", true, Admin).Should().BeEquivalentTo(new { Success = true, Message = "Downloads are on for carol." });

            _shares.Where(s => s.Downloads == true).Select(s => s.Id).Should().Equal("42", "43", "44");
            Recorded("user", MemberId, "Plex alice: off");
            Recorded("mediaserver", ServerId, "Plex carol: on");
        }

        [Test]
        public void a_refusal_says_why_and_records_nothing()
        {
            Refuses("41");

            Subject.Set("41", false, Admin).Should().BeEquivalentTo(new { Success = false, Message = "refused" });
            Subject.Set("99", false, Admin).Should().BeEquivalentTo(new { Success = false, Message = MediaServerText.NoAccessNow });

            Mocker.GetMock<IAuditService>().VerifyNoOtherCalls();
        }

        [Test]
        public void turning_off_for_everyone_goes_on_past_a_failure_and_names_it()
        {
            Refuses("42");

            var result = Subject.TurnOffForEveryone(Admin);

            result.Success.Should().BeFalse();
            result.Message.Should().Be("Downloads are off for 2 people. Not changed: bob: refused");
            _shares.Where(s => s.Downloads == true).Select(s => s.Id).Should().Equal("42");
            _server.Verify(s => s.SetDownloads(It.Is<MediaServerShare>(m => m.Id == "44"), It.IsAny<bool>()), Times.Never(), "theirs are off already");
        }

        [Test]
        public void someone_suspended_doesnt_come_back_with_downloads_on_after_everyones_were_turned_off()
        {
            _linked.Downloads = true;

            Subject.TurnOffForEveryone(Admin).Message.Should().Be("Downloads are off for 3 people.");

            _linked.Downloads.Should().BeFalse();
        }

        [TestCase(UserStatus.Suspended, false)]
        [TestCase(UserStatus.Removed, null)]
        public void someone_whose_share_ended_without_its_setting_known_is_off_too_unless_removed(UserStatus status, bool? expected)
        {
            _member.Status = status;
            _linked.RemoteShareId = null;
            _linked.ShareStatus = ShareStatus.Revoked;

            Subject.TurnOffForEveryone(Admin);

            _linked.Downloads.Should().Be(expected);
        }

        [Test]
        public void waiting_invites_that_cant_be_read_are_said_not_missed()
        {
            _server.Setup(s => s.EveryShare()).Throws(new MediaServerException("away"));
            _shares.RemoveAll(s => s.Id == "43");

            Subject.TurnOffForEveryone(Admin).Should().BeEquivalentTo(new { Success = false, Message = "away" });
            Subject.Set("43", false, Admin).Should().BeEquivalentTo(new { Success = false, Message = "away" });
            Subject.Set("41", false, Admin).Success.Should().BeTrue("theirs was read");
        }

        [Test]
        public void a_server_without_download_settings_is_never_asked()
        {
            _server.SetupGet(s => s.OffersDownloads).Returns(false);

            Subject.Set("41", false, Admin).Success.Should().BeFalse();
            Subject.TurnOffForEveryone(Admin).Success.Should().BeFalse();

            _server.Verify(s => s.SetDownloads(It.IsAny<MediaServerShare>(), It.IsAny<bool>()), Times.Never());
        }

        private void Refuses(string shareId) =>
            _server.Setup(s => s.SetDownloads(It.Is<MediaServerShare>(m => m.Id == shareId), It.IsAny<bool>())).Throws(new MediaServerException("refused"));

        private void Recorded(string kind, int id, string detail) =>
            Mocker.GetMock<IAuditService>().Verify(a => a.Record(Admin, MediaServerDownloads.SetAction, kind, id.ToString(), detail), Times.Once());
    }
}
