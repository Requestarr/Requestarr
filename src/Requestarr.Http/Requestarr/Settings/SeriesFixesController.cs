using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Requestarr.Core.Backends;
using Requestarr.Core.SeriesFixes;

namespace Requestarr.Http.Settings
{
    // Settings, Series Fixes: the fixes, and submitting a new one for review (ISeriesFixPage). A connection that can't be
    // reached, or a submission that can't be filed, answers 409 with why. Needs the API key or a signed-in admin, like
    // the rest of the API.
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

        [HttpGet("/api/v1/requestarr/seriesfixes/library/{connectionId:int}")]
        [Produces("application/json")]
        public Task<IActionResult> Library(int connectionId) => Reach(async () => Json(await _page.LibraryAsync(connectionId)));

        [HttpGet("/api/v1/requestarr/seriesfixes/prefill/{connectionId:int}/{externalId:int}")]
        [Produces("application/json")]
        public Task<IActionResult> Prefill(int connectionId, int externalId) => Reach(async () => Json(await _page.PrefillAsync(connectionId, externalId)));

        [HttpPost("/api/v1/requestarr/seriesfixes/preview")]
        public Task<IActionResult> Preview([FromBody] SeriesFixSubmission submission) => Reach(async () =>
        {
            var (issue, problem) = await _page.PreviewAsync(submission);
            return problem == null ? Json(issue) : Conflict(new { message = problem });
        });

        [HttpPost("/api/v1/requestarr/seriesfixes/submit")]
        public Task<IActionResult> Submit([FromBody] SeriesFixSubmission submission) => Reach(async () =>
        {
            var result = await _page.SubmitAsync(submission, await WebAdmin.ActorAsync(HttpContext));
            var answer = new { message = result.Message };
            return result.Success ? Json(answer) : Conflict(answer);
        });

        private async Task<IActionResult> Reach(Func<Task<IActionResult>> action)
        {
            try
            {
                return await action();
            }
            catch (BackendException ex)
            {
                return Conflict(new { message = ex.Message });
            }
        }
    }
}
