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
        private static readonly string[] Pages = Guides.Pages.Concat(new[] { "README.md", "docs/commands.md", "docs/admin-portal.md", "docs/development.md" }).ToArray();

        // As GitHub makes them: a heading in lower case without punctuation, its spaces as hyphens; or an anchor of its own.
        private static HashSet<string> Anchors(string page)
        {
            var text = Guides.Read(page);
            var headings = Regex.Matches(text, "^#+ (.+)$", RegexOptions.Multiline).Select(m => Regex.Replace(m.Groups[1].Value.Trim().ToLowerInvariant(), @"[^\w\- ]", string.Empty).Replace(' ', '-'));

            return headings.Concat(Regex.Matches(text, "<a id=\"([^\"]+)\">").Select(m => m.Groups[1].Value)).ToHashSet();
        }

        [Test]
        public void every_link_between_the_pages_opens_a_page_and_a_part_that_are_there()
        {
            foreach (var page in Pages)
            {
                foreach (Match link in Regex.Matches(Guides.Read(page), @"\]\((?<page>[\w./-]+\.md)?(#(?<part>[^)]+))?\)"))
                {
                    var target = link.Groups["page"].Success ? Path.Combine(Path.GetDirectoryName(page), link.Groups["page"].Value).Replace('\\', '/') : page;

                    File.Exists(RepoFiles.Path(target.Split('/'))).Should().BeTrue($"{page} links to {target}");

                    if (link.Groups["part"].Success)
                    {
                        Anchors(target).Should().Contain(link.Groups["part"].Value, $"{page} links to it in {target}");
                    }
                }
            }
        }

        // The pages are for anyone's server: the one address they show is the made-up example.
        [Test]
        public void the_guides_show_nobodys_own_addresses_or_folders()
        {
            var guides = Guides.All();

            Regex.Matches(guides, @"\b\d{1,3}(\.\d{1,3}){3}\b").Select(m => m.Value).Distinct().Should().Equal("192.168.1.10");
            Regex.IsMatch(guides, @"/volume\d|/mnt/|[A-Z]:\\").Should().BeFalse("a folder on one kind of server isn't on another");
        }

        [Test]
        public void what_the_web_app_and_discord_open_is_there()
        {
            var opened = new[]
            {
                Regex.Match(Guides.Read("frontend/src/login.html"), "https://github.com/[^\"]+#[^\"]+").Value,
                NewVersionText.GuideFor(isBeta: false),
                NewVersionText.GuideFor(isBeta: true),
                VersionCards.ComposeFile(new Version(1, 0, 1), isProduction: true)
            };

            foreach (var link in opened)
            {
                var guide = Regex.Match(link, @"docs/[a-z-]+\.md(?=#)").Value;
                guide.Should().NotBeEmpty("{0} opens a part of a guide", link);
                Anchors(guide).Should().Contain(link.Split('#')[1]);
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

        // The numbered guide's, which versions already out and saved links still open.
        [TestCase("2-create-your-discord-bot")]
        [TestCase("31-start-it")]
        [TestCase("34-updating")]
        [TestCase("35-going-back-to-an-older-version")]
        [TestCase("36-cant-sign-in")]
        [TestCase("37-trying-the-beta")]
        [TestCase("41-add-a-connection")]
        [TestCase("49-downloads-and-availability")]
        [TestCase("59-removing-titles")]
        [TestCase("515-moving-from-requestrr")]
        [TestCase("6-connect-plex-optional")]
        [TestCase("8-bazarr-optional")]
        [TestCase("9-troubleshooting")]
        [TestCase("104-every-other-setting")]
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
