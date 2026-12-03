using System.Collections.Generic;
using System.Linq;

namespace Requestarr.Core.MediaServers
{
    // The media servers the admin has actually connected, one entry per kind (Plex, Jellyfin). Every media server
    // button (the welcome channel's, Link Plex on member panels) shows only for these.
    public interface IMediaServerConnections
    {
        IReadOnlyList<MediaServerProvider> Connected();

        bool IsConnected(MediaServerProvider provider);
    }

    public class MediaServerConnections : IMediaServerConnections
    {
        private readonly IMediaServerFactory _factory;

        public MediaServerConnections(IMediaServerFactory factory)
        {
            _factory = factory;
        }

        public IReadOnlyList<MediaServerProvider> Connected() =>
            _factory.All()
                .Where(d => d.Enable)
                .Select(d => _factory.GetInstance(d).Provider)
                .Distinct()
                .ToList();

        public bool IsConnected(MediaServerProvider provider) => Connected().Contains(provider);
    }
}
