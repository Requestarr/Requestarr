using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Test.Discord.Harness;

namespace Requestarr.Core.Test.Discord
{
    // Discord's limits: request channels spill into a new category at 50, named from the owner's list, adding stops near
    // the channel limit (members have no roles of their own), and commands, names and messages stay within Discord's sizes.
    [TestFixture]
    public class DiscordLimitsFixture : DiscordScenario
    {
        [Test]
        public async Task request_channels_should_spill_into_a_new_category_at_fifty()
        {
            var first = ulong.Parse(Config.RequestCategoryIds.Single());

            // The first users group already holds the welcome, announcements and blocked channels.
            for (var i = Discord.ChannelsIn(first).Count(); i < 49; i++)
            {
                await Discord.CreateTextChannelAsync($"filler-{i}", first, null, System.Array.Empty<PermissionOverwrite>());
            }

            await AddUser(Alice);
            ChannelFor(Alice).CategoryId.Should().Be(first);
            Discord.ChannelsIn(first).Count().Should().Be(50);

            await AddUser(Bob);
            var second = ChannelFor(Bob).CategoryId.Value;

            second.Should().NotBe(first);
            var name = Discord.Channels[second].Name;
            name.Should().StartWith(ChannelLayout.NamedCategoryPrefix);
            CategoryNames.Groups.SelectMany(g => g.Names).Should().Contain(name.Substring(ChannelLayout.NamedCategoryPrefix.Length));
            Config.RequestCategoryIds.Should().Equal(first.ToString(), second.ToString());
        }

        [Test]
        public async Task later_groups_keep_their_names_and_the_first_keeps_its_own()
        {
            var first = ulong.Parse(Config.RequestCategoryIds.Single());
            var numbered = await Discord.CreateCategoryAsync("Requestarr Users 2", System.Array.Empty<PermissionOverwrite>());
            Config.RequestCategoryIds.Add(numbered.ToString());
            Mocker.Resolve<IDiscordGuildConfigRepository>().Upsert(Config);
            await Discord.RenameChannelAsync(first, "Requestarr Users (renamed by hand)");

            await Mocker.Resolve<IGuildSetupService>().EnsureAsync();

            Discord.Channels[first].Name.Should().Be(ChannelLayout.UsersCategoryName);
            Discord.Channels[numbered].Name.Should().Be("Requestarr Users 2", "a group made before keeps the name it has");
        }

        [Test]
        public async Task add_should_refuse_when_the_server_has_no_room_for_another_channel()
        {
            FillServerLeaving(0);

            var run = await AddUser(Alice);

            run.LastReply.Content.Should().Be(DiscordText.ChannelLimit);
            UserFor(Alice).Should().BeNull();
        }

        [Test]
        public async Task a_removed_member_coming_back_to_their_channel_needs_no_room()
        {
            await AddUser(Alice);
            await Harness.SendAsync(AdminCommand("user remove", Alice));
            FillServerLeaving(0);

            var run = await AddUser(Alice);

            run.LastReply.Content.Should().StartWith("Added alice.");
        }

        [Test]
        public async Task near_the_channel_limit_onboarding_says_how_many_more_fit()
        {
            FillServerLeaving(3);

            var run = await AddUser(Alice);

            run.LastReply.Content.Should().StartWith("Added alice.").And.EndWith($"Channels: {Discord.Channels.Count} / 500");
        }

        [Test]
        public async Task onboarding_names_the_member_on_their_channel_and_gives_them_no_role()
        {
            var rolesBefore = Discord.Roles.Count;

            await AddUser(Alice);

            UserFor(Alice).DiscordRoleId.Should().BeNull();
            Discord.Roles.Count.Should().Be(rolesBefore, "only the shared roles: members have none of their own");
            ChannelFor(Alice).Overwrites.Should().ContainSingle(o => o.TargetType == OverwriteTarget.Member && o.TargetId == Alice)
                .Which.Allow.Should().HaveFlag(Requestarr.Core.Discord.Gateway.ChannelPermissions.ViewChannel);
            ChannelFor(Alice).Overwrites.Where(o => o.TargetType == OverwriteTarget.Role).Select(o => o.TargetId).Should().BeSubsetOf(new[] { FakeDiscordGuild.Guild, AdminRole });
        }

        [Test]
        public void members_that_fit_count_the_groups_new_members_need()
        {
            DiscordLimits.MembersThatFit(0, 10).Should().Be(0);
            DiscordLimits.MembersThatFit(5, 10).Should().Be(5);
            DiscordLimits.MembersThatFit(10, 0).Should().Be(9, "a new group takes one channel itself");
            DiscordLimits.MembersThatFit(51, 0).Should().Be(50);
            DiscordLimits.MembersThatFit(52, 0).Should().Be(50, "a second new group with no room for anyone yet");
            DiscordLimits.MembersThatFit(-3, 10).Should().Be(0);

            // A fresh server: Requestarr's two groups and their shared channels, a couple of Discord's own channels.
            var fresh = DiscordLimits.ChannelsPerServer - DiscordLimits.ChannelHeadroom - 12;
            DiscordLimits.MembersThatFit(fresh, DiscordLimits.ChannelsPerCategory - 3).Should().BeInRange(470, 485);
        }

        [Test]
        public void slash_commands_should_build_within_discord_limits()
        {
            // Discord.Net validates names, descriptions (100), choice counts (25) on Build().
            var commands = DiscordCommandDefinitions.Build(OptionalCommands.All).Cast<SlashCommandProperties>().ToList();

            foreach (var option in commands.SelectMany(c => Flatten(c.Options.IsSpecified ? c.Options.Value : null)))
            {
                (option.Choices?.Count ?? 0).Should().BeLessThanOrEqualTo(DiscordLimits.ChoicesPerMenu);
                option.Description.Length.Should().BeLessThanOrEqualTo(DiscordLimits.OptionLabelLength);
                (option.Choices ?? new()).All(c => c.Name.Length <= DiscordLimits.OptionLabelLength).Should().BeTrue();
            }
        }

        // Channels outside any group, so the server has room for exactly this many more members' channels.
        private void FillServerLeaving(int members)
        {
            var target = DiscordLimits.ChannelsPerServer - DiscordLimits.ChannelHeadroom - members;

            for (var i = Discord.Channels.Count; i < target; i++)
            {
                Discord.CreateTextChannelAsync($"filler-{i}", null, null, System.Array.Empty<PermissionOverwrite>()).GetAwaiter().GetResult();
            }
        }

        private static IEnumerable<ApplicationCommandOptionProperties> Flatten(IEnumerable<ApplicationCommandOptionProperties> options) =>
            (options ?? Enumerable.Empty<ApplicationCommandOptionProperties>()).SelectMany(o => new[] { o }.Concat(Flatten(o.Options)));

        [Test]
        public void names_should_be_sanitised_and_truncated()
        {
            ChannelLayout.UserChannelName("Ünïcødé Ālice!!").Should().Be("requests-ncd-lice");
            ChannelLayout.UserChannelName(new string('x', 300)).Length.Should().BeLessThanOrEqualTo(DiscordLimits.ChannelNameLength);
            ChannelLayout.UserChannelName("___").Should().Be("requests-user");
        }

        [Test]
        public void long_messages_should_be_truncated_to_discord_limit()
        {
            DiscordLimits.Truncate(new string('a', 5000), DiscordLimits.MessageLength).Length.Should().Be(DiscordLimits.MessageLength);
        }
    }
}
