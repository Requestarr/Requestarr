using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Qa;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.Welcome
{
    // The channel groups the bot keeps. Requestarr Admin holds the admin channel, which follows the group's admin-only
    // permissions; Requestarr Info holds the welcome, announcements, feed, bug reports and blocked channels, each with its
    // own; Requestarr Users holds every member's private channel. An existing server is moved over with its messages kept.
    [TestFixture]
    public class ChannelGroupsFixture : WelcomeScenario
    {
        private FakeDiscordGuild.FakeChannel Group(string name) => Discord.Channels.Values.Single(c => c.IsCategory && c.Name == name);

        [Test]
        public async Task the_admin_group_holds_the_admin_channel_with_the_group_permissions()
        {
            await AddUser(Alice);
            var group = Group(ChannelLayout.AdminCategoryName);
            var admin = Discord.ChannelNamed(ChannelLayout.AdminChannelName);

            Config.AdminCategoryId.Should().Be(group.Id.ToString());
            Discord.ChannelsIn(group.Id).Should().Equal(admin, AdminFeed, Discord.Channels[AdminUpdatesChannel]);
            OverwriteFor(group, FakeDiscordGuild.Guild).Deny.Should().HaveFlag(ChannelPermissions.ViewChannel, "only the admin role and the bot see it");
            OverwriteFor(group, AdminRole).Allow.Should().HaveFlag(ChannelPermissions.ViewChannel);
            OverwriteFor(group, FakeDiscordGuild.Bot).Allow.Should().HaveFlag(ChannelPermissions.ViewChannel);
            admin.Overwrites.Should().BeEquivalentTo(group.Overwrites, "the channels follow the group");
        }

        [Test]
        public async Task the_groups_and_their_channels_are_in_order()
        {
            await AddUser(Alice);

            LayoutIsRight();
        }

        // The whole layout: a new server and one that updates end with the same.
        private void LayoutIsRight()
        {
            Discord.Groups.Select(g => g.Name).Should().Equal(ChannelLayout.AdminCategoryName, ChannelLayout.InfoCategoryName, ChannelLayout.UsersCategoryName);
            Discord.ChannelsIn(Group(ChannelLayout.InfoCategoryName).Id).Select(c => c.Name).Should().Equal(
                ChannelLayout.WelcomeChannelName, ChannelLayout.AnnouncementsChannelName, ChannelLayout.FeedChannelName, QaText.BugReportsChannelName, ChannelLayout.BlockedChannelName);
            Discord.ChannelsIn(Group(ChannelLayout.AdminCategoryName).Id).Select(c => c.Name).Should().Equal(ChannelLayout.AdminChannelName, ChannelLayout.AdminFeedChannelName, ChannelLayout.AdminUpdatesChannelName);
        }

        [Test]
        public void the_admins_feed_and_updates_are_read_by_admins_only_and_only_the_bot_posts()
        {
            foreach (var channel in new[] { AdminFeed, Discord.Channels[AdminUpdatesChannel] })
            {
                OverwriteFor(channel, FakeDiscordGuild.Guild).Deny.Should().HaveFlag(ChannelPermissions.ViewChannel);
                OverwriteFor(channel, AdminRole).Allow.Should().HaveFlag(ChannelPermissions.ViewChannel);
                OverwriteFor(channel, AdminRole).Deny.Should().HaveFlag(ChannelPermissions.SendMessages);
                OverwriteFor(channel, FakeDiscordGuild.Bot).Allow.Should().HaveFlag(ChannelPermissions.SendMessages);
                channel.Overwrites.Select(o => o.TargetId).Should().BeEquivalentTo(new[] { FakeDiscordGuild.Guild, FakeDiscordGuild.Bot, AdminRole });
            }
        }

        [Test]
        public void the_feed_is_read_by_members_and_admins_and_only_the_bot_posts()
        {
            var members = ulong.Parse(Config.MembersRoleId);

            Feed.Name.Should().Be(ChannelLayout.FeedChannelName);
            Feed.Topic.Should().Be(DiscordText.FeedChannelTopic);
            OverwriteFor(Feed, FakeDiscordGuild.Guild).Deny.Should().HaveFlag(ChannelPermissions.ViewChannel, "someone who isn't a member doesn't see it");
            OverwriteFor(Feed, BlockedRole).Should().BeNull("nor does someone blocked");
            OverwriteFor(Feed, members).Allow.Should().Be(ChannelPermissions.ViewChannel | ChannelPermissions.ReadMessageHistory);
            OverwriteFor(Feed, members).Deny.Should().HaveFlag(ChannelPermissions.SendMessages);
            OverwriteFor(Feed, AdminRole).Allow.Should().HaveFlag(ChannelPermissions.ViewChannel);
            OverwriteFor(Feed, FakeDiscordGuild.Bot).Allow.Should().HaveFlag(ChannelPermissions.SendMessages);
        }

        [Test]
        public async Task the_users_group_holds_only_private_channels()
        {
            await AddUser(Alice);
            var group = Group(ChannelLayout.UsersCategoryName);

            Discord.ChannelsIn(group.Id).Should().Equal(ChannelFor(Alice));
            Config.RequestCategoryIds.Should().Equal(group.Id.ToString());
            OverwriteFor(group, FakeDiscordGuild.Guild).Deny.Should().HaveFlag(ChannelPermissions.ViewChannel, "new channels start hidden");
            OverwriteFor(ChannelFor(Alice), Alice).Allow.Should().HaveFlag(ChannelPermissions.SendMessages, "private channels keep their own permissions on top");
        }

        [Test]
        public void the_welcome_channel_is_read_only_for_everyone_and_hidden_from_the_blocked_role()
        {
            var welcome = Discord.ChannelNamed(ChannelLayout.WelcomeChannelName);
            var everyone = OverwriteFor(welcome, FakeDiscordGuild.Guild);

            everyone.Allow.Should().Be(ChannelPermissions.ViewChannel | ChannelPermissions.ReadMessageHistory, "everyone in the server reads it");
            everyone.Deny.Should().Be(ChannelPermissions.SendMessages | ChannelPermissions.Threads, "nobody posts or starts threads");
            OverwriteFor(welcome, AdminRole).Deny.Should().HaveFlag(ChannelPermissions.SendMessages, "only the bot posts");
            OverwriteFor(welcome, FakeDiscordGuild.Bot).Allow.Should().HaveFlag(ChannelPermissions.SendMessages);
            OverwriteFor(welcome, BlockedRole).Deny.Should().Be(ChannelPermissions.ViewChannel);
            welcome.Topic.Should().Be(DiscordText.WelcomeChannelTopic);
        }

        [Test]
        public void the_blocked_channel_is_read_only_and_only_the_blocked_role_sees_it()
        {
            var blocked = Discord.ChannelNamed(ChannelLayout.BlockedChannelName);

            OverwriteFor(blocked, FakeDiscordGuild.Guild).Deny.Should().HaveFlag(ChannelPermissions.ViewChannel);
            OverwriteFor(blocked, BlockedRole).Allow.Should().Be(ChannelPermissions.ViewChannel | ChannelPermissions.ReadMessageHistory);
            OverwriteFor(blocked, BlockedRole).Deny.Should().Be(ChannelPermissions.SendMessages | ChannelPermissions.Threads);
            Discord.Roles[BlockedRole].Should().Be(ChannelLayout.BlockedRoleName);
        }

        [Test]
        public async Task an_existing_server_moves_into_the_groups_with_its_messages_kept()
        {
            await AddUser(Alice);
            var aliceChannel = ChannelOf(Alice);
            var aliceMessages = ChannelFor(Alice).MessageIds.ToList();
            var usersGroup = ulong.Parse(Config.RequestCategoryIds.Single());

            var feed = await OldAdminFeedAsync(null);

            // The layout older versions made: the admin channel, the feed and announcements at the top, the private
            // channels in "Requestarr Requests", and no admin group, welcome or blocked channel.
            foreach (var name in new[] { ChannelLayout.AdminChannelName, ChannelLayout.AnnouncementsChannelName })
            {
                Discord.ChannelNamed(name).CategoryId = null;
            }

            await Discord.SendMessageAsync(AdminChannel, new InteractionReply { Content = "an old approval card" });
            var adminMessages = Discord.Channels[AdminChannel].MessageIds.ToList();
            Discord.Channels[usersGroup].Name = ChannelLayout.OldRequestCategoryName;
            await Discord.DeleteChannelAsync(ulong.Parse(Config.AdminCategoryId));
            await Discord.DeleteChannelAsync(ulong.Parse(Config.WelcomeChannelId));
            await Discord.DeleteChannelAsync(ulong.Parse(Config.BlockedChannelId));
            await Discord.DeleteChannelAsync(ulong.Parse(Config.InfoCategoryId));
            var config = Config;
            config.AdminCategoryId = config.WelcomeChannelId = config.BlockedChannelId = config.BlockedRoleId = null;
            Mocker.Resolve<IDiscordGuildConfigRepository>().Upsert(config);

            await Mocker.Resolve<IGuildSetupService>().EnsureAsync();

            Discord.Channels[usersGroup].Name.Should().Be(ChannelLayout.UsersCategoryName, "the request group becomes the users group in place");
            Discord.Channels.Values.Should().NotContain(c => c.IsCategory && c.Name.StartsWith(ChannelLayout.OldRequestCategoryName));
            ChannelOf(Alice).Should().Be(aliceChannel);
            ChannelFor(Alice).MessageIds.Should().Equal(aliceMessages, "nothing moved, nothing lost");
            LayoutIsRight();
            Discord.Channels.Should().NotContainKey(feed);

            var adminGroup = Group(ChannelLayout.AdminCategoryName).Id;
            AdminChannel.Should().Be(Discord.ChannelNamed(ChannelLayout.AdminChannelName).Id, "the same admin channel");
            Discord.Channels[AdminChannel].CategoryId.Should().Be(adminGroup);
            Discord.Channels[AdminChannel].MessageIds.Should().Equal(adminMessages);
        }

        [Test]
        public async Task a_server_with_the_two_groups_moves_to_three_with_its_channels_and_messages_kept()
        {
            await AddUser(Alice);
            var usersGroup = Group(ChannelLayout.UsersCategoryName).Id;
            var moved = new[] { Config.WelcomeChannelId, Config.AnnouncementsChannelId, Config.BugReportsChannelId, Config.BlockedChannelId }.Select(ulong.Parse).ToList();
            await Discord.SendMessageAsync(moved[1], new InteractionReply { Content = "an old announcement" });
            Discord.Channels[moved[1]].Name = "news";
            var messages = moved.ToDictionary(c => c, c => Discord.Channels[c].MessageIds.ToList());
            var permissions = moved.ToDictionary(c => c, c => Discord.Channels[c].Overwrites.ToList());
            var oldFeed = await OldAdminFeedAsync(Group(ChannelLayout.AdminCategoryName).Id);

            foreach (var channel in moved)
            {
                Discord.Channels[channel].CategoryId = usersGroup;
            }

            await Discord.DeleteChannelAsync(ulong.Parse(Config.InfoCategoryId));

            await Mocker.Resolve<IGuildSetupService>().EnsureAsync();

            var info = Group(ChannelLayout.InfoCategoryName).Id;
            Discord.ChannelsIn(info).Select(c => c.Id).Should().Equal(moved[0], moved[1], FeedChannel, moved[2], moved[3]);
            Discord.Channels[moved[1]].Name.Should().Be("news", "a name the admin gave is kept");

            foreach (var channel in moved)
            {
                Discord.Channels[channel].MessageIds.Should().Equal(messages[channel]);
                Discord.Channels[channel].Overwrites.Should().BeEquivalentTo(permissions[channel]);
            }

            Discord.Channels.Should().NotContainKey(oldFeed);
            Feed.Messages.Should().BeEmpty("the old feed's messages name who asked");
            Discord.ChannelsIn(usersGroup).Should().Equal(ChannelFor(Alice));
        }

        [Test]
        public async Task the_old_admin_feed_is_never_opened_to_members_even_when_discord_wont_delete_it()
        {
            var oldFeed = await OldAdminFeedAsync(Group(ChannelLayout.AdminCategoryName).Id);
            Discord.UndeletableChannel = oldFeed;

            await Mocker.Resolve<IGuildSetupService>().EnsureAsync();

            FeedChannel.Should().NotBe(oldFeed);
            OverwriteFor(Discord.Channels[oldFeed], ulong.Parse(Config.MembersRoleId)).Should().BeNull();
            ExceptionVerification.ExpectedWarns(1);

            Discord.UndeletableChannel = null;
            await Mocker.Resolve<IGuildSetupService>().EnsureAsync();

            Discord.Channels.Should().NotContainKey(oldFeed, "the next start tries again");
        }

        [Test]
        public async Task set_up_again_without_its_database_it_finds_the_members_feed_and_not_the_admins()
        {
            var feed = FeedChannel;
            var oldFeed = await Discord.CreateTextChannelAsync(ChannelLayout.FeedChannelName, Group(ChannelLayout.AdminCategoryName).Id, null, Group(ChannelLayout.AdminCategoryName).Overwrites);
            Mocker.Resolve<IDiscordGuildConfigRepository>().Delete(Config.Id);

            await Mocker.Resolve<IGuildSetupService>().EnsureAsync();

            FeedChannel.Should().Be(feed);
            Discord.Channels.Should().NotContainKey(oldFeed);
        }

        [Test]
        public async Task an_order_the_admin_chose_is_kept()
        {
            var info = Group(ChannelLayout.InfoCategoryName).Id;
            var chosen = Discord.ChannelsIn(info).Select(c => c.Id).Reverse().ToList();
            await Discord.OrderChannelsAsync(chosen);

            await Mocker.Resolve<IGuildSetupService>().EnsureAsync();

            Discord.ChannelsIn(info).Select(c => c.Id).Should().Equal(chosen);
        }

        [Test]
        public async Task a_refused_order_is_tried_again_on_the_next_start()
        {
            await Discord.DeleteChannelAsync(ulong.Parse(Config.InfoCategoryId));
            Discord.CannotOrder = true;
            await Mocker.Resolve<IGuildSetupService>().EnsureAsync();
            ExceptionVerification.ExpectedWarns(1);

            Discord.CannotOrder = false;
            await Mocker.Resolve<IGuildSetupService>().EnsureAsync();

            LayoutIsRight();
        }

        // The admin feed earlier versions kept, as the database knows it.
        private async Task<ulong> OldAdminFeedAsync(ulong? group)
        {
            var feed = await Discord.CreateTextChannelAsync(ChannelLayout.FeedChannelName, group, "Requestarr activity", ChannelLayout.Group(FakeDiscordGuild.Guild, FakeDiscordGuild.Bot, AdminRole));
            await Discord.SendMessageAsync(feed, new InteractionReply { Content = "alice asked for Dune" });
            await Discord.DeleteChannelAsync(FeedChannel);
            var config = Config;
            config.FeedChannelId = feed.ToString();
            config.MemberFeedChannelId = null;
            Mocker.Resolve<IDiscordGuildConfigRepository>().Upsert(config);
            return feed;
        }

        [Test]
        public async Task deleted_groups_come_back_and_their_channels_return()
        {
            await AddUser(Alice);
            await Discord.DeleteChannelAsync(ulong.Parse(Config.AdminCategoryId));
            await Discord.DeleteChannelAsync(ulong.Parse(Config.RequestCategoryIds.Single()));

            foreach (var channel in Discord.Channels.Values.Where(c => !c.IsCategory))
            {
                channel.CategoryId = null;
            }

            await Mocker.Resolve<IGuildSetupService>().EnsureAsync();

            var users = Group(ChannelLayout.UsersCategoryName).Id;
            ChannelFor(Alice).CategoryId.Should().Be(users);
            Discord.ChannelNamed(ChannelLayout.WelcomeChannelName).CategoryId.Should().Be(Group(ChannelLayout.InfoCategoryName).Id);
            Discord.Channels[AdminChannel].CategoryId.Should().Be(Group(ChannelLayout.AdminCategoryName).Id);
        }

        [Test]
        public async Task a_leftover_empty_request_group_is_removed()
        {
            var old = await Discord.CreateCategoryAsync(ChannelLayout.OldRequestCategoryName, ChannelLayout.Group(FakeDiscordGuild.Guild, FakeDiscordGuild.Bot, AdminRole));

            await Mocker.Resolve<IGuildSetupService>().EnsureAsync();

            Discord.Channels.Should().NotContainKey(old);
        }

        [Test]
        public async Task a_full_users_group_spills_into_the_next()
        {
            var first = ulong.Parse(Config.RequestCategoryIds.Single());

            for (var i = 0; i < DiscordLimits.ChannelsPerCategory; i++)
            {
                await Discord.CreateTextChannelAsync($"filler-{i}", first, null, System.Array.Empty<PermissionOverwrite>());
            }

            await AddUser(Alice);

            Discord.Channels[ChannelFor(Alice).CategoryId.Value].Name.Should().StartWith(ChannelLayout.NamedCategoryPrefix);
            Discord.Channels[ChannelFor(Alice).CategoryId.Value].Overwrites.Should().BeEquivalentTo(Discord.Channels[first].Overwrites, "the same group permissions");
        }
    }
}
