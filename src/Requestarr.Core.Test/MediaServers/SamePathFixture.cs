using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.MediaServers;

namespace Requestarr.Core.Test.MediaServers
{
    [TestFixture]
    public class SamePathFixture
    {
        private const string OneSign = "/plex/C\u00e9u";
        private const string TwoSigns = "/plex/Ce\u0301u";

        [TestCase(OneSign, TwoSigns)]
        [TestCase(TwoSigns, OneSign)]
        [TestCase(OneSign, "/PLEX/c\u00e9u")]
        public void a_file_is_under_its_folder_however_its_accents_are_written(string written, string folder)
        {
            SamePath.IsUnder($"{written}/Season 1/e1.mkv", folder).Should().BeTrue();
            SamePath.Below($"{written}/Season 1/e1.mkv", folder).Should().Be("/Season 1/e1.mkv");
        }

        [Test]
        public void a_folder_whose_name_only_starts_the_same_is_another()
        {
            SamePath.IsUnder($"{OneSign} Live/e1.mkv", TwoSigns).Should().BeFalse();
        }
    }
}
