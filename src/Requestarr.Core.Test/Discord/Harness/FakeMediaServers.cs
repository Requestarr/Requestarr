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

        // Only Plex has downloads to turn on, and its own guides.
        public MediaServerHelp Help() => this.ToLinkOn() switch
        {
            null => null,
            MediaServerProvider.Plex => new MediaServerHelp("Plex", true, PlexHelp.Own),
            var other => new MediaServerHelp(other.ToString(), false, MediaServerOwnHelp.None)
        };
    }
}
