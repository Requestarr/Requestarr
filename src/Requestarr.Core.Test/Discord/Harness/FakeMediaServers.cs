using System.Collections.Generic;
using Requestarr.Core.MediaServers;

namespace Requestarr.Core.Test.Discord.Harness
{
    // The media servers the admin has connected, set by each test.
    public class FakeMediaServers : IMediaServerConnections
    {
        public List<MediaServerProvider> Servers { get; } = new();

        public IReadOnlyList<MediaServerProvider> Connected() => Servers;

        public bool IsConnected(MediaServerProvider provider) => Servers.Contains(provider);

        // Whether a server lists editions (Plex's Editions, with Plex Pass).
        public bool Editions { get; set; }

        public bool ShowEditions() => Editions;

        // Only Plex has setup steps.
        public MediaServerSetup Setup() => IsConnected(MediaServerProvider.Plex) ? PlexSetup.InGeneral : null;
    }
}
