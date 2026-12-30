using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.HealthCheck;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.HealthChecks
{
    [TestFixture]
    public class HealthCheckFixture : CoreTest
    {
        private const string Guide = "https://github.com/Requestarr/Requestarr/blob/HEAD/docs/setup-guide.md";

        [TestCase(null, Guide + "#9-troubleshooting")]
        [TestCase("#34-updating", Guide + "#34-updating")]
        public void a_problem_opens_its_part_of_the_setup_guide(string wikiFragment, string expectedUrl)
        {
            var subject = new NzbDrone.Core.HealthCheck.HealthCheck(typeof(HealthCheckBase), HealthCheckResult.Warning, HealthCheckReason.ServerNotification, "I blew up", wikiFragment);

            subject.WikiUrl.Should().Be(expectedUrl);
        }
    }
}
