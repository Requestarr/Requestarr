using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Announcements;
using Requestarr.Core.MediaServers;

namespace Requestarr.Core.Test.MediaServers
{
    // No text anybody can read names a media server: it takes the connected one's name when it's made. Only a server's own
    // parts (Plex*.cs, and its keys in the web app's texts) name it.
    [TestFixture]
    public class MediaServerNamesFixture
    {
        private static readonly string Root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", ".."));

        // The name as a word: not in a longer one, a member of something (MediaServerProvider.Plex) or what code calls something.
        private static readonly Regex Named = new($@"(?<![\w.])({string.Join("|", Enum.GetNames<MediaServerProvider>())}|Emby)(?!\w|\s*(=|{{ get))");

        // One put into a text from code: "{MediaServerProvider.Plex}", or a server's own text used anywhere but in its parts.
        private static readonly Regex PutIn = new($@"\{{MediaServerProvider\.\w+}}|(?<!\w)({string.Join("|", Enum.GetNames<MediaServerProvider>())})Text\.");

        private static readonly Regex OwnKey = new("^(Connection|Get)?Plex");

        // The list of them itself, and the provisioning file's own headings.
        private static readonly string[] NotTexts = { "MediaServerModels.cs", "ProvisioningDocument.cs" };

        // Released with Plex's own menus and folders in it.
        private static readonly string[] AboutPlex = { "2026-12-30-u03-setting-up-plex", "2026-12-31-a03-first-title-in-a-plex-library" };

        [TestCase("src/NzbDrone.Core", "*.cs")]
        [TestCase("src/Requestarr.Api.V1", "*.cs")]
        [TestCase("src/Requestarr.Http", "*.cs")]
        [TestCase("frontend/src", "*.ts")]
        [TestCase("frontend/src", "*.tsx")]
        [TestCase("frontend/src", "*.js")]
        public void no_code_writes_a_media_servers_name(string folder, string files)
        {
            var found = Directory.GetFiles(Path.Combine(Root, folder), files, SearchOption.AllDirectories)
                .Where(f => !Path.GetFileName(f).StartsWith("Plex", StringComparison.OrdinalIgnoreCase) && !NotTexts.Contains(Path.GetFileName(f)))
                .SelectMany(f => File.ReadLines(f).Select(WithoutComment).Where(l => Named.IsMatch(l) || PutIn.IsMatch(l)).Select(l => $"{Path.GetFileName(f)}: {l.Trim()}"));

            found.Should().BeEmpty("a text takes the connected media server's name (MediaServerDefinition.Kind, IMediaServerConnections)");
        }

        [Test]
        public void the_web_apps_texts_name_one_only_under_its_own_keys()
        {
            var texts = JObject.Parse(File.ReadAllText(Path.Combine(Root, "src", "NzbDrone.Core", "Localization", "Core", "en.json")));

            texts.Properties().Where(p => Named.IsMatch((string)p.Value) && !OwnKey.IsMatch(p.Name)).Select(p => p.Name).Should().BeEmpty();
        }

        // Released entries never change.
        [Test]
        public void new_changelog_lines_say_your_media_server()
        {
            ChangelogSource.Embedded().Entries.Where(e => e.Build == null && !AboutPlex.Contains(e.Id))
                .Where(e => Named.IsMatch($"{e.Line} {e.LineIfSeen}")).Select(e => e.Id).Should().BeEmpty($"it says \"{ChangelogSource.AnyServer}\", and each server shows its own");
        }

        [TestCase("Jellyfin", "**Repair:** it's right in Jellyfin.", "**Old:** Jellyfin's list.")]
        [TestCase(null, "**Repair:** it's right in your media server.", "**Old:** your media server's list.")]
        public void a_changelog_line_names_the_connected_one(string server, string line, string lineIfSeen)
        {
            var entry = new ChangelogEntry("a", VersionAudience.Admins, ChangeKind.New, null, Array.Empty<string>(), "**Repair:** it's right in your media server.", "**Old:** your media server's list.");

            new ChangelogSource(new[] { entry }, new Dictionary<Version, DateTime>()).For(server).Entries.Single()
                .Should().BeEquivalentTo(new { Line = line, LineIfSeen = lineIfSeen });
        }

        private static string WithoutComment(string line)
        {
            var text = line.TrimStart();
            var isComment = text.StartsWith("//") || text.StartsWith('*') || text.StartsWith("/*") || text.StartsWith("{/*");

            return isComment ? string.Empty : Regex.Replace(line, @"\s//\s.*$", string.Empty);
        }
    }
}
