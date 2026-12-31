using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Announcements;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Releases
{
    // The staging (beta) environment, published images, the staging promotion, and the
    // changelog rule. What runs is checked live on a promotion; these keep the files honest.
    [TestFixture]
    public class StagingFixture
    {
        // Line endings as on Linux, whatever the checkout made them.
        private static string Read(params string[] path) => File.ReadAllText(RepoFiles.Path(path)).Replace("\r", string.Empty);

        [Test]
        public void the_beta_compose_file_runs_the_same_one_container()
        {
            var compose = Read("deploy", "beta", "compose.yaml");

            // The same file the beta's page shows, so what an admin pastes and what a version's message links to never differ.
            var shown = Regex.Match(Read("docs", "beta.md"), @"^   ```yaml\n(?<file>   name: requestarr-beta\n.+?)^   ```", RegexOptions.Multiline | RegexOptions.Singleline).Groups["file"].Value;
            compose.Should().Contain("image: requestarr/requestarr:beta").And.EndWith(Regex.Replace(shown, "^   ", string.Empty, RegexOptions.Multiline));

            // The image needs no variable to run as beta.
            compose.Should().NotContain("REQUESTARR_").And.NotContain("env_file").And.NotContain("${");

            foreach (var retired in new[] { "update.sh", "check-folders.sh", "root-folders.sh", "env.example", "compose.yaml" })
            {
                File.Exists(RepoFiles.Path("deploy", "staging", retired)).Should().BeFalse($"{retired} is retired for beta");
            }

            Read(".dockerignore").Should().Contain("**/*.env").And.Contain("**/.env").And.Contain("docker/secrets.env");
        }

        [Test]
        public void images_are_published_for_two_architectures_on_staging_and_main_only()
        {
            var image = Read(".github", "workflows", "image.yml");
            var dockerfile = Read("docker", "Dockerfile");

            image.Should().Contain("branches: [staging, main]").And.Contain("platforms: linux/amd64,linux/arm64").And.Contain("packages: write");
            image.Should().Contain("build_numbers.py image \"$EVENT\" \"$BRANCH\" \"$GITHUB_SHA\"", "the build-number script decides what is published");
            image.Should().Contain("BUILD_NUMBER=${{ steps.tags.outputs.number }}").And.Contain("RELEASE_VERSION=${{ steps.tags.outputs.label }}");
            image.Should().Contain("  contents: read").And.NotContain("git push", "publishing takes no number: the goal's commit on dev has it");
            image.Should().Contain("docker buildx imagetools create").And.Contain("if: steps.tags.outputs.mode != 'ship'", "ship it publishes the image the beta build was made from and never builds");
            image.Should().Contain("push-by-digest=true").And.Contain("org.opencontainers.image.base.digest=${{ steps.build.outputs.digest }}").And.Contain("label \"$SOURCE\" base.digest", "staging's image has no plain number until ship it, which finds it by the beta image's label");
            dockerfile.Should().Contain($"ENV {ReleaseEnvironment.ReleaseVersionVariable}=$RELEASE_VERSION").And.Contain("-p:RequestarrVersion=\"$BUILD_NUMBER\"");

            // The image says its updates come from the container (Servarr's package_info), and the checks start it the way
            // the setup guide installs it, on every pull request and on what's published.
            dockerfile.Should().Contain("UpdateMethod=Docker").And.Contain("> /app/package_info");
            Read(".github", "workflows", "build.yml").Should().Contain("docker/image-as-installed.sh requestarr:ci");
            image.Should().Contain("docker/image-as-installed.sh \"$REF\"");
            Read(".github", "build_numbers.py").Should().Contain("test-[a-z0-9.-]+", "a hand-run publishes only a test tag");
            image.Should().Contain("org.opencontainers.image.source=").And.Contain("secret-looking environment variable").And.Contain("answers /ping");
            dockerfile.Should().Contain("FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk").And.Contain("ARG TARGETARCH");

            // Docker Hub's copy: the same image, checked without a login. Which tags: build_numbers.py's self-test.
            image.Should().Contain("name: Copy to Docker Hub").And.Contain("COPIES: ${{ steps.tags.outputs.copies }}").And.Contain("secrets.DOCKERHUB_TOKEN")
                .And.Contain("--username requestarr").And.Contain("DOCKER_CONFIG=\"$anonymous\" docker buildx imagetools inspect");
            Read(".github", "build_numbers.py").Should().Contain("HUB = \"docker.io/requestarr/requestarr\"").And.Contain("plan[\"copies\"] = hub_copies(plan)");
        }

        [Test]
        public void staging_has_its_promotion_merge_back_and_drift()
        {
            var release = Read("release.sh");
            var build = Read(".github", "workflows", "build.yml");

            release.Should().Contain("promote-staging) shift; promote_staging").And.Contain("merge_into qa dev").And.NotContain("merge_into staging qa", "a fix never goes into staging");
            release.Should().Contain("ship-it) shift; ship_it").And.Contain("numbers release \"$work/release\" \"$number\"");
            release.Should().Contain("drift_pair \"$qa\" \"$staging\"").And.Contain("numbers check \"$kind\"");
            release.Should().Contain("numbers merge \"$work/ours\" \"$work/theirs\"").And.Contain("--dry-run) dry=1");
            release.Should().Contain("hold-staging) shift; hold_staging").And.Contain("staging is held by the owner").And.Contain("rm -f \"$hold\"", "the owner's hold blocks the gate until a promotion on their word lifts it");
            build.Should().Contain("python3 .github/build_numbers.py --self-test").And.Contain("HEAD_REF: ${{ github.event.pull_request.head.ref }}");
            build.Should().Contain("./release.sh check-promotion \"$BASE_REF\" \"$HEAD_SHA\" \"$HEAD_REF\"", "only a promotion goes into qa, staging or main");
            release.Should().Contain("update_beta_server \"$number\"").And.Contain("pull requestarr/requestarr:beta again and recreate its container", "a promotion ends with the beta server updated, or how to do it by hand");
            build.Should().Contain("python3 docker/beta-server.py --self-test");
            Read(".github", "workflows", "drift.yml").Should().Contain("staging_ref");
        }

        [Test]
        public void qa_requires_sign_in_dev_does_not_and_both_accept_every_name_requestarr_is_reached_by()
        {
            var provisioning = Read("docker", "provisioning.yml");

            provisioning.Should().Contain("required: ${REQUESTARR_AUTH_REQUIRED:-disabledForLocalAddresses}").And.Contain("allowedHosts: localhost, 127.0.0.1, requestarr");
            Read("docker", "compose.yaml").Should().Contain("REQUESTARR_AUTH_REQUIRED: ${STACK_AUTH_REQUIRED:-disabledForLocalAddresses}");
            Read("docker", "dev.ps1").Should().Contain("STACK_AUTH_REQUIRED = 'enabled'").And.Contain("'DEV_AUTH_REQUIRED' 'disabledForLocalAddresses'");
            Read("docker", "dev.sh").Should().Contain("STACK_AUTH_REQUIRED=\"enabled\"").And.Contain("STACK_AUTH_REQUIRED=\"${auth_required:-${DEV_AUTH_REQUIRED:-disabledForLocalAddresses}}\"");
        }

        [Test]
        public void forgot_your_password_opens_the_guides_steps_for_choosing_a_new_sign_in()
        {
            Read("frontend", "src", "login.html").Should().Contain("https://github.com/Requestarr/Requestarr/blob/HEAD/docs/admin-guide.md#reset-the-web-apps-sign-in");
            Read("docs", "setup-guide.md").Should().Contain("<a id=\"36-cant-sign-in\"></a>", "versions already out open it").And.Contain("(admin-guide.md#reset-the-web-apps-sign-in)");
            Read("docs", "admin-guide.md").Should().Contain("### Reset the web app's sign-in\n", "GitHub makes the link's address from this heading");
        }

        [Test]
        public void the_local_stacks_tell_requestarr_their_environment()
        {
            Read("docker", "compose.yaml").Should().Contain($"{ReleaseEnvironment.EnvironmentVariable}: ${{REQUESTARR_STACK}}").And.Contain(ReleaseEnvironment.StagedVersionsVariable);
            Read("docker", "dev.ps1").Should().Contain("staged-versions.py").And.Contain(ReleaseEnvironment.StagedVersionsVariable);
            Read("docker", "dev.sh").Should().Contain("staged-versions.py").And.Contain(ReleaseEnvironment.StagedVersionsVariable);
            Read("docker", "staged-versions.py").Should().Contain("actions/workflows/image.yml/runs").And.Contain("branch=staging").And.Contain("status=success")
                .And.Contain("origin/staging", "offline, the staging branch is the next best record");
        }

        [Test]
        public void the_changelog_has_two_audiences_and_is_checked()
        {
            var changelog = Read("CHANGELOG.md");

            changelog.Should().NotContain("### Internal").And.NotContain("nothing this time").And.NotContain("`");
            Regex.Matches(changelog, @"^### (.+)$", RegexOptions.Multiline).Select(m => m.Groups[1].Value.Trim()).Distinct().Should().BeEquivalentTo(new[] { "For users", "For admins" });
            Changelog.Parse(changelog).SelectMany(v => v.Users.Concat(v.Admins)).Should().OnlyContain(l => l.Text.StartsWith("**"), "each line leads with what changed, in bold");

            var check = Read(".github", "changelog_check.py");
            check.Should().Contain("def self_test").And.Contain("nothing this time").And.Contain("minor fixes");
            Read(".github", "workflows", "build.yml").Should().Contain("python3 .github/changelog_check.py --self-test");
            Read(".github", "pull_request_template.md").Should().Contain("For users").And.Contain("For admins").And.NotContain("Internal");
        }

        [Test]
        public void the_guides_write_up_docker_compose_only_and_name_the_rest()
        {
            var guide = Read("docs", "setup-guide.md");
            var others = guide[guide.IndexOf("### Other Docker apps")..guide.IndexOf("## 3. ")];

            others.Should().Contain("Portainer").And.Contain("`requestarr/requestarr`").And.Contain("`latest`").And.Contain("`9797`").And.Contain("`/config`").And.Contain("`TZ`").And.NotContain("1. ", "no steps for any of them");
            Read("docs", "admin-guide.md").Should().Contain("docker compose pull\n   docker compose up -d").And.Contain("In another Docker app, pull the image and recreate the container.");
            Guides.All().Should().NotContain("Re-pull").And.NotContain("Download**");

            var development = Read("docs", "development.md");
            development.Should().Contain("### Published images").And.Contain("### Version posts").And.Contain("./release.sh promote-staging").And.Contain("linux/arm64");
        }
    }
}
