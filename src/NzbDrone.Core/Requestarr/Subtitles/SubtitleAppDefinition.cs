using System;
using System.Collections.Generic;
using System.Linq;
using FluentValidation;
using FluentValidation.Results;
using NLog;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.ThingiProvider;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends.MediaManagers;

namespace Requestarr.Core.Subtitles
{
    // The connected subtitle app (a row in SubtitleApps): a Servarr provider, as the media servers are.
    public class SubtitleAppDefinition : ProviderDefinition
    {
        public SubtitleAppDefinition()
        {
            Enable = true;
        }
    }

    public interface ISubtitleAppRepository : IProviderRepository<SubtitleAppDefinition>
    {
    }

    public class SubtitleAppRepository : ProviderRepository<SubtitleAppDefinition>, ISubtitleAppRepository
    {
        public SubtitleAppRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }
    }

    public interface ISubtitleAppFactory : IProviderFactory<ISubtitleApp, SubtitleAppDefinition>
    {
    }

    // The subtitle apps as Servarr providers, as the media servers' factory keeps them: one at a time (every ask goes to
    // it), each add and change written in the change record as the admin who made it; the controller records a delete.
    public class SubtitleAppFactory : ProviderFactory<ISubtitleApp, SubtitleAppDefinition>, ISubtitleAppFactory
    {
        private readonly IAuditService _audit;

        public SubtitleAppFactory(ISubtitleAppRepository repository,
                                  IEnumerable<ISubtitleApp> providers,
                                  IServiceProvider container,
                                  IEventAggregator eventAggregator,
                                  IAuditService audit,
                                  Logger logger)
            : base(repository, providers, container, eventAggregator, logger)
        {
            _audit = audit;
        }

        public override SubtitleAppDefinition Create(SubtitleAppDefinition definition)
        {
            if (All().Any())
            {
                throw new ValidationException(new[] { new ValidationFailure(string.Empty, SubtitleText.AlreadyConnected) });
            }

            var saved = base.Create(definition);
            _audit.Record(ActingAdmin.Current, "subtitleapp.connect", "subtitleapp", saved.Id.ToString(), saved.Name);

            return saved;
        }

        public override void Update(SubtitleAppDefinition definition)
        {
            base.Update(definition);
            _audit.Record(ActingAdmin.Current, "subtitleapp.change", "subtitleapp", definition.Id.ToString(), definition.Name);
        }
    }

    // The subtitle app members can ask now. /subtitles, its welcome line and its help topic are there only while one is
    // connected and turned on.
    public interface ISubtitleConnection
    {
        bool IsConnected { get; }

        // The connected app, or null.
        ISubtitleApp App();
    }

    public class SubtitleConnection : ISubtitleConnection
    {
        private readonly ISubtitleAppFactory _factory;

        public SubtitleConnection(ISubtitleAppFactory factory)
        {
            _factory = factory;
        }

        public bool IsConnected => Definition() != null;

        public ISubtitleApp App() => Definition() is { } definition ? _factory.GetInstance(definition) : null;

        private SubtitleAppDefinition Definition() => _factory.All().FirstOrDefault(d => d.Enable);
    }
}
