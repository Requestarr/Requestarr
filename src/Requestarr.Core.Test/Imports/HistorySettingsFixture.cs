using System.Collections.Generic;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using Requestarr.Core.Imports;
using Requestarr.Core.Provisioning;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Imports
{
    [TestFixture]
    public class HistorySettingsFixture : CoreTest<HistorySettings>
    {
        [SetUp]
        public void Setup()
        {
            Mocker.GetMock<IConfigService>().SetupAllProperties();
        }

        [Test]
        public void history_stays_out_of_new_channels_until_set_otherwise()
        {
            Mocker.GetMock<IConfigRepository>().Setup(r => r.All()).Returns(new List<Config>());
            Mocker.SetConstant<IConfigService>(Mocker.Resolve<ConfigService>());

            Subject.WhenOnboarding.Should().BeFalse();
        }

        [Test]
        public void a_provisioning_file_sets_it_and_one_that_still_names_the_old_feed_loads()
        {
            Subject.Apply(new ImportedHistoryProvisioning { WhenOnboarding = true, InFeed = false });

            Subject.WhenOnboarding.Should().BeTrue();
        }

        [Test]
        public void a_provisioning_file_without_it_leaves_it_as_it_is()
        {
            Subject.Apply(new ImportedHistoryProvisioning { WhenOnboarding = true });
            Subject.Apply(new ImportedHistoryProvisioning());
            Subject.Apply(null);

            Subject.WhenOnboarding.Should().BeTrue();
        }
    }
}
