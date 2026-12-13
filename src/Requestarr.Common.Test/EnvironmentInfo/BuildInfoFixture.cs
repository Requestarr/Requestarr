using System;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Common.EnvironmentInfo;

namespace Requestarr.Common.Test.EnvironmentInfo
{
    [TestFixture]
    public class BuildInfoFixture
    {
        [Test]
        public void should_return_version()
        {
            BuildInfo.Version.Major.Should().BeOneOf(0, 2, 10);
        }

        [TestCase("0.0.0.0")]
        [TestCase("1.0.0.0")]
        public void version_should_not_be_default(string version)
        {
            BuildInfo.Version.Should().NotBe(new Version(version));
        }

        // .NET reads build 45 as 0.7.45.11935: people, the log and Discord see 0.7.0045.
        [TestCase("0.7.45.11935", "0.7.0045")]
        [TestCase("0.7.45.11936", "0.7.0045")]
        [TestCase("0.6.0.0", "0.6.0")]
        public void a_version_reads_as_its_build_number(string version, string shown)
        {
            BuildInfo.Display(new Version(version)).Should().Be(shown);
        }

        [TestCase("0.7.0045", "0.7.0045")]
        [TestCase("0.7.0045-dev.4f2a9c1", "0.7.0045-dev.4f2a9c1")]
        [TestCase("0.7.0044", "0.7.0045")]
        [TestCase(null, "0.7.0045")]
        public void the_running_build_shows_its_label_only_when_it_is_this_number(string label, string shown)
        {
            BuildInfo.ShownAs(new Version("0.7.45.11935"), label).Should().Be(shown);
        }

        [Test]
        public void should_get_branch()
        {
            BuildInfo.Branch.Should().NotBe("unknown");
            BuildInfo.Branch.Should().NotBeNullOrWhiteSpace();
        }
    }
}
