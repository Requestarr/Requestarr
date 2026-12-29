using System.Linq;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Subtitles;

namespace Requestarr.Core.Discord.Gateway
{
    // The commands that are only there while something is connected: /repair with a media server, /subtitles with a
    // subtitle app.
    public record OptionalCommands(bool Repair, bool Subtitles)
    {
        public static readonly OptionalCommands All = new(true, true);
        public static readonly OptionalCommands None = new(false, false);
    }

    public interface IOptionalCommandCheck
    {
        OptionalCommands Now();
    }

    public class OptionalCommandCheck : IOptionalCommandCheck
    {
        private readonly IMediaServerConnections _mediaServers;
        private readonly ISubtitleConnection _subtitles;

        public OptionalCommandCheck(IMediaServerConnections mediaServers, ISubtitleConnection subtitles)
        {
            _mediaServers = mediaServers;
            _subtitles = subtitles;
        }

        public OptionalCommands Now() => new(_mediaServers.Connected().Any(), _subtitles.IsConnected);
    }
}
