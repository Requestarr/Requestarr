using System.Linq;
using NzbDrone.Core.HealthCheck;
using NzbDrone.Core.Localization;
using NzbDrone.Core.ThingiProvider.Events;

namespace Requestarr.Core.MediaServers
{
    // Editions needs Plex Pass, which can lapse or be bought after the server was connected: asked again with the health
    // checks. Without it cards offer no versions, and the web app's health warnings say why.
    [CheckOn(typeof(ProviderAddedEvent<IMediaServer>))]
    [CheckOn(typeof(ProviderUpdatedEvent<IMediaServer>))]
    [CheckOn(typeof(ProviderDeletedEvent<IMediaServer>))]
    public class PlexPassCheck : HealthCheckBase
    {
        private readonly IMediaServerFactory _factory;
        private readonly IMediaServerRepository _repository;

        public PlexPassCheck(IMediaServerFactory factory, IMediaServerRepository repository, ILocalizationService localizationService)
            : base(localizationService)
        {
            _factory = factory;
            _repository = repository;
        }

        public override HealthCheck Check()
        {
            // Every server is asked, whatever the first one says.
            var without = _factory.All().Where(d => d.Enable && d.Settings is PlexSettings { Editions: true }).ToList().Where(d => !ShowsEditions(d)).ToList();

            return without.Any()
                ? new HealthCheck(GetType(), HealthCheckResult.Warning, HealthCheckReason.PlexPassMissing, string.Join(" ", without.Select(s => MediaServerText.NoPlexPass(s.Name))), "#6-connect-plex-optional")
                : new HealthCheck(GetType());
        }

        private bool ShowsEditions(MediaServerDefinition server)
        {
            var plex = _factory.GetInstance(server);

            if (plex.CheckEditions())
            {
                _repository.SetFields(server, s => s.Settings);
            }

            return plex.ShowsEditions;
        }
    }
}
