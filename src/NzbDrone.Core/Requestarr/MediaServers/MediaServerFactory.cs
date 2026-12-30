using System;
using System.Collections.Generic;
using System.Linq;
using FluentValidation;
using FluentValidation.Results;
using NLog;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.ThingiProvider;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends.MediaManagers;

namespace Requestarr.Core.MediaServers
{
    public interface IMediaServerFactory : IProviderFactory<IMediaServer, MediaServerDefinition>
    {
    }

    public static class MediaServerFactoryExtensions
    {
        // The one of this kind that's connected and on, or null.
        public static IMediaServer Connected(this IMediaServerFactory servers, MediaServerProvider provider) =>
            servers.All()
                .Where(d => d.Enable)
                .Select(d => servers.GetInstance(d))
                .FirstOrDefault(s => s.Provider == provider);

        // The one members link their account on, or null.
        public static IMediaServer FirstConnected(this IMediaServerFactory servers) =>
            servers.All().Where(d => d.Enable).Select(d => servers.GetInstance(d)).FirstOrDefault();
    }

    // The connected media servers as Servarr providers, as the media managers' factory keeps them: one of each kind (one
    // Plex), each add and change written in the change record as the admin who made it (ActingAdmin); the controller
    // records a delete.
    public class MediaServerFactory : ProviderFactory<IMediaServer, MediaServerDefinition>, IMediaServerFactory
    {
        private readonly IAuditService _audit;

        public MediaServerFactory(IMediaServerRepository repository,
                                  IEnumerable<IMediaServer> providers,
                                  IServiceProvider container,
                                  IEventAggregator eventAggregator,
                                  IAuditService audit,
                                  Logger logger)
            : base(repository, providers, container, eventAggregator, logger)
        {
            _audit = audit;
        }

        public override MediaServerDefinition Create(MediaServerDefinition definition)
        {
            if (All().FirstOrDefault(d => string.Equals(d.Implementation, definition.Implementation, StringComparison.OrdinalIgnoreCase)) is { } connected)
            {
                throw new ValidationException(new[] { new ValidationFailure(string.Empty, MediaServerText.AlreadyConnected(connected.Implementation)) });
            }

            var saved = base.Create(definition);
            _audit.Record(ActingAdmin.Current, "mediaserver.connect", "mediaserver", saved.Id.ToString(), saved.Name);

            return saved;
        }

        public override void Update(MediaServerDefinition definition)
        {
            base.Update(definition);
            _audit.Record(ActingAdmin.Current, "mediaserver.change", "mediaserver", definition.Id.ToString(), definition.Name);
        }
    }
}
