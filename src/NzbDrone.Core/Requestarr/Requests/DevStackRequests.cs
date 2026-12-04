using System.Threading.Tasks;
using Requestarr.Core.Audit;
using Requestarr.Core.Removals;
using Requestarr.Core.Users;

namespace Requestarr.Core.Requests
{
    // Local test stacks only (REQUESTARR_DEV_STACK, which only docker/compose.yaml sets): a member's request, made for them
    // by the stack's own setup (docker/test-member.py), so the dev stack always has the test member's request for a title
    // the owner wants to see there. It goes through the request service as theirs, every season, as their request from
    // Discord would after they picked the title; a member's request otherwise only ever comes from Discord.
    public interface IDevStackRequests
    {
        // Null when this isn't a local test stack.
        Task<RequestResult> RequestAsync(ulong discordUserId, ContentType type, int externalId);
    }

    public class DevStackRequests : IDevStackRequests
    {
        private readonly IDevFastVotes _stack;
        private readonly IUserManagementService _users;
        private readonly IRequestService _requests;

        public DevStackRequests(IDevFastVotes stack, IUserManagementService users, IRequestService requests)
        {
            _stack = stack;
            _users = users;
            _requests = requests;
        }

        public async Task<RequestResult> RequestAsync(ulong discordUserId, ContentType type, int externalId)
        {
            if (!_stack.DevStack)
            {
                return null;
            }

            if (_users.FindByDiscordId(discordUserId) is not { } user)
            {
                return RequestResult.Refused("They aren't a member here.");
            }

            var caller = new RequestCaller(user, false, Actor.Discord(discordUserId, user.DisplayName, user.Id), user.DisplayName);

            return await _requests.RequestAsync(caller, type, externalId, SeasonChoice.Everything);
        }
    }
}
