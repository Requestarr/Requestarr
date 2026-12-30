using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Moq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;

namespace Requestarr.Core.Test.Discord.Harness
{
    // A Plex server connected, to be compared with what the apps have. Waits pass at once.
    public abstract class PlexProblemScenario : RequestMessageScenario
    {
        protected const string SeveranceSeason = $"{FakePlexServer.Tv}/Severance (2022)/Season 1";

        private DateTime _now;

        protected FakePlexServer Plex { get; private set; }

        protected MediaServerDefinition Server { get; private set; }

        protected IMediaServerProblems Problems => Mocker.Resolve<IMediaServerProblems>();

        protected List<InteractionReply> Posts => Discord.Channels[AdminChannel].Messages.Where(m => m.Content?.StartsWith("**Library repair:**") == true).ToList();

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

        protected static PlexItem SeveranceAtHome => new("6", "Severance at Home", 2020, new[] { "tvdb://462015" }) { Guid = "plex://show/home" };

        // Its two episodes are downloaded, and Plex has the first one under another show. Its ID in Sonarr.
        protected int AddSeveranceWithItsFirstEpisodeElsewhere()
        {
            var series = Sonarr.AddToLibrary(Severance);
            Sonarr.Catalog.Single(c => c.TvdbId == Severance).Path = "/data/tv/Severance (2022)";
            Sonarr.Season(series, 1, aired: 2, withFiles: 2);
            Sonarr.FilesOf[series] = Sonarr.Episodes[series].Where(e => e.SeasonNumber == 1)
                .Select(e => new LibraryFile(e.EpisodeFileId.Value, new JObject()) { SeasonNumber = 1, Path = $"/data/tv/Severance (2022)/Season 1/e{e.EpisodeNumber}.mkv" }).ToList();

            const string First = $"{SeveranceSeason}/e1.mkv";
            const string Second = $"{SeveranceSeason}/e2.mkv";
            Plex.Disk[First] = Plex.Disk[Second] = true;
            Plex.Items.Add(new PlexItem("5", "Severance", 2022, new[] { $"tvdb://{Severance}" }) { Guid = "plex://show/severance" });
            Plex.Items.Add(SeveranceAtHome);
            Plex.Under[First] = "6";
            Plex.Under[Second] = "5";
            Plex.Known[$"tvdb-{Severance}"] = Plex.Items[0];

            return series;
        }

        protected async Task<InteractionRun> Press(string customId) =>
            await Harness.SendAsync(FakeInteraction.Button(customId).By(FakeDiscordGuild.Owner, "owner").InGuild(FakeDiscordGuild.Guild).InChannel(AdminChannel));
    }
}
