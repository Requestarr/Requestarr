using System.Collections.Generic;
using System.Linq;

namespace Requestarr.Core.MediaServers
{
    // The media servers the admin has actually connected, one entry per kind (Plex, Jellyfin). Every media server
    // button (such as the link button on member panels) shows only for these.
    public interface IMediaServerConnections
    {
        IReadOnlyList<MediaServerProvider> Connected();

        bool IsConnected(MediaServerProvider provider);

        // Whether a connected media server lists a title's editions, with its Editions setting on.
        bool ShowEditions();

        // The connected one as members' help names and explains it; null while none is.
        MediaServerHelp Help();
    }

    public static class MediaServerConnectionsExtensions
    {
        // The one members link their account on; null while none is connected.
        public static MediaServerProvider? ToLinkOn(this IMediaServerConnections connections) => connections.Connected().Select(p => (MediaServerProvider?)p).FirstOrDefault();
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

        public bool ShowEditions() => _factory.All().Any(d => d.Enable && _factory.GetInstance(d).ShowsEditions);

        public MediaServerHelp Help() =>
            this.ToLinkOn() is { } provider && _factory.Connected(provider) is { } server
                ? new MediaServerHelp(provider.ToString(), server.OffersDownloads, server.OwnHelp)
                : null;
    }
}
