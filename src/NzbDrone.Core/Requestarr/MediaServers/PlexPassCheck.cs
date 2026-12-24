using System.Linq;
using NzbDrone.Core.HealthCheck;
using NzbDrone.Core.Localization;

namespace Requestarr.Core.MediaServers
{
    // Editions needs Plex Pass, which can lapse or be bought after the server was connected: asked again with the health
    // checks. Without it cards offer no versions, and the web app's health warnings say why.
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
            foreach (var server in _factory.All().Where(d => d.Enable && d.Settings is PlexSettings { Editions: true }))
            {
                var plex = _factory.GetInstance(server);

                if (plex.CheckEditions())
                {
                    _repository.SetFields(server, s => s.Settings);
                }

                if (!plex.ShowsEditions)
                {
                    return new HealthCheck(GetType(), HealthCheckResult.Warning, HealthCheckReason.PlexPassMissing, MediaServerText.NoPlexPass(server.Name), "#6-connect-plex-optional");
                }
            }

            return new HealthCheck(GetType());
        }
    }
}
