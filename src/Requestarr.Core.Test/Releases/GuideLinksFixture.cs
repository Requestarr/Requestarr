using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Announcements;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Releases
{
    // Every link to a part of the guides opens that part: from another page, the web app, Discord, or a link saved before.
    [TestFixture]
    public class GuideLinksFixture
    {
        private static readonly string[] Pages = { "README.md", "docs/setup-guide.md", "docs/beta.md", "docs/commands.md", "docs/admin-portal.md", "docs/development.md" };

        private static string Read(string page) => File.ReadAllText(RepoFiles.Path(page.Split('/'))).Replace("\r", string.Empty);

        // As GitHub makes them: a heading in lower case without punctuation, its spaces as hyphens; or an anchor of its own.
        private static HashSet<string> Anchors(string page)
        {
            var text = Read(page);
            var headings = Regex.Matches(text, "^#+ (.+)$", RegexOptions.Multiline).Select(m => Regex.Replace(m.Groups[1].Value.Trim().ToLowerInvariant(), @"[^\w\- ]", string.Empty).Replace(' ', '-'));

            return headings.Concat(Regex.Matches(text, "<a id=\"([^\"]+)\">").Select(m => m.Groups[1].Value)).ToHashSet();
        }

        [Test]
        public void every_link_between_the_pages_opens_a_part_that_is_there()
        {
            foreach (var page in Pages)
            {
                foreach (Match link in Regex.Matches(Read(page), @"\]\((?<page>[\w./-]+\.md)?#(?<part>[^)]+)\)"))
                {
                    var target = link.Groups["page"].Success ? Path.Combine(Path.GetDirectoryName(page), link.Groups["page"].Value).Replace('\\', '/') : page;

                    Anchors(target).Should().Contain(link.Groups["part"].Value, $"{page} links to it in {target}");
                }
            }
        }

        [Test]
        public void what_the_web_app_and_discord_open_is_there()
        {
            var opened = new[]
            {
                Regex.Match(Read("frontend/src/login.html"), "https://github.com/[^\"]+#[^\"]+").Value,
                NewVersionText.GuideFor(isBeta: false),
                NewVersionText.GuideFor(isBeta: true),
                VersionCards.ComposeFile(new Version(1, 0, 1), isProduction: true)
            };

            foreach (var link in opened)
            {
                link.Should().Contain("/docs/setup-guide.md#");
                Anchors("docs/setup-guide.md").Should().Contain(link.Split('#')[1]);
            }
        }

        // Headings earlier guides had, on main and staging.
        [TestCase("3-install-requestarr-docker-compose")]
        [TestCase("33-first-start")]
        [TestCase("35-open-the-web-portal")]
        [TestCase("36-updating")]
        [TestCase("41-api-keys")]
        [TestCase("42-provisioning-entries")]
        [TestCase("44-which-instance-a-users-requests-go-to")]
        [TestCase("48-downloads-and-availability")]
        [TestCase("414-plex-problems")]
        [TestCase("8-troubleshooting")]
        public void a_saved_link_to_an_older_setup_guide_still_lands_on_its_part(string part) => Anchors("docs/setup-guide.md").Should().Contain(part);

        // The book icon beside each message on System, Status.
        [Test]
        public void every_health_message_opens_a_part_that_is_there()
        {
            var core = RepoFiles.Path("src", "NzbDrone.Core");
            var parts = Directory.GetFiles(core, "*.cs", SearchOption.AllDirectories)
                .Select(File.ReadAllText)
                .Where(code => code.Contains("HealthCheckReason."))
                .SelectMany(code => Regex.Matches(code, "\"#(?<part>[a-z0-9-]+)\"").Select(m => m.Groups["part"].Value))
                .Append(NzbDrone.Core.HealthCheck.HealthCheck.Troubleshooting.TrimStart('#'))
                .Distinct()
                .ToList();

            parts.Should().HaveCountGreaterThan(5).And.BeSubsetOf(Anchors("docs/setup-guide.md"));
        }

        [TestCase("what-you-need")]
        [TestCase("b1-download-the-image")]
        [TestCase("b2-run-it")]
        [TestCase("b3-the-first-run-setup")]
        [TestCase("b4-delete-files-and-why-it-starts-off")]
        [TestCase("b5-check-requestarr-in-discord")]
        [TestCase("after-installing-check")]
        [TestCase("b6-updating")]
        [TestCase("b7-going-to-a-specific-build")]
        [TestCase("b8-rolling-back")]
        [TestCase("b9-with-a-compose-file-instead")]
        [TestCase("taking-the-beta-down")]
        [TestCase("earlier-beta-setups")]
        public void a_saved_link_to_the_old_beta_guide_still_lands_somewhere(string part) => Anchors("docs/beta.md").Should().Contain(part);
    }
}
