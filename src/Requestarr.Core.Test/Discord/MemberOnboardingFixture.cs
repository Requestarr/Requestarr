using System;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Imports;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.Discord
{
    // Onboarding members from the member card: add (role, private channel, default access), remove, suspend and
    // unsuspend, access per content type, request limits, and what the card shows about them.
    [TestFixture]
    public class MemberOnboardingFixture : DiscordScenario
    {
        [Test]
        public async Task add_should_create_user_identity_and_private_channel()
        {
            var run = await AddUser(Alice);

            run.Outcome.Should().Be(DispatchOutcome.Handled);
            run.Responder.Responses[0].Kind.Should().Be(ResponseKind.Deferred);
            run.LastReply.Content.Should().StartWith("Added alice.");

            var user = UserFor(Alice);
            user.Status.Should().Be(UserStatus.Active);
            user.DiscordRoleId.Should().BeNull("members have no role of their own: their channel names them");
            Discord.Roles.Values.Should().NotContain("requestarr-alice");

            var channel = ChannelFor(Alice);
            channel.Name.Should().Be("requests-alice");
            channel.CategoryId.Should().Be(ulong.Parse(Config.RequestCategoryIds.Single()));
        }

        [Test]
        public async Task user_channel_should_be_visible_only_to_the_member_admin_role_and_bot()
        {
            await AddUser(Alice);
            var channel = ChannelFor(Alice);

            OverwriteFor(channel, FakeDiscordGuild.Guild).Deny.Should().HaveFlag(ChannelPermissions.ViewChannel);
            OverwriteFor(channel, Alice).TargetType.Should().Be(OverwriteTarget.Member);
            OverwriteFor(channel, Alice).Allow.Should().HaveFlag(ChannelPermissions.ViewChannel | ChannelPermissions.SendMessages);
            OverwriteFor(channel, AdminRole).Allow.Should().HaveFlag(ChannelPermissions.ViewChannel);
            OverwriteFor(channel, FakeDiscordGuild.Bot).Allow.Should().HaveFlag(ChannelPermissions.ViewChannel | ChannelPermissions.SendMessages);
            channel.Overwrites.Should().HaveCount(4);
        }

        [Test]
        public async Task add_should_record_access_per_content_type_with_defaults()
        {
            await AddUser(Alice, movie: "auto");

            var access = Mocker.Resolve<IUserMediaAccessRepository>().GetForUser(UserFor(Alice).Id).ToDictionary(a => a.ContentType, a => a.State);

            access[ContentType.Movie].Should().Be(AccessState.AutoApprove);
            access[ContentType.Tv].Should().Be(AccessState.NeedsApproval);
            access[ContentType.Music].Should().Be(AccessState.Off);
            access[ContentType.Comic].Should().Be(AccessState.Off);
            access[ContentType.Book].Should().Be(AccessState.Off);
        }

        [Test]
        public async Task add_should_give_each_type_the_default_access_of_its_default_instance_and_off_without_one()
        {
            var backends = Mocker.Resolve<IBackendRepository>();
            var radarr = backends.FindByName("Radarr");
            radarr.Config.DefaultAccess = AccessState.AutoApprove;
            backends.Update(radarr);
            var sonarr = backends.FindByName("Sonarr");
            sonarr.Enable = false;
            backends.Update(sonarr);

            await AddUser(Alice);

            var access = Mocker.Resolve<IUserMediaAccessRepository>().GetForUser(UserFor(Alice).Id).ToDictionary(a => a.ContentType, a => a.State);
            access[ContentType.Movie].Should().Be(AccessState.AutoApprove, "Radarr is the default instance for movies");
            access[ContentType.Tv].Should().Be(AccessState.Off, "no instance for TV is turned on");
        }

        [Test]
        public async Task adding_someone_back_gives_the_default_access_of_the_types_everything_instance()
        {
            var backends = Mocker.Resolve<IBackendRepository>();
            var radarr = backends.FindByName("Radarr");
            radarr.Config.DefaultAccess = AccessState.AutoApprove;
            backends.Update(radarr);
            await AddUser(Alice);
            Users.SetAccess(Alice, ContentType.Movie, AccessState.Off, Requestarr.Core.Audit.Actor.Web("owner"));
            await Users.RemoveAsync(Alice, Requestarr.Core.Audit.Actor.Web("owner"));

            await AddUser(Alice);

            Mocker.Resolve<IUserMediaAccessRepository>().GetForUser(UserFor(Alice).Id).Single(a => a.ContentType == ContentType.Movie).State
                .Should().Be(AccessState.AutoApprove, "Radarr is for Everything, so its default access is the type's");
        }

        [Test]
        public async Task add_should_post_welcome_in_new_channel()
        {
            await AddUser(Alice, music: "approval");

            // The welcome first, telling the member, then the panel; neither lists music before Lidarr exists.
            ChannelFor(Alice).Messages.Should().HaveCount(2);
            var welcome = ChannelFor(Alice).Messages[0];
            welcome.Quiet.Should().BeFalse();
            welcome.Content.Should().StartWith($"Welcome, <@{Alice}>!").And.Contain("ask for a movie or show").And.NotContain("music");
            ChannelFor(Alice).MessageIds[0].ToString().Should().Be(UserFor(Alice).WelcomeMessageId);
            PanelIn(ChannelFor(Alice)).Content.Should().Contain("Movies (needs approval)").And.NotContain("Music").And.NotContain("Comics");
        }

        [Test]
        public async Task add_should_refuse_existing_user()
        {
            await AddUser(Alice);

            var run = await AddUser(Alice);

            run.LastReply.Content.Should().Be(DiscordText.AlreadyUser("alice", UserStatus.Active));
            Discord.Channels.Values.Count(c => c.Name == "requests-alice").Should().Be(1);
        }

        [Test]
        public async Task add_should_refuse_bots_and_non_members()
        {
            (await AddUser(FakeDiscordGuild.Bot)).LastReply.Content.Should().Be(DiscordText.CannotAddBot);
            (await AddUser(123456789)).LastReply.Content.Should().Be(DiscordText.MemberNotFound);
        }

        [Test]
        public async Task add_failure_should_roll_back_discord_changes()
        {
            Discord.FailNextChannelCreate = true;
            var rolesBefore = Discord.Roles.Count;

            var run = await AddUser(Alice);

            run.LastReply.Content.Should().Be(DiscordText.AddFailed);
            Discord.Roles.Count.Should().Be(rolesBefore);
            UserFor(Alice).Should().BeNull();
            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public async Task remove_should_archive_channel_and_keep_history()
        {
            await AddUser(Alice);
            var channelId = ChannelOf(Alice);

            var run = await Harness.SendAsync(AdminCommand("user remove", Alice));

            run.LastReply.Content.Should().Be(DiscordText.UserRemovedDone("alice"));
            Discord.Channels[channelId].Name.Should().Be("archived-requests-alice");
            Discord.Channels[channelId].Overwrites.Should().NotContain(o => o.TargetId == Alice);
            OverwriteFor(Discord.Channels[channelId], FakeDiscordGuild.Guild).Deny.Should().HaveFlag(ChannelPermissions.ViewChannel);

            var user = UserFor(Alice);
            user.Status.Should().Be(UserStatus.Removed);
            user.PrivateChannelId.Should().Be(channelId.ToString());
        }

        [Test]
        public async Task removed_user_can_be_added_again()
        {
            await AddUser(Alice);
            var id = UserFor(Alice).Id;
            await Harness.SendAsync(AdminCommand("user remove", Alice));

            var run = await AddUser(Alice);

            run.LastReply.Content.Should().StartWith("Added alice.");
            UserFor(Alice).Id.Should().Be(id);
            UserFor(Alice).Status.Should().Be(UserStatus.Active);
        }

        [Test]
        public async Task suspend_should_lock_channel_and_unsuspend_should_restore_it()
        {
            await AddUser(Alice);

            (await Harness.SendAsync(AdminCommand("user suspend", Alice))).LastReply.Content.Should().Be(DiscordText.UserSuspendedDone("alice"));
            UserFor(Alice).Status.Should().Be(UserStatus.Suspended);
            var locked = OverwriteFor(ChannelFor(Alice), Alice);
            locked.Deny.Should().HaveFlag(ChannelPermissions.SendMessages);
            locked.Allow.Should().HaveFlag(ChannelPermissions.ViewChannel);
            ChannelFor(Alice).Messages.Last().Content.Should().Be(DiscordText.ChannelLockedNotice);

            (await Harness.SendAsync(AdminCommand("user unsuspend", Alice))).LastReply.Content.Should().Be(DiscordText.UserUnsuspendedDone("alice"));
            UserFor(Alice).Status.Should().Be(UserStatus.Active);
            OverwriteFor(ChannelFor(Alice), Alice).Allow.Should().HaveFlag(ChannelPermissions.SendMessages);
            OverwriteFor(ChannelFor(Alice), Alice).Deny.Should().Be(ChannelPermissions.None);
        }

        [Test]
        public async Task suspend_and_unsuspend_should_reject_wrong_state()
        {
            await AddUser(Alice);

            (await Harness.SendAsync(AdminCommand("user unsuspend", Alice))).LastReply.Content.Should().Be(DiscordText.NotSuspended("alice"));
            await Harness.SendAsync(AdminCommand("user suspend", Alice));
            (await Harness.SendAsync(AdminCommand("user suspend", Alice))).LastReply.Content.Should().Be(DiscordText.AlreadySuspended("alice"));
        }

        [TestCase("movie", "off", ContentType.Movie, AccessState.Off)]
        [TestCase("tv", "auto", ContentType.Tv, AccessState.AutoApprove)]
        [TestCase("music", "approval", ContentType.Music, AccessState.NeedsApproval)]
        public async Task access_should_change_one_content_type(string type, string level, ContentType contentType, AccessState expected)
        {
            await AddUser(Alice);

            var run = await Harness.SendAsync(AdminCommand("user access", Alice).WithOption("type", type).WithOption("level", level));

            Mocker.Resolve<IUserMediaAccessRepository>().GetForUser(UserFor(Alice).Id).Single(a => a.ContentType == contentType).State.Should().Be(expected);

            // No message under the card, except the notice for a type users can't see yet (no Lidarr here).
            var followups = run.Responder.Responses.Where(r => r.Kind == ResponseKind.Followup).Select(r => r.Reply.Content).ToList();
            followups.Should().Equal(contentType == ContentType.Music && expected != AccessState.Off ? new[] { DiscordText.NotConnectedYet("alice", ContentType.Music) } : Array.Empty<string>());
            run.Responder.Replies.First().Content.Should().Contain($"{DiscordText.Label(contentType)}: {DiscordText.Label(expected)}", "the card shows the new level in place");
        }

        [Test]
        public async Task access_should_not_offer_comics_or_books()
        {
            await AddUser(Alice);

            (await Harness.SendAsync(AdminCommand("user access", Alice).WithOption("type", "comic").WithOption("level", "auto"))).LastReply.Content.Should().Be(DiscordText.TypeNotOffered);
            Users.SetAccess(Alice, ContentType.Book, AccessState.AutoApprove, Audit.Actor.System).Message.Should().Be(DiscordText.TypeNotOffered);
        }

        [Test]
        public async Task quota_should_set_and_clear()
        {
            await AddUser(Alice);

            (await Harness.SendAsync(AdminCommand("user quota", Alice).WithOption("type", "movie").WithOption("limit", 5L).WithOption("days", 14L)))
                .LastReply.Content.Should().Be(DiscordText.QuotaChanged("alice", ContentType.Movie, 5, 14));

            var row = Mocker.Resolve<IUserMediaAccessRepository>().GetForUser(UserFor(Alice).Id).Single(a => a.ContentType == ContentType.Movie);
            row.QuotaLimit.Should().Be(5);
            row.QuotaWindow.Should().Be(TimeSpan.FromDays(14));

            await Harness.SendAsync(AdminCommand("user quota", Alice).WithOption("type", "movie").WithOption("limit", 0L));

            row = Mocker.Resolve<IUserMediaAccessRepository>().GetForUser(UserFor(Alice).Id).Single(a => a.ContentType == ContentType.Movie);
            row.QuotaLimit.Should().BeNull();
            row.QuotaWindow.Should().BeNull();

            // No limit, where there's none already: nothing changes, so nothing more is recorded.
            await Harness.SendAsync(AdminCommand("user quota", Alice).WithOption("type", "movie").WithOption("limit", 0L));

            Mocker.Resolve<Audit.IAuditRepository>().All().Count(a => a.Action == "user.quota").Should().Be(2, "one when it was set, one when it was cleared");
        }

        [Test]
        public async Task onboarding_from_discord_leaves_posting_their_history_to_the_servers_setting()
        {
            await AddUser(Alice);

            var id = UserFor(Alice).Id;
            Mocker.GetMock<IEventAggregator>().Verify(e => e.PublishEvent(It.Is<MemberOnboardedEvent>(m => m.UserId == id && m.History == OnboardHistory.AsSet)), Times.Once());
        }

        [Test]
        public async Task info_should_show_status_channel_access_and_media_server()
        {
            await AddUser(Alice, tv: "auto");
            Users.LinkMediaServer(Alice, Requestarr.Core.MediaServers.MediaServerProvider.Plex, "alice_plex", Audit.Actor.System);

            var info = (await Harness.SendAsync(AdminCommand("user info", Alice))).LastReply.Content;

            info.Should().Contain("Status: active").And.Contain($"<#{ChannelOf(Alice)}>").And.Contain("TV: auto-approve").And.Contain("Plex `alice_plex`");
        }

        [Test]
        public async Task actions_on_unknown_or_removed_users_should_explain()
        {
            (await Harness.SendAsync(AdminCommand("user suspend", Bob))).LastReply.Content.Should().Be(DiscordText.NotARequestarrUser);

            await AddUser(Bob);
            await Harness.SendAsync(AdminCommand("user remove", Bob));
            (await Harness.SendAsync(AdminCommand("user suspend", Bob))).LastReply.Content.Should().Be(DiscordText.UserRemoved);
        }
    }
}
