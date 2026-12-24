using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using NzbDrone.SignalR;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends.MediaManagers;
using Requestarr.Core.Subtitles;
using Requestarr.Http;
using Requestarr.Http.REST;

namespace Requestarr.Api.V1.Subtitles
{
    // The connected subtitle app (Bazarr) on Servarr's provider handlers, as the media servers are: list, the schema to
    // add one from, add, change, test, delete, and the actions its fields ask for (languages and types).
    [V1ApiController("subtitleapp")]
    public class SubtitleAppController : ProviderControllerBase<SubtitleAppResource, SubtitleAppBulkResource, ISubtitleApp, SubtitleAppDefinition>
    {
        private readonly ISubtitleAppFactory _factory;
        private readonly IAuditService _audit;

        public SubtitleAppController(IBroadcastSignalRMessage signalRBroadcaster,
                                     ISubtitleAppFactory factory,
                                     SubtitleAppResourceMapper resourceMapper,
                                     SubtitleAppBulkResourceMapper bulkResourceMapper,
                                     IAuditService audit)
            : base(signalRBroadcaster, factory, "subtitleapp", resourceMapper, bulkResourceMapper)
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
                _audit.Record(ActingAdmin.Current, "subtitleapp.disconnect", "subtitleapp", id.ToString(), name);
            }

            return result;
        }

        public override object DeleteProviders([FromBody] SubtitleAppBulkResource resource) => throw new BadRequestException("Delete the subtitle app.");

        public override ActionResult<SubtitleAppResource> UpdateProvider([FromBody] SubtitleAppBulkResource providerResource) =>
            throw new BadRequestException("Change the subtitle app.");
    }

    // A subtitle app as the Connections page shows it: its provider fields and whether it's turned on.
    public class SubtitleAppResource : ProviderResource<SubtitleAppResource>
    {
        public bool Enable { get; set; }
    }

    public class SubtitleAppResourceMapper : ProviderResourceMapper<SubtitleAppResource, SubtitleAppDefinition>
    {
        public override SubtitleAppResource ToResource(SubtitleAppDefinition definition)
        {
            var resource = base.ToResource(definition);
            resource.Enable = definition.Enable;

            return resource;
        }

        public override SubtitleAppDefinition ToModel(SubtitleAppResource resource, SubtitleAppDefinition existingDefinition)
        {
            var definition = base.ToModel(resource, existingDefinition);

            if (definition != null)
            {
                definition.Enable = resource.Enable;
            }

            return definition;
        }
    }

    public class SubtitleAppBulkResource : ProviderBulkResource<SubtitleAppBulkResource>
    {
    }

    public class SubtitleAppBulkResourceMapper : ProviderBulkResourceMapper<SubtitleAppBulkResource, SubtitleAppDefinition>
    {
    }
}
