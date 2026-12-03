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
            if (All().Any(d => d.Implementation == definition.Implementation))
            {
                throw new ValidationException(new[] { new ValidationFailure(string.Empty, MediaServerText.AlreadyConnected) });
            }

            var saved = base.Create(WithAddress(definition));
            _audit.Record(ActingAdmin.Current, "mediaserver.connect", "mediaserver", saved.Id.ToString(), saved.Name);

            return saved;
        }

        public override void Update(MediaServerDefinition definition)
        {
            base.Update(WithAddress(definition));
            _audit.Record(ActingAdmin.Current, "mediaserver.change", "mediaserver", definition.Id.ToString(), definition.Name);
        }

        // A Plex saved without an address keeps the one Plex gave for its server, so it's reached there from then on.
        private MediaServerDefinition WithAddress(MediaServerDefinition definition)
        {
            if (definition.Settings is PlexSettings { Url: null or "" } settings && GetInstance(definition) is Plex plex)
            {
                settings.Url = plex.AddressOf(settings);
            }

            return definition;
        }
    }
}
