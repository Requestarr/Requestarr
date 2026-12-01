using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Audit;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.Users
{
    // Members onboarded with a role of their own move, when the bot is ready, to being named on their channel: the channel
    // first, then the role goes. A failed move keeps the role for the next start; a second run changes nothing.
    [TestFixture]
    public class MemberRoleMoveFixture : DiscordScenario
    {
        private IMemberRoleMove Move => Mocker.Resolve<MemberRoleMove>();

        // As onboarding made members before: a role of their own, which their channel's permission named.
        private async Task<ulong> OnboardedWithOwnRole(ulong member)
        {
            await AddUser(member);
            var user = UserFor(member);
            var role = await Discord.CreateRoleAsync($"requestarr-{user.DisplayName}");
            await Discord.SetChannelOverwritesAsync(ChannelOf(member), ChannelLayout.AdminOnly(Discord.GuildId, Discord.BotUserId, null)
                .Append(new PermissionOverwrite(role, OverwriteTarget.Role, ChannelPermissions.ViewChannel | ChannelPermissions.SendMessages, ChannelPermissions.None)).ToList());
            user.DiscordRoleId = role.ToString();
            Mocker.Resolve<IRequestarrUserRepository>().Update(user);

            return role;
        }

        [Test]
        public async Task a_member_with_a_role_of_their_own_is_named_on_their_channel_and_the_role_goes()
        {
            var role = await OnboardedWithOwnRole(Alice);

            var result = await Move.MoveAsync();

            result.Should().Be(new MemberRoleMoveResult(1, 0));
            Discord.Roles.Should().NotContainKey(role);
            UserFor(Alice).DiscordRoleId.Should().BeNull();
            ChannelFor(Alice).Overwrites.Should().ContainSingle(o => o.TargetType == OverwriteTarget.Member && o.TargetId == Alice)
                .Which.Allow.Should().HaveFlag(ChannelPermissions.SendMessages);
            ChannelFor(Alice).Overwrites.Should().NotContain(o => o.TargetId == role);
            Mocker.Resolve<IAuditRepository>().ForAction(MemberRoleMove.MoveAction).Single().Detail.Should().StartWith("1 members named on their channels");
        }

        [Test]
        public async Task a_suspended_member_is_named_read_only_and_a_removed_ones_channel_stays_the_admins()
        {
            await OnboardedWithOwnRole(Alice);
            await OnboardedWithOwnRole(Bob);
            var alice = UserFor(Alice);
            alice.Status = UserStatus.Suspended;
            var bob = UserFor(Bob);
            bob.Status = UserStatus.Removed;
            Mocker.Resolve<IRequestarrUserRepository>().Update(alice);
            Mocker.Resolve<IRequestarrUserRepository>().Update(bob);
            var bobsBefore = ChannelFor(Bob).Overwrites.ToList();

            await Move.MoveAsync();

            ChannelFor(Alice).Overwrites.Single(o => o.TargetId == Alice).Deny.Should().HaveFlag(ChannelPermissions.SendMessages);
            ChannelFor(Bob).Overwrites.Should().Equal(bobsBefore);
            UserFor(Bob).DiscordRoleId.Should().BeNull();
        }

        [Test]
        public async Task a_move_that_fails_keeps_the_role_until_the_next_start()
        {
            var role = await OnboardedWithOwnRole(Alice);
            Discord.FailNextOverwrite = true;

            (await Move.MoveAsync()).Should().Be(new MemberRoleMoveResult(0, 1));
            Discord.Roles.Should().ContainKey(role);
            UserFor(Alice).DiscordRoleId.Should().Be(role.ToString());

            (await Move.MoveAsync()).Should().Be(new MemberRoleMoveResult(1, 0));
            Discord.Roles.Should().NotContainKey(role);
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public async Task a_member_suspended_meanwhile_is_moved_as_they_are_now()
        {
            await OnboardedWithOwnRole(Alice);
            var renamed = UserFor(Alice);
            renamed.Status = UserStatus.Suspended;
            renamed.DisplayName = "Alice Now";
            Mocker.Resolve<IRequestarrUserRepository>().Update(renamed);

            await Move.MoveAsync();

            UserFor(Alice).Status.Should().Be(UserStatus.Suspended);
            UserFor(Alice).DisplayName.Should().Be("Alice Now");
            ChannelFor(Alice).Overwrites.Single(o => o.TargetId == Alice).Deny.Should().HaveFlag(ChannelPermissions.SendMessages);
        }

        [Test]
        public async Task locking_a_member_discord_wont_name_leaves_their_channel_to_the_admins()
        {
            await AddUser(Alice);
            Discord.FailNextOverwrite = true;

            var locked = await Mocker.Resolve<IUserManagementService>().SetChannelAccessAsync(UserFor(Alice), locked: true);

            locked.Should().BeTrue();
            ChannelFor(Alice).Overwrites.Should().NotContain(o => o.TargetId == Alice);
            ChannelFor(Alice).Overwrites.Should().Contain(o => o.TargetId == AdminRole);
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public async Task a_second_run_changes_nothing()
        {
            await OnboardedWithOwnRole(Alice);
            await Move.MoveAsync();
            var overwrites = ChannelFor(Alice).Overwrites.ToList();

            (await Move.MoveAsync()).Should().Be(new MemberRoleMoveResult(0, 0));
            ChannelFor(Alice).Overwrites.Should().Equal(overwrites);
            Mocker.Resolve<IAuditRepository>().ForAction(MemberRoleMove.MoveAction).Should().ContainSingle("nothing to move writes nothing");
        }
    }
}
