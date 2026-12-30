using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Configuration.Events;
using NzbDrone.Core.Lifecycle;
using Requestarr.Core.Announcements;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Test.Discord.Harness;

namespace Requestarr.Core.Test.Announcements
{
    // Admins are told that a newer version is out: once, with what to do first, in one message that stays right.
    [TestFixture]
    public class NewVersionNoticeFixture : DiscordScenario
    {
        private const string V72 = "## 0.7.0072\n\n### For admins\n- **Older:** already here.\n";
        private const string V73 = "## 0.7.0073 (2026-12-30)\n\n### For users\n- **Watch history:** see it.\n- **Lists:** save titles.\n\n### For admins\n- **Members page:** sort it.\n";
        private const string V74 = "## 0.7.0074\n\n### For admins\n- **New compose file:** it has a new setting.\n- **Before you upgrade:** update Radarr to version 6 first.\n- **Outage alerts:** fewer of them.\n";
        private const string V75 = "## 0.7.0075\n\n### For admins\n- **Before you upgrade:** back up Sonarr.\n";

        private string _published;
        private NewVersionNotice _notice;
        private NewVersionService _versions;

        private IConfigService Settings => Mocker.Resolve<IConfigService>();

        private List<InteractionReply> Told => Discord.Channels[AdminChannel].Messages.Where(m => m.Buttons.Any(b => b.CustomId == NewVersionText.ReadChangesRoute)).ToList();

        private string Says => $"{Told.Single().Embeds[0].Title}\n{Told.Single().Embeds[0].Description}";

        [SetUp]
        public void RunBuild72()
        {
            Mocker.GetMock<IReleaseEnvironment>().Setup(e => e.IconSet).Returns(ReleaseEnvironment.Beta);
            Mocker.GetMock<IReleaseFeed>().Setup(f => f.ReadAsync()).Returns(() => _published == null
                ? Task.FromException<PublishedChangelog>(new HttpRequestException("away"))
                : Task.FromResult(new PublishedChangelog(DateTime.UtcNow.AddDays(-1), ChangelogSource.FromMarkdown($"# Changelog\n\n## Unreleased\n\n{_published}"))));
            _versions = (NewVersionService)Mocker.Resolve<INewVersionService>();
            _notice = Mocker.Resolve<NewVersionNotice>();
            Run("0.7.72.0");
        }

        private void Run(string version)
        {
            _versions.CurrentVersion = () => Version.Parse(version);
            _notice.CurrentVersion = _versions.CurrentVersion;
        }

        private Task Look(params string[] published)
        {
            _published = published.Length == 0 ? null : string.Join("\n", published);

            return _notice.CheckAsync();
        }

        [Test]
        public async Task a_newer_version_is_told_once_and_silently()
        {
            await Look(V73, V72);
            await Look(V73, V72);
            _notice.HandleAsync(new ApplicationStartedEvent());

            Says.Should().Be("Requestarr 0.7.0073 is out\nMembers page, and 2 more changes.");
            Told[0].Quiet.Should().BeTrue();
            Told[0].Buttons.Select(b => b.Label).Should().Equal("Read changes", "How to update");
            Told[0].Buttons[1].Url.Should().EndWith("/staging/docs/setup-guide.md#34-updating");
            Discord.Channels[AdminChannel].Edited.Should().BeEmpty();
        }

        [Test]
        public async Task a_release_is_named_by_two_numbers()
        {
            Mocker.GetMock<IReleaseEnvironment>().Setup(e => e.IconSet).Returns(ReleaseEnvironment.Production);

            await Look("## 1.1.0001\n\n### For users\n- **Watch history:** see it.\n");

            Says.Should().Be("Requestarr 1.1 is out\nWatch history.");
            Told[0].Buttons[1].Url.Should().EndWith("/main/docs/setup-guide.md#34-updating");
        }

        [TestCase("0.7.73.0")]
        [TestCase("0.8.1.0")]
        public async Task nothing_is_told_of_the_version_it_runs_or_an_older_one(string running)
        {
            Run(running);

            await Look(V73, V72);

            Told.Should().BeEmpty();
            _versions.Out().Any.Should().BeFalse();
        }

        [Test]
        public async Task what_to_do_first_is_told_for_every_version_between()
        {
            await Look(V74, V73, V72);

            Says.Should().StartWith("Requestarr 0.7.0074 is out\nOutage alerts, and 3 more changes.\n**Before you upgrade:** Update Radarr to version 6 first.\n📄 **This build needs a new compose file:** [get it here](https://github.com/Requestarr/Requestarr/blob/v0.7.0074/");

            await Look(V75, V74, V73, V72);

            Says.Should().StartWith("Requestarr 0.7.0075 is out\nOutage alerts, and 3 more changes.\n**Before you upgrade:**\n- **0.7.0074:** Update Radarr to version 6 first.\n- **0.7.0075:** Back up Sonarr.\n📄");
        }

        [Test]
        public async Task production_is_sent_its_own_compose_file()
        {
            Mocker.GetMock<IReleaseEnvironment>().Setup(e => e.IconSet).Returns(ReleaseEnvironment.Production);

            await Look(V74, V73, V72);

            Says.Should().Contain("/v0.7.0074/docs/setup-guide.md#31-start-it").And.NotContain("deploy/beta");
            (await Send(FakeInteraction.Button(NewVersionText.ReadChangesRoute))).Should().Contain("/v0.7.0074/docs/setup-guide.md#31-start-it").And.NotContain("deploy/beta");
        }

        [Test]
        public async Task a_version_with_nothing_to_tell_is_not_told()
        {
            await Look("## 0.7.0073\n", V72);

            Told.Should().BeEmpty();
            _versions.Out().Any.Should().BeFalse();
        }

        [Test]
        public async Task when_discord_will_not_remove_it_the_next_look_tries_again()
        {
            await Look(V73, V72);
            Run("0.7.73.0");
            Discord.CannotDelete = true;
            await Look(V73, V72);
            Told.Should().ContainSingle();

            Discord.CannotDelete = false;
            await Look(V73, V72);
            Told.Should().BeEmpty();
        }

        [Test]
        public async Task a_still_newer_version_changes_the_message_where_it_is()
        {
            await Look(V73, V72);
            var first = Discord.Channels[AdminChannel].MessageIds[Discord.Channels[AdminChannel].Messages.IndexOf(Told[0])];

            await Look(V74, V73, V72);

            Says.Should().StartWith("Requestarr 0.7.0074 is out");
            Discord.Channels[AdminChannel].Edited.Should().Equal(first);
        }

        [Test]
        public async Task one_an_admin_deleted_comes_back_only_for_a_still_newer_version()
        {
            await Look(V73, V72);
            await DeleteTold();

            await Look(V73, V72);
            Told.Should().BeEmpty();

            await Look(V73.Replace("sort it", "sort it twice"), V72);
            await Look(V73.Replace("Members page", "The members page"), V72);
            Told.Should().BeEmpty("only its words changed");

            await Look(V74, V73, V72);
            Says.Should().StartWith("Requestarr 0.7.0074 is out");
        }

        [Test]
        public async Task it_goes_once_the_server_runs_the_newest()
        {
            await Look(V73, V72);
            Run("0.7.73.0");

            await Look();

            Told.Should().BeEmpty("updated, though nothing can be read now");

            await Look(V73, V72);
            Told.Should().BeEmpty();
        }

        [Test]
        public async Task it_goes_when_a_version_is_taken_back()
        {
            await Look(V73, V72);

            await Look(V72);

            Told.Should().BeEmpty();
        }

        [Test]
        public async Task switching_it_off_takes_the_message_away_and_on_brings_it_back()
        {
            _published = V73;
            _notice.HandleAsync(new ApplicationStartedEvent());
            Told.Should().ContainSingle();

            Settings.TellNewVersions = false;
            _notice.HandleAsync(new ConfigSavedEvent());
            Told.Should().BeEmpty();
            _versions.Out().Any.Should().BeFalse("System, Updates and the health warning say nothing either");

            Mocker.GetMock<IReleaseFeed>().Invocations.Clear();
            await _notice.CheckAsync();
            Mocker.GetMock<IReleaseFeed>().Verify(f => f.ReadAsync(), Times.Never(), "switched off, it doesn't look");

            Settings.TellNewVersions = true;
            _notice.HandleAsync(new ConfigSavedEvent());
            Told.Should().ContainSingle();
        }

        [Test]
        public async Task while_github_is_away_nothing_changes()
        {
            await Look();
            Told.Should().BeEmpty();
            _versions.Out().Should().BeNull();
            (await Send(FakeInteraction.Button(NewVersionText.ReadChangesRoute))).Should().Contain(NewVersionText.NotReadNow);

            await Look(V73, V72);
            await Look();
            Told.Should().ContainSingle("what was known stays");
        }

        [Test]
        public async Task read_changes_has_every_version_between()
        {
            await Look(V74, V73, V72);

            var said = await Send(FakeInteraction.Button(NewVersionText.ReadChangesRoute));

            said.Should().Contain("0.7.0074").And.Contain("0.7.0073").And.Contain("Watch history").And.Contain("Lists").And.NotContain("0.7.0072");
            said.IndexOf("0.7.0074", StringComparison.Ordinal).Should().BeLessThan(said.IndexOf("0.7.0073", StringComparison.Ordinal));

            Run("0.7.74.0");
            (await Send(FakeInteraction.Button(NewVersionText.ReadChangesRoute))).Should().Contain(NewVersionText.NoneLeft);
        }

        private async Task DeleteTold()
        {
            var channel = Discord.Channels[AdminChannel];
            await Discord.DeleteMessageAsync(AdminChannel, channel.MessageIds[channel.Messages.IndexOf(Told[0])]);
        }

        // Everything the admin who pressed is shown.
        private async Task<string> Send(FakeInteraction press)
        {
            var run = await Harness.SendAsync(AsAdmin(press));

            return string.Join("\n", run.Responder.Replies.Select(r => $"{r.Content}\n{string.Join("\n", (r.Cards ?? new List<InteractionCard>()).Select(c => c.Text))}"));
        }
    }
}
