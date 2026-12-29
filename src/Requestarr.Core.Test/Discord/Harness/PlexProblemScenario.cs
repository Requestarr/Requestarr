using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Moq;
using NUnit.Framework;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;

namespace Requestarr.Core.Test.Discord.Harness
{
    // A Plex server connected, to be compared with what the apps have. Waits pass at once.
    public abstract class PlexProblemScenario : RequestMessageScenario
    {
        private DateTime _now;

        protected FakePlexServer Plex { get; private set; }

        protected MediaServerDefinition Server { get; private set; }

        protected IMediaServerProblems Problems => Mocker.Resolve<IMediaServerProblems>();

        protected List<InteractionReply> Posts => Discord.Channels[AdminChannel].Messages.Where(m => m.Content?.StartsWith("**Plex check:**") == true).ToList();

        [SetUp]
        public void ConnectPlex()
        {
            _now = DateTime.UtcNow;
            Plex = new FakePlexServer();

            var factory = Mocker.GetMock<IMediaServerFactory>();
            Server = new MediaServerDefinition { Id = 3, Name = "Plex", Implementation = "Plex", Enable = true, Settings = new PlexSettings { AuthToken = "token", Url = "http://plex", ServerId = "server" } };
            factory.Setup(f => f.All()).Returns(new List<MediaServerDefinition> { Server });
            factory.Setup(f => f.GetInstance(It.IsAny<MediaServerDefinition>()))
                .Returns((MediaServerDefinition d) => new Plex(Mocker.GetMock<IPlexTv>().Object, Plex, TestLogger) { Definition = d });

            var fixes = (MediaServerFixes)Mocker.Resolve<IMediaServerFixes>();
            fixes.Clock = () => _now;
            fixes.Pause = time =>
            {
                _now += time;
                return Task.CompletedTask;
            };
        }

        protected async Task<InteractionRun> Press(string customId) =>
            await Harness.SendAsync(FakeInteraction.Button(customId).By(FakeDiscordGuild.Owner, "owner").InGuild(FakeDiscordGuild.Guild).InChannel(AdminChannel));
    }
}
