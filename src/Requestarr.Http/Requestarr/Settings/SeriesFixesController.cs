using Microsoft.AspNetCore.Mvc;
using Requestarr.Core.SeriesFixes;

namespace Requestarr.Http.Settings
{
    // Settings, Series Fixes: the fixes (ISeriesFixPage). Submitting a new one is turned off until the shared index of
    // fixes is built, so nothing here reaches its library, prefill, preview or submit. Needs the API key or a signed-in
    // admin, like the rest of the API.
    public class SeriesFixesController : Controller
    {
        private readonly ISeriesFixPage _page;

        public SeriesFixesController(ISeriesFixPage page)
        {
            _page = page;
        }

        [HttpGet("/api/v1/requestarr/seriesfixes")]
        [Produces("application/json")]
        public IActionResult Get() => Json(_page.Get());
    }
}
