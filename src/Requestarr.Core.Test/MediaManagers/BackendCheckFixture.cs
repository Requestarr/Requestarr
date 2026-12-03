using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.HealthCheck;
using Requestarr.Core.Backends;
using Requestarr.Core.Provisioning;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Test.Common;

namespace Requestarr.Core.Test.MediaManagers
{
    // Each Sonarr and Radarr instance is checked: a supported version of the right app, reachable, with the quality
    // profile and root folder it is set to use. A failing instance raises the health warning.
    [TestFixture]
    public class BackendCheckFixture : RequestScenario
    {
        private IBackendService Backends => Mocker.Resolve<IBackendService>();

        private string ErrorOf(string name) => Backends.LastResults.Single(r => r.Name == name).Error;

        [Test]
        public async Task check_should_pass_for_supported_versions_and_resolve_profile()
        {
            await Backends.CheckAllAsync();

            Backends.LastResults.Should().OnlyContain(r => r.Ok);
            Backends.LastResults.Single(r => r.Name == "Radarr").QualityProfileId.Should().Be(4);
            Mocker.Resolve<BackendHealthCheck>().Check().Type.Should().Be(HealthCheckResult.Ok);
        }

        [TestCase("Sonarr", "3.0.10", "Sonarr 3.0.10 is not supported; version 4 or later is required")]
        [TestCase("Radarr", "4.7.5", "Radarr 4.7.5 is not supported; version 5 or later is required")]
        public async Task check_should_reject_old_versions(string name, string version, string message)
        {
            (name == "Sonarr" ? (FakeArr)Sonarr : Radarr).Version = Version.Parse(version);

            await Backends.CheckAllAsync();

            ErrorOf(name).Should().Be(message);
            var health = Mocker.Resolve<BackendHealthCheck>().Check();
            health.Type.Should().Be(HealthCheckResult.Error);
            health.Message.Should().Contain(message);

            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public async Task check_should_report_wrong_app_unreachable_profile_and_root_folder()
        {
            Sonarr.AppName = "Radarr";
            await Backends.CheckAllAsync();
            ErrorOf("Sonarr").Should().Contain("is Radarr, not Sonarr");

            Sonarr.AppName = "Sonarr";
            Sonarr.Unreachable = true;
            await Backends.CheckAllAsync();
            ErrorOf("Sonarr").Should().Contain("Connection refused");

            Sonarr.Unreachable = false;
            Sonarr.Profiles.Clear();
            await Backends.CheckAllAsync();
            ErrorOf("Sonarr").Should().Contain("quality profile 'HD-1080p' not found");

            Radarr.RootFolders.Clear();
            Radarr.RootFolders.Add("/elsewhere");
            await Backends.CheckAllAsync();
            ErrorOf("Radarr").Should().Contain("root folder '/data/media' not found");

            ExceptionVerification.IgnoreWarns();
        }

        // A Lidarr is checked like the others, and its metadata profile must exist too: none chosen is Lidarr's Standard.
        [TestCase(null, null)]
        [TestCase("Standard", null)]
        [TestCase("Live only", "metadata profile 'Live only' not found (available: Standard, None)")]
        public async Task check_should_find_lidarrs_metadata_profile(string chosen, string error)
        {
            Backends.SyncFromProvisioning(new BackendsProvisioning
            {
                Lidarr = new List<BackendInstanceProvisioning>
                {
                    new() { Name = "Lidarr", Url = "http://lidarr:8686", ApiKey = "k", QualityProfile = "Standard", MetadataProfile = chosen, RootFolder = "/data/music" }
                }
            });

            await Backends.CheckAllAsync();

            ErrorOf("Lidarr").Should().Be(error);
            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void a_lidarr_without_its_metadata_profile_chosen_uses_the_one_named_standard_else_the_first()
        {
            var first = Lidarr.MetadataProfiles[1];

            BackendService.ResolveMetadataProfile(Lidarr.MetadataProfiles, null).Name.Should().Be("Standard");
            BackendService.ResolveMetadataProfile(new[] { first }, " ").Should().Be(first);
            BackendService.ResolveMetadataProfile(Lidarr.MetadataProfiles, "2").Should().Be(first);
        }
    }
}
