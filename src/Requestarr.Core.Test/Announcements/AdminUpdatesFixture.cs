using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.HealthCheck;
using Requestarr.Core.Announcements;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.Announcements
{
    // The admins' version cards leave the admin channel for the updates channel: each once, in order, and never lost,
    // whenever a start is cut short. What an admin has to act on, a new compose file, is still told in the admin channel.
    [TestFixture]
    public class AdminUpdatesFixture : DiscordScenario
    {
        private const string Text = @"# Changelog

## 0.4.0

### For admins
- **Faster start:** ready sooner.

## 0.3.0

### For admins
- **New compose file:** it has a new setting.

## 0.2.0

### For users
- **Follow:** follow a request from its card.

## 0.1.0

### For admins
- **Requests:** ask for movies and TV.
";

        private const string AlertText = "⚠️ An app can't be reached.";

        private AnnouncementService Service => (AnnouncementService)Mocker.Resolve<IAnnouncementService>();

        private FakeDiscordGuild.FakeChannel Admin => Discord.Channels[AdminChannel];

        private FakeDiscordGuild.FakeChannel Updates => Discord.Channels[AdminUpdatesChannel];

        private List<string> ComposeMessages => Admin.Messages.Where(m => m.Content?.StartsWith(DiscordText.BuildNeedsComposeStart) == true).Select(m => m.Content).ToList();

        private static List<string> Cards(FakeDiscordGuild.FakeChannel channel) =>
            channel.Messages.Select(m => VersionCards.Parse(m.Buttons.Select(b => b.CustomId), VersionAudience.Admins)?.ToString()).Where(v => v != null).ToList();

        private static InteractionReply Card(string version) => new()
        {
            Embeds = new List<InteractionEmbed> { new() { Title = $"Requestarr {version} · as posted then", Description = $"What {version} said" } },
            Buttons = new List<InteractionButton> { new() { CustomId = $"{VersionCardRoutes.ReadChanges}:a:{version}", Label = DiscordText.ReadChangesLabel } }
        };

        // A server from before the updates channel, its cards among the admin channel's other messages.
        private async Task UpdateFrom(params string[] versions)
        {
            Discord.Channels.Remove(AdminUpdatesChannel);

            foreach (var version in versions)
            {
                await Discord.SendMessageAsync(AdminChannel, Card(version));
                await Discord.SendMessageAsync(AdminChannel, new InteractionReply { Content = AlertText });
            }

            Change(c => (c.AdminUpdatesChannelId, c.AdminCardsMoved, c.AnnouncedVersion) = (null, false, string.Join(",", versions)));
            await Mocker.Resolve<IGuildSetupService>().EnsureAsync();
        }

        private void Change(Action<DiscordGuildConfig> change)
        {
            var config = Config;
            change(config);
            Mocker.Resolve<IDiscordGuildConfigRepository>().Upsert(config);
        }

        [SetUp]
        public void ShowBuildNumbers() => Mocker.GetMock<IReleaseEnvironment>().Setup(e => e.Shown(It.IsAny<Version>())).Returns<Version>(BuildInfo.Display);

        private void RunAs(VersionPostMode mode) => Mocker.GetMock<IReleaseEnvironment>().SetupGet(e => e.VersionPosts).Returns(mode);

        private async Task StartOn(string version)
        {
            Service.Changelog = () => ChangelogSource.FromMarkdown(Text);
            Service.CurrentVersion = () => new Version(version + ".7");
            await Service.PostVersionNotesAsync();
        }

        [Test]
        public async Task the_cards_move_as_they_were_posted_in_order_and_silently()
        {
            await UpdateFrom("0.1.0", "0.2.0");

            await StartOn("0.2.0");

            Cards(Updates).Should().Equal("0.1.0", "0.2.0");
            Updates.Messages.Select(m => (m.Embeds[0].Title, m.Embeds[0].Description)).Should().Equal(
                ("Requestarr 0.1.0 · as posted then", "What 0.1.0 said"), ("Requestarr 0.2.0 · as posted then", "What 0.2.0 said"));
            Updates.Messages.Should().OnlyContain(m => m.Quiet && m.Buttons.Single().Label == DiscordText.ReadChangesLabel);
            Cards(Admin).Should().BeEmpty();
            Admin.Messages.Count(m => m.Content == AlertText).Should().Be(2, "only version cards leave");
            Config.AdminCardsMoved.Should().BeTrue();
        }

        [Test]
        public async Task a_new_version_is_posted_after_the_cards_that_moved_and_a_restart_changes_nothing()
        {
            await UpdateFrom("0.1.0", "0.2.0", "0.3.0");

            await StartOn("0.4.0");
            var ids = Updates.MessageIds.ToList();
            await StartOn("0.4.0");

            Cards(Updates).Should().Equal("0.1.0", "0.2.0", "0.3.0", "0.4.0");
            Updates.Messages[^1].Quiet.Should().BeFalse("a new version is told as before");
            Updates.MessageIds.Should().Equal(ids);
        }

        // Cut short after a card's copy was posted and before the card was removed, and before any of the rest.
        [Test]
        public async Task a_start_cut_short_halfway_neither_loses_nor_repeats_a_card()
        {
            await UpdateFrom("0.1.0", "0.2.0", "0.4.0");
            await Discord.SendMessageAsync(AdminUpdatesChannel, Card("0.1.0"));

            await StartOn("0.4.0");

            Cards(Updates).Should().StartWith(new[] { "0.1.0", "0.2.0", "0.4.0" }).And.OnlyHaveUniqueItems();
            Cards(Admin).Should().BeEmpty();
        }

        [Test]
        public async Task a_card_stays_until_its_copy_is_posted_and_nothing_new_is_posted_before_it()
        {
            await UpdateFrom("0.1.0", "0.2.0");
            Discord.FailSends = true;

            await StartOn("0.4.0");

            Cards(Admin).Should().Equal("0.1.0", "0.2.0");
            ExceptionVerification.ExpectedWarns(1);

            Discord.FailSends = false;
            await StartOn("0.4.0");

            Cards(Updates).Should().Equal("0.1.0", "0.2.0", "0.3.0", "0.4.0");
            Cards(Admin).Should().BeEmpty();
        }

        [Test]
        public async Task a_card_discord_would_not_remove_goes_on_the_next_start()
        {
            await UpdateFrom("0.1.0");
            Discord.CannotDelete = true;
            await StartOn("0.1.0");
            Config.AdminCardsMoved.Should().BeFalse();

            Discord.CannotDelete = false;
            await StartOn("0.1.0");

            Cards(Admin).Should().BeEmpty();
            Cards(Updates).Should().Equal("0.1.0");
        }

        [Test]
        public async Task posts_from_before_cards_become_cards_in_the_updates_channel()
        {
            await UpdateFrom();
            await Discord.SendMessageAsync(AdminChannel, new InteractionReply { Content = "📋 **Requestarr 0.1.0: what's new**\n• Old." });
            Change(c => c.AnnouncedVersion = "0.1.0");

            await StartOn("0.2.0");

            Cards(Updates).Should().Equal("0.1.0", "0.2.0");
            Updates.Messages.Should().OnlyContain(m => m.Quiet);
            Admin.Messages.Should().NotContain(m => m.Content != null && m.Content.StartsWith("📋"));
        }

        [Test]
        public async Task a_build_with_a_new_compose_file_is_told_once_in_the_admin_channel_and_its_card_has_the_link_too()
        {
            await UpdateFrom("0.1.0", "0.2.0");

            await StartOn("0.3.0");
            await StartOn("0.3.0");
            await StartOn("0.4.0");

            var link = VersionCards.ComposeFile(new Version(0, 3, 0), isProduction: false);
            ComposeMessages.Should().Equal($"📄 **Requestarr 0.3.0 needs a new compose file:** [get it here]({link}), put your own port, folder and time zone in it, then recreate the container.");
            Updates.Messages.Single(m => m.Embeds[0].Description.Contains(link)).Buttons.Single().CustomId.Should().EndWith(":0.3.0");
        }

        [Test]
        public async Task a_moved_cards_compose_file_is_still_told()
        {
            await UpdateFrom("0.1.0", "0.2.0", "0.3.0");

            await StartOn("0.3.0");

            ComposeMessages.Should().ContainSingle();
        }

        [Test]
        public async Task a_build_without_one_and_a_new_server_are_told_nothing()
        {
            await StartOn("0.4.0");

            ComposeMessages.Should().BeEmpty("a new server has the newest file");
            Cards(Updates).Should().Equal("0.1.0", "0.2.0", "0.3.0", "0.4.0");
            Cards(Admin).Should().BeEmpty();

            await UpdateFrom("0.1.0");
            await StartOn("0.2.0");

            ComposeMessages.Should().BeEmpty();
        }

        // Dev: only the build running. The old build's card goes, the running one's moves.
        [Test]
        public async Task a_test_server_moves_only_what_it_still_shows_and_its_compose_message_goes_with_the_build()
        {
            RunAs(VersionPostMode.CurrentOnly);
            await UpdateFrom("0.2.0", "0.3.0");

            await StartOn("0.3.0");

            Cards(Updates).Should().Equal("0.3.0");
            Cards(Admin).Should().BeEmpty();
            ComposeMessages.Should().ContainSingle();

            await StartOn("0.4.0");

            Cards(Updates).Should().Equal("0.4.0");
            ComposeMessages.Should().BeEmpty();
        }

        [Test]
        public async Task a_test_servers_old_card_discord_would_not_remove_goes_on_the_next_start()
        {
            RunAs(VersionPostMode.CurrentOnly);
            await UpdateFrom("0.1.0");
            Discord.CannotDelete = true;
            await StartOn("0.4.0");
            Config.AdminCardsMoved.Should().BeFalse();

            Discord.CannotDelete = false;
            await StartOn("0.4.0");

            Cards(Admin).Should().BeEmpty();
            Cards(Updates).Should().Equal("0.4.0");
        }

        [Test]
        public async Task while_discord_refuses_the_channel_the_cards_stay_in_the_admin_channel_and_move_once_it_can_be_made()
        {
            await UpdateFrom("0.1.0");
            Discord.Channels.Remove(AdminUpdatesChannel);
            Discord.FailNextChannelCreate = true;
            await Mocker.Resolve<IGuildSetupService>().EnsureAsync();
            Config.AdminUpdatesChannelId.Should().BeNull();

            await StartOn("0.3.0");

            Cards(Admin).Should().Equal("0.1.0", "0.2.0", "0.3.0");
            ComposeMessages.Should().BeEmpty("its card is here, with the link");
            Health().Message.Should().Contain($"#{ChannelLayout.AdminUpdatesChannelName}").And.Contain("Manage Channels");
            ExceptionVerification.ExpectedWarns(1);

            await Mocker.Resolve<IGuildSetupService>().EnsureAsync();
            await StartOn("0.3.0");

            Cards(Updates).Should().Equal("0.1.0", "0.2.0", "0.3.0");
            Cards(Admin).Should().BeEmpty();
            Health().Type.Should().Be(HealthCheckResult.Ok);
        }

        private HealthCheck Health()
        {
            Mocker.GetMock<IDiscordClientHost>().SetupGet(h => h.State).Returns(DiscordBotState.Connected);
            return Mocker.Resolve<DiscordHealthCheck>().Check();
        }
    }
}
