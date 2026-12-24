using System;
using System.Linq;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Requestarr.Core.Backends;
using Requestarr.Core.Editions;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Editions
{
    [TestFixture]
    public class EditionListFixture
    {
        [TestCase("The.Salt.Road.2019.1080p.BluRay.x264-GRP", "standard")]
        [TestCase("The.Salt.Road.2019.Directors.Cut.1080p.BluRay.x264-GRP", "directors")]
        [TestCase("The Salt Road 2019 Director's Cut 1080p BluRay", "directors")]
        [TestCase("The.Salt.Road.2019.EXTENDED.2160p.WEB-DL", "extended")]
        [TestCase("The.Salt.Road.2019.The.Final.Cut.1080p.BluRay", "final")]
        [TestCase("The.Salt.Road.2019.IMAX.2160p.WEB-DL", "imax")]
        [TestCase("The.Salt.Road.2019.UNRATED.1080p.BluRay", "unrated")]
        [TestCase("The.Salt.Road.2019.25th.Anniversary.Edition.1080p.BluRay", "anniversary")]
        public void a_release_name_says_its_cut(string release, string expected)
        {
            EditionList.In(release, "The Salt Road", EditionList.All).Select(e => e.Key).Should().Equal(expected);
        }

        [Test]
        public void a_word_in_the_title_itself_names_no_cut()
        {
            EditionList.In("Uncut.Gems.2019.1080p.BluRay.x264-GRP", "Uncut Gems", EditionList.All).Should().Equal(EditionList.Standard);
            EditionList.In("Uncut.Gems.2019.Directors.Cut.1080p.BluRay", "Uncut Gems", EditionList.All).Select(e => e.Key).Should().Equal("directors");
        }

        [Test]
        public void a_release_can_be_two_cuts_at_once()
        {
            EditionList.In("The.Salt.Road.2019.Extended.Directors.Cut.1080p", "The Salt Road", EditionList.All).Select(e => e.Key).Should().BeEquivalentTo("extended", "directors");
        }

        [Test]
        public void a_menu_holds_every_cut_and_the_server_default()
        {
            const int discordMenuChoices = 25;

            EditionList.All.Count.Should().BeLessThan(discordMenuChoices);
            EditionList.All.Select(e => e.Key).Should().OnlyHaveUniqueItems();
        }

        [Test]
        public void a_default_an_app_cant_have_reads_as_standard()
        {
            EditionList.DefaultFor(BackendImplementations.Radarr, "directors").Key.Should().Be("directors");
            EditionList.DefaultFor(BackendImplementations.Sonarr, "directors").Should().Be(EditionList.Standard);
            EditionList.DefaultFor(BackendImplementations.Radarr, null).Should().Be(EditionList.Standard);
            EditionList.For(BackendImplementations.Lidarr).Should().BeEmpty();
        }

        [Test]
        public void a_movies_standard_cut_is_called_theatrical()
        {
            EditionList.Standard.NameOn(ContentType.Movie).Should().Be("Standard (theatrical)");
            EditionList.Standard.NameOn(ContentType.Tv).Should().Be("Standard");
        }
    }

    // The profile that prefers a version: the app compares qualities first, so a tier's are made equal and the version's
    // format decides.
    [TestFixture]
    public class EditionProfilesFixture
    {
        private const int Format = 3;
        private static readonly Edition Extended = EditionList.Extended;

        private static JObject Quality(int id, string name, int resolution, string source, bool allowed) =>
            JObject.FromObject(new { allowed, items = Array.Empty<object>(), quality = new { id, name, resolution, source } });

        private static JObject Basis(bool upgradeAllowed, int cutoff) => JObject.FromObject(new
        {
            id = 4,
            name = "HD-1080p",
            upgradeAllowed,
            cutoff,
            cutoffFormatScore = 0,
            minFormatScore = 0,
            formatItems = new[] { new { format = 1, name = "Owner's", score = 50 }, new { format = Format, name = "Requestarr: Extended", score = 0 } },
            items = new[]
            {
                Quality(5, "WEBDL-720p", 720, "web", false),
                Quality(9, "HDTV-1080p", 1080, "television", true),
                Quality(3, "WEBDL-1080p", 1080, "web", true),
                Quality(7, "Bluray-1080p", 1080, "bluray", true),
                Quality(18, "WEBDL-2160p", 2160, "web", false)
            }
        });

        [Test]
        public void the_qualities_of_a_resolution_become_one_group_and_the_version_decides()
        {
            var profile = EditionProfiles.Preferring(BackendImplementations.Sonarr, Basis(upgradeAllowed: true, cutoff: 3), Extended, Format);
            var items = (JArray)profile["items"];

            items.Should().HaveCount(3, "720p and 2160p stay as they are, 1080p is one group between them");
            var group = items[1];
            ((bool)group["allowed"]).Should().BeTrue();
            group["items"].Select(i => (int)i["quality"]["id"]).Should().Equal(9, 3, 7);

            ((int)profile["cutoff"]).Should().Be((int)group["id"], "it holds the quality the app's own profile upgrades to");
            ((bool)profile["upgradeAllowed"]).Should().BeTrue();
            ((int)profile["cutoffFormatScore"]).Should().Be(EditionProfiles.Score);
            profile["formatItems"].Select(f => (int)f["score"]).Should().Equal(50, EditionProfiles.Score);
            ((string)profile["name"]).Should().Be("Requestarr: Extended, HD-1080p");
            profile["id"].Should().BeNull("it's a new profile");
        }

        [Test]
        public void a_profile_that_never_upgrades_still_only_upgrades_to_the_version()
        {
            var profile = EditionProfiles.Preferring(BackendImplementations.Sonarr, Basis(upgradeAllowed: false, cutoff: 7), Extended, Format);
            var firstAllowed = ((JArray)profile["items"]).First(i => (bool)i["allowed"]);

            ((int)profile["cutoff"]).Should().Be((int)firstAllowed["id"], "any quality is good enough, so only the version upgrades");
        }

        [Test]
        public void its_own_profile_is_recognized()
        {
            EditionProfiles.Prefers(EditionProfiles.NameFor(Extended, "Any"), Extended).Should().BeTrue();
            EditionProfiles.Prefers("Any", Extended).Should().BeFalse();
        }
    }
}
