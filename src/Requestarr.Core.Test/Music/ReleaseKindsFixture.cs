using System;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Music;

namespace Requestarr.Core.Test.Music
{
    // A metadata profile's kinds in the words the Lidarr connection's form shows: what members get without approval.
    [TestFixture]
    public class ReleaseKindsFixture
    {
        private static MetadataProfileInfo Profile(string[] primary, string[] secondary, string[] statuses) => new(1, "Test", primary, secondary, statuses);

        [Test]
        public void lidarrs_standard_profile_is_studio_albums()
        {
            ReleaseKinds.Describe(Profile(new[] { "Album" }, new[] { "Studio" }, new[] { "Official" })).Should().Be("studio albums");
        }

        [Test]
        public void several_kinds_are_listed_in_plain_words_with_extra_statuses_last()
        {
            var profile = Profile(new[] { "Album", "EP", "Single" }, new[] { "Studio", "Live", "Mixtape/Street" }, new[] { "Official", "Bootleg" });

            ReleaseKinds.Describe(profile).Should().Be("studio, live and mixtape albums, EPs and singles, bootlegs included");
        }

        [Test]
        public void a_profile_that_lets_nothing_in_says_so()
        {
            ReleaseKinds.Describe(Profile(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>())).Should().Be("nothing");
        }

        [Test]
        public void a_kind_requestarr_has_no_words_for_is_shown_as_lidarr_names_it()
        {
            ReleaseKinds.Describe(Profile(new[] { "Album" }, new[] { "Field recording" }, new[] { "Official" })).Should().Be("field recording albums");
        }
    }
}
