using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Discord.Waiting;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Removals;

namespace Requestarr.Core.Test.Discord.Harness
{
    // Members with a search or card open, and updates that wait for it. One clock for everything.
    public abstract class OpenCardScenario : RemovalScenario
    {
        // What followed from a message that waited being posted.
        protected List<Task> Told { get; } = new();

        [SetUp]
        public void OneClock()
        {
            Told.Clear();
            OpenCards.Now = () => Now;
            HeldUpdates.Now = () => Now;

            Mocker.GetMock<IEventAggregator>().Setup(e => e.PublishEvent(It.IsAny<HeldUpdatePostedEvent>())).Callback<HeldUpdatePostedEvent>(e =>
            {
                Removals.Handle(e);
                Told.Add(Task.Run(() => Removals.HandleAsync(e)));
            });
        }

        protected override bool UpdatesWait => true;

        protected async Task LeftFor(TimeSpan time)
        {
            Now += time;
            await OpenCards.CheckAsync();
        }

        protected async Task Arrived(Request request)
        {
            Radarr.Imported(request.ExternalItemId.Value);
            await Webhook("Download", request);
        }

        // As after a restart: everything known is in the database.
        protected void Restart()
        {
            StartWaiting();
            OpenCards.Now = () => Now;
            HeldUpdates.Now = () => Now;
            Harness = new InteractionHarness(Handlers(), OpenCards) { Guild = Harness.Guild };
        }

        // Also connects what its commands need: an upgrade to offer, a media server and subtitles.
        protected int DuneInTheLibrary()
        {
            const int libraryId = 502;
            var dune = Radarr.Catalog.Single(c => c.TmdbId == Dune);
            dune.LibraryId = libraryId;
            dune.HasFile = true;
            Radarr.ProfileDetails.Add(FakeArr.VideoProfile(1, "WEBDL-720p", 720, "webdl"));
            Radarr.ProfileDetails.Add(FakeArr.VideoProfile(2, "Remux-1080p", 1080, "bluray", "remux"));
            Radarr.ProfileOf[libraryId] = 1;
            ConnectedSubtitles.IsConnected = true;
            Mocker.GetMock<IMediaServerFactory>().Setup(f => f.All())
                .Returns(new List<MediaServerDefinition> { new() { Id = 3, Name = "Plex", Implementation = "Plex", Enable = true, Settings = new PlexSettings { AuthToken = "token", Url = "http://plex", ServerId = "server" } } });
            return libraryId;
        }
    }
}
