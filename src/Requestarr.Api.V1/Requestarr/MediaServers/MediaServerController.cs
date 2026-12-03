using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using NzbDrone.SignalR;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends.MediaManagers;
using Requestarr.Core.MediaServers;
using Requestarr.Http;
using Requestarr.Http.REST;

namespace Requestarr.Api.V1.MediaServers
{
    // The connected media servers (Plex) on Servarr's provider handlers, as the media managers are: list, the schema to
    // add one from, add, change, test, delete, and the actions its fields ask for (the sign-in and its servers).
    [V1ApiController("mediaserver")]
    public class MediaServerController : ProviderControllerBase<MediaServerResource, MediaServerBulkResource, IMediaServer, MediaServerDefinition>
    {
        private readonly IMediaServerFactory _factory;
        private readonly IAuditService _audit;

        public MediaServerController(IBroadcastSignalRMessage signalRBroadcaster,
                                     IMediaServerFactory factory,
                                     MediaServerResourceMapper resourceMapper,
                                     MediaServerBulkResourceMapper bulkResourceMapper,
                                     IAuditService audit)
            : base(signalRBroadcaster, factory, "mediaserver", resourceMapper, bulkResourceMapper)
        {
            _factory = factory;
            _audit = audit;
        }

        // The signed-in admin, for the change record an add, change or delete writes.
        [NonAction]
        public override async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            ActingAdmin.Current = await WebAdmin.ActorAsync(HttpContext);
            await base.OnActionExecutionAsync(context, next);
        }

        public override object DeleteProvider(int id)
        {
            var name = _factory.Find(id)?.Name;
            var result = base.DeleteProvider(id);

            if (name != null)
            {
                _audit.Record(ActingAdmin.Current, "mediaserver.disconnect", "mediaserver", id.ToString(), name);
            }

            return result;
        }

        public override object DeleteProviders([FromBody] MediaServerBulkResource resource) => throw new BadRequestException("Delete each media server on its own.");

        public override ActionResult<MediaServerResource> UpdateProvider([FromBody] MediaServerBulkResource providerResource) =>
            throw new BadRequestException("Change each media server on its own.");
    }

    // A media server as the Connections page shows it: its provider fields and whether it's turned on.
    public class MediaServerResource : ProviderResource<MediaServerResource>
    {
        public bool Enable { get; set; }
    }

    public class MediaServerResourceMapper : ProviderResourceMapper<MediaServerResource, MediaServerDefinition>
    {
        public override MediaServerResource ToResource(MediaServerDefinition definition)
        {
            var resource = base.ToResource(definition);
            resource.Enable = definition.Enable;

            return resource;
        }

        public override MediaServerDefinition ToModel(MediaServerResource resource, MediaServerDefinition existingDefinition)
        {
            var definition = base.ToModel(resource, existingDefinition);

            if (definition != null)
            {
                definition.Enable = resource.Enable;
            }

            return definition;
        }
    }

    public class MediaServerBulkResource : ProviderBulkResource<MediaServerBulkResource>
    {
    }

    public class MediaServerBulkResourceMapper : ProviderBulkResourceMapper<MediaServerBulkResource, MediaServerDefinition>
    {
    }
}
