using System;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Update;
using NzbDrone.Core.Update.Commands;
using Requestarr.Core.Announcements;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Updates
{
    // A newer Requestarr is only ever told of: Servarr's updater has nothing to download, and never tries.
    [TestFixture]
    public class RequestarrUpdatesFixture : CoreTest
    {
        [SetUp]
        public void PublishOne() => Mocker.GetMock<INewVersionService>().Setup(n => n.Out()).Returns(
            new NewVersions(DateTime.UtcNow, new[] { new ChangelogVersion(new Version(999, 1, 1), Announcements.ChangelogLines.Of("**A:** b."), Announcements.ChangelogLines.Of()) }));

        [Test]
        public void it_is_known_with_its_changes_and_no_file()
        {
            var update = Mocker.Resolve<UpdatePackageProvider>().GetLatestUpdate("main", new Version(0, 7, 72));

            update.Version.Should().Be(new Version(999, 1, 1));
            update.Changes.New.Should().Equal("**A:** b.");
            (update.FileName ?? update.Url ?? update.Hash).Should().BeNull();
        }

        [Test]
        public void installing_it_downloads_nothing()
        {
            Mocker.SetConstant<IUpdatePackageProvider>(Mocker.Resolve<UpdatePackageProvider>());
            Mocker.SetConstant<ICheckUpdateService>(Mocker.Resolve<CheckUpdateService>());
            var installer = Mocker.Resolve<InstallUpdateService>();

            installer.Execute(new ApplicationUpdateCheckCommand { Trigger = CommandTrigger.Manual });
            installer.Execute(new ApplicationUpdateCommand { Trigger = CommandTrigger.Manual });

            Mocker.GetMock<IHttpClient>().Verify(h => h.DownloadFile(It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }
    }
}
