using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Http.Dev
{
    public record DevRequestBody(string DiscordId, ContentType ContentType, int ExternalId);

    // The local test stacks' own setup (docker/test-member.py, docs/development.md#dev-stack): a member's request made for
    // them. Not found anywhere but a local test stack. Needs the API key or a signed-in admin, like the rest of the API.
    // Answers { message, requestId }: 200 when the request was made, 409 when the request service refused it.
    public class DevStackController : Controller
    {
        private readonly IDevFastVotes _stack;
        private readonly IDevStackRequests _requests;

        public DevStackController(IDevFastVotes stack, IDevStackRequests requests)
        {
            _stack = stack;
            _requests = requests;
        }

        [HttpPost("/api/v1/dev/requests")]
        public async Task<IActionResult> RequestForMember([FromBody] DevRequestBody body)
        {
            if (!_stack.DevStack)
            {
                return NotFound();
            }

            if (body == null || !ulong.TryParse(body.DiscordId, out var discordId))
            {
                return BadRequest(new { message = "Name the member by their Discord ID." });
            }

            if (await _requests.RequestAsync(discordId, body.ContentType, body.ExternalId) is not { } result)
            {
                return NotFound();
            }

            var answer = new { message = result.Message, requestId = result.Request?.Id };

            return result.Success ? Json(answer) : Conflict(answer);
        }
    }
}
