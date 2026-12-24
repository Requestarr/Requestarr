using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.HealthCheck;
using Requestarr.Core.MediaServers;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.MediaServers
{
    // A Plex Pass that lapses after the server was connected: noticed, kept, and said in the web app's health warnings.
    [TestFixture]
    public class PlexPassCheckFixture : TestBase<PlexPassCheck>
    {
        private MediaServerDefinition _plex;

        [SetUp]
        public void TurnEditionsOn() => _plex = Server("Plex");

        private static MediaServerDefinition Server(string name) =>
            new() { Name = name, Implementation = nameof(Plex), Enable = true, Settings = new PlexSettings { Editions = true } };

        private void Connected(bool changed, bool shows)
        {
            var server = new Mock<IMediaServer>();
            server.Setup(s => s.CheckEditions()).Returns(changed);
            server.SetupGet(s => s.ShowsEditions).Returns(shows);
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition> { _plex });
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.GetInstance(_plex)).Returns(server.Object);
        }

        private void VerifySaved(Times times) =>
            Mocker.GetMock<IMediaServerRepository>().Verify(r => r.SetFields(_plex, It.IsAny<Expression<Func<MediaServerDefinition, object>>[]>()), times);

        [Test]
        public void a_lapsed_plex_pass_is_kept_and_warned_about()
        {
            Connected(changed: true, shows: false);

            var check = Subject.Check();

            check.Type.Should().Be(HealthCheckResult.Warning);
            check.Message.Should().Be(MediaServerText.NoPlexPass("Plex"));
            VerifySaved(Times.Once());
        }

        [Test]
        public void every_server_is_asked_and_named()
        {
            var second = Server("Plex 2");
            Connected(changed: true, shows: false);
            var server = Mocker.GetMock<IMediaServerFactory>().Object.GetInstance(_plex);
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All()).Returns(new List<MediaServerDefinition> { _plex, second });
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.GetInstance(second)).Returns(server);

            Subject.Check().Message.Should().Contain("Plex:").And.Contain("Plex 2:");
        }

        [Test]
        public void nothing_is_saved_or_said_while_it_stays()
        {
            Connected(changed: false, shows: true);

            Subject.Check().Type.Should().Be(HealthCheckResult.Ok);
            VerifySaved(Times.Never());
        }

        [Test]
        public void editions_turned_off_asks_nothing()
        {
            Connected(changed: true, shows: false);
            ((PlexSettings)_plex.Settings).Editions = false;

            Subject.Check().Type.Should().Be(HealthCheckResult.Ok);
            VerifySaved(Times.Never());
        }
    }
}
