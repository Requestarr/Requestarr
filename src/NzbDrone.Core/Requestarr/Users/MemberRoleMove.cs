using System;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Announcements;
using Requestarr.Core.Audit;
using Requestarr.Core.Discord.Gateway;

namespace Requestarr.Core.Users
{
    public record MemberRoleMoveResult(int Moved, int Failed);

    public interface IMemberRoleMove
    {
        Task<MemberRoleMoveResult> MoveAsync();
    }

    // Members onboarded before their channel named them directly each had a Discord role of their own, and Discord allows
    // only 250 roles. Each time the bot is ready, every member still holding one is named on their channel instead, then
    // the role goes: the channel first, so they never lose it. One whose move fails keeps their role, and the next start
    // tries again; one already moved isn't touched.
    public class MemberRoleMove : IMemberRoleMove, IHandleAsync<DiscordReadyEvent>
    {
        public const string MoveAction = "discord.member-roles.move";

        private readonly IRequestarrUserRepository _users;
        private readonly IUserIdentityRepository _identities;
        private readonly IUserManagementService _members;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IAuditService _audit;
        private readonly Logger _logger;

        public MemberRoleMove(IRequestarrUserRepository users, IUserIdentityRepository identities, IUserManagementService members, IDiscordGuildGateway gateway, IAuditService audit, Logger logger)
        {
            _users = users;
            _identities = identities;
            _members = members;
            _gateway = gateway;
            _audit = audit;
            _logger = logger;
        }

        public void HandleAsync(DiscordReadyEvent message) => MoveAsync().GetAwaiter().GetResult();

        public async Task<MemberRoleMoveResult> MoveAsync()
        {
            var holding = _users.All().Where(u => u.DiscordRoleId != null).Select(u => u.Id).ToList();

            if (holding.Count == 0)
            {
                return new MemberRoleMoveResult(0, 0);
            }

            var moved = 0;

            for (var i = 0; i < holding.Count; i++)
            {
                if (await MoveOneAsync(holding[i]))
                {
                    moved++;
                }

                _logger.Info("Naming members on their channels instead of roles of their own: {0} of {1} done", i + 1, holding.Count);
            }

            var failed = holding.Count - moved;

            // A start that moved nobody (only members it can't move yet) adds nothing to the audit log; its warnings say why.
            if (moved > 0)
            {
                _audit.Record(Actor.System, MoveAction, "discord", null, $"{moved} members named on their channels and their own roles deleted; {failed} kept their role until the next start");
            }

            return new MemberRoleMoveResult(moved, failed);
        }

        // Read again first: the move can take minutes on a big server, and an admin may suspend or remove the member meanwhile.
        private async Task<bool> MoveOneAsync(int userId)
        {
            var user = _users.Find(userId);

            if (user?.DiscordRoleId == null)
            {
                return true;
            }

            var discordId = _identities.GetForUser(user.Id).FirstOrDefault(i => i.Provider == UserIdentity.DiscordProvider)?.ExternalId;

            if (!ulong.TryParse(discordId, out _))
            {
                _logger.Warn("Member {0} has no Discord account on record, so their own role stays", user.Id);
                return false;
            }

            try
            {
                // A removed member's channel is the admins' alone: only their role goes.
                if (user.Status != UserStatus.Removed)
                {
                    await _members.SetChannelAccessAsync(user, locked: user.Status != UserStatus.Active);
                }

                if (ulong.TryParse(user.DiscordRoleId, out var roleId) && await _gateway.RoleExistsAsync(roleId))
                {
                    await _gateway.DeleteRoleAsync(roleId);
                }

                user.DiscordRoleId = null;
                _users.SetFields(user, u => u.DiscordRoleId);

                return true;
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Naming member {0} on their channel failed; their own role stays until the next start", user.Id);
                return false;
            }
        }
    }
}
