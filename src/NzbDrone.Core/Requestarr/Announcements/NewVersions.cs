using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Messaging;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.MediaServers;

namespace Requestarr.Core.Announcements
{
    // What's out that this server hasn't got, newest first, those with nothing to tell left out; none when it runs the newest.
    public record NewVersions(DateTime Published, IReadOnlyList<ChangelogVersion> Versions)
    {
        public static readonly NewVersions None = new(DateTime.MinValue, Array.Empty<ChangelogVersion>());

        public bool Any => Versions.Count > 0;
    }

    // Published once a look has been answered.
    public class NewVersionsReadEvent : IEvent
    {
    }

    public interface INewVersionService
    {
        // Null until a look has been answered. None while it's switched off, and on a server that doesn't look.
        NewVersions Out();

        // Reads what's published. When that can't be done, what was known stays, and the next look tries again.
        Task LookAsync();
    }

    public class NewVersionService : INewVersionService
    {
        private readonly IReleaseFeed _feed;
        private readonly IConfigService _config;
        private readonly IMediaServerConnections _servers;
        private readonly IEventAggregator _events;
        private readonly Logger _logger;

        private volatile Answer _read;

        public NewVersionService(IReleaseFeed feed, IConfigService config, IMediaServerConnections servers, IEventAggregator events, Logger logger)
        {
            _feed = feed;
            _config = config;
            _servers = servers;
            _events = events;
            _logger = logger;
        }

        // Settable so tests can be an older or newer version.
        public Func<Version> CurrentVersion { get; set; } = () => BuildInfo.Version;

        // An answered look; Published null when nothing is out.
        private record Answer(PublishedChangelog Published);

        public NewVersions Out()
        {
            if (!_config.TellNewVersions)
            {
                return NewVersions.None;
            }

            if (_read is not { } answer)
            {
                return null;
            }

            if (answer.Published is not { } published)
            {
                return NewVersions.None;
            }

            var current = Changelog.Release(CurrentVersion());
            var versions = published.Changes.For(_servers.ToLinkOn()?.ToString()).Versions(new HashSet<string>()).Where(v => v.Version > current && v.HasNews).ToList();

            return new NewVersions(published.Published, versions);
        }

        public async Task LookAsync()
        {
            if (!_config.TellNewVersions)
            {
                return;
            }

            try
            {
                _read = new Answer(await _feed.ReadAsync());
            }
            catch (Exception ex)
            {
                // Whatever kept it from being read (no internet access, an answer that isn't one), it's no fault of this server's.
                _logger.Debug(ex, "What's published can't be read now");
                return;
            }

            _events.PublishEvent(new NewVersionsReadEvent());
        }
    }
}
