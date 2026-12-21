using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Releases
{
    // The release flow: pull requests merge to dev; qa moves only on the owner's word and takes nothing but
    // dev's commits, so dev and qa never drift. Two local stacks side by side: QA (the owner's manual QA, the
    // default) and dev (the automated testing on its own Discord server and bot).
    [TestFixture]
    public class ReleaseFlowFixture
    {
        private static string Read(params string[] path) => File.ReadAllText(RepoFiles.Path(path));

        [Test]
        public void the_two_stacks_never_share_a_project_port_or_bot()
        {
            var compose = Read("docker", "compose.yaml");

            compose.Should().Contain("name: requestarr-${REQUESTARR_STACK:?", "each stack is its own Compose project: containers, volumes, network");
            compose.Should().Contain("image: requestarr:${REQUESTARR_STACK}");
            compose.Should().NotContain("env_file", "a stack gets only its own values, never the other stack's bot");
            compose.Should().Contain("DISCORD_BOT_TOKEN: ${STACK_DISCORD_BOT_TOKEN").And.Contain("DISCORD_TEST_GUILD_ID: ${STACK_DISCORD_GUILD_ID");
            compose.Should().Contain("${STACK_REQUESTARR_PORT:?").And.Contain("${STACK_SONARR_TEST_PORT:?").And.Contain("${STACK_RADARR_TEST_PORT:?");
            Regex.Matches(compose, @"127\.0\.0\.1:\d").Should().BeEmpty("no fixed host port: both stacks would clash");

            Read("docker", "dev.ps1").Should().Contain("Project = 'requestarr-qa'").And.Contain("Project = 'requestarr-dev'");
            Read("docker", "dev.sh").Should().Contain("PROJECT=\"requestarr-$STACK\"").And.Contain("        qa)").And.Contain("        dev)");

            foreach (var script in new[] { Read("docker", "dev.ps1"), Read("docker", "dev.sh") })
            {
                script.Should().Contain("DEV_DISCORD_BOT_TOKEN").And.Contain("DEV_DISCORD_GUILD_ID");
                script.Should().Contain("39797").And.Contain("38989").And.Contain("37878", "the dev stack's own ports");
                script.Should().Contain("29797").And.Contain("28989").And.Contain("27878", "the QA stack's own ports");
                script.Should().NotContain("'9797'").And.NotContain(":-9797}").And.NotContain("19797").And.NotContain("18989").And.NotContain("17878", "no stack keeps an old port");
                script.Should().Contain("reset-uat", "the old name still works");
                script.Should().Contain("archive --format=tar", "a stack runs exactly its branch's commit, never uncommitted files");
            }
        }

        [Test]
        public void qa_is_what_the_scripts_act_on_unless_told_otherwise()
        {
            Read("docker", "dev.ps1").Should().Contain("$env:REQUESTARR_STACK } else { 'qa' }");
            Read("docker", "dev.sh").Should().Contain("STACK=\"${REQUESTARR_STACK:-qa}\"");
        }

        [Test]
        public void live_fixtures_only_ever_use_the_dev_server_and_the_dev_stack()
        {
            var tests = Directory.GetFiles(RepoFiles.Path("src", "Requestarr.Core.Test"), "*.cs", SearchOption.AllDirectories);
            var source = tests.ToDictionary(f => f, File.ReadAllText);
            var qa = new Regex(@"GetEnvironmentVariable\(""(DISCORD_BOT_TOKEN|DISCORD_APPLICATION_ID|DISCORD_TEST_GUILD_ID|DISCORD_ADMIN_ROLE_ID|RADARR_TEST_PORT|SONARR_TEST_PORT|PLEX_TEST_PORT)""\)");

            tests.Where(f => qa.IsMatch(source[f])).Select(Path.GetFileName).Should().BeEmpty("the QA server and stack are the owner's; live checks use LiveDev");

            tests.Where(f => source[f].Contains("com.docker.compose.service=") && !source[f].Contains("com.docker.compose.project={LiveDev.ComposeProject}"))
                .Select(Path.GetFileName).Should().BeEmpty("a container found by its service alone could be the QA stack's");
            tests.Where(f => Path.GetFileName(f) != "ReleaseFlowFixture.cs" && source[f].Contains("\"requestarr-qa-"))
                .Select(Path.GetFileName).Should().BeEmpty("live checks never name a QA container");

            var live = tests.Where(f => Path.GetFileName(f).StartsWith("Live") && source[f].Contains("[ManualTest]")).ToList();
            live.Should().HaveCountGreaterThan(5);
            live.Where(f => source[f].Contains("DiscordSettingsStore") && !source[f].Contains("LiveDev.Settings()"))
                .Select(Path.GetFileName).Should().BeEmpty("every live bot is the dev bot in the dev server");
        }

        [Test]
        public void drift_promotion_and_versions_are_checked()
        {
            var release = Read("release.sh");
            var build = Read(".github", "workflows", "build.yml");
            var drift = Read(".github", "workflows", "drift.yml");

            release.Should().Contain("drift()").And.Contain("promote_qa()").And.Contain("promote-qa) shift; promote_qa").And.Contain("merge_back()").And.Contain("check_changelog()");
            release.Should().Contain("git log --format='  %h %s' \"$lower..$upper\"", "drift is any commit on qa that dev doesn't have (and on staging that qa doesn't)");
            release.Should().Contain("git push origin \"$2:refs/heads/$3\"", "a promotion fast-forwards the branch: exactly the commits below, nothing newer");
            release.Should().Contain("gh run list --commit \"$1\" --workflow build.yml --event pull_request", "a staging promotion has two builds on one commit, and GitHub refuses the push until both have finished");
            release.Should().Contain("Requested by: %s", "every promotion pull request records who asked");
            build.Should().Contain("./release.sh check-changelog").And.Contain("&& 'Promotion record' || 'Not a promotion'").And.Contain("changelog, promotion, code-scan]", "a finding on a promotion fails build");
            build.Should().Contain("name: ${{ github.event_name == 'push' && github.ref == 'refs/heads/dev' && 'dev checks' || 'build' }}", "a push to dev runs no tests, so it never stands in for the full suite's build");
            Read(".github", "workflows", "code-scan.yml").Should().Contain("workflow_call:").And.Contain("schedule:").And.Contain("workflow_dispatch:").And.NotContain("pull_request", "a pull request into dev is never scanned");
            build.Should().NotContain("windows-latest", "only the Linux image ships");
            build.Should().Contain("BODY: ${{ github.event.pull_request.body }}", "the body reaches the shell as data, never as script");
            drift.Should().Contain("branches: [dev, qa, staging]").And.Contain("./release.sh drift");
        }

        [Test]
        public void the_flow_is_documented()
        {
            var docs = Read("docs", "development.md");

            docs.Should().Contain("## Release flow").And.Contain("promote to QA").And.Contain("./release.sh promote-qa").And.Contain("./release.sh merge-back");
            docs.Should().Contain("-Stack dev").And.Contain("reset-qa").And.Contain("reset-dev").And.Contain("DEV_DISCORD_BOT_TOKEN");
            docs.Should().NotContain("reset-uat`:", "QA, not UAT: reset-uat is only mentioned as the old name");
            Read(".github", "pull_request_template.md").Should().Contain("`dev`");
        }
    }
}
