using System;
using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Announcements;

namespace NzbDrone.Core.Update
{
    public interface IUpdatePackageProvider
    {
        UpdatePackage GetLatestUpdate(string branch, Version currentVersion);
        List<UpdatePackage> GetRecentUpdates(string branch, Version currentVersion, Version previousVersion = null);
    }

    // Requestarr: upstream asked the Servarr update service, which would offer Prowlarr builds. These are Requestarr's own
    // newer versions, as last read (INewVersionService). They have no file: they're told, never installed.
    public class UpdatePackageProvider : IUpdatePackageProvider
    {
        private readonly INewVersionService _versions;

        public UpdatePackageProvider(INewVersionService versions)
        {
            _versions = versions;
        }

        public UpdatePackage GetLatestUpdate(string branch, Version currentVersion)
        {
            return GetRecentUpdates(branch, currentVersion).FirstOrDefault();
        }

        public List<UpdatePackage> GetRecentUpdates(string branch, Version currentVersion, Version previousVersion = null)
        {
            return _versions.Out() is { } found
                ? found.Versions.Select(v => ToPackage(v, branch, found.Published)).ToList()
                : new List<UpdatePackage>();
        }

        private static UpdatePackage ToPackage(ChangelogVersion version, string branch, DateTime published)
        {
            var lines = version.Admins.Concat(version.Users).ToList();

            return new UpdatePackage
            {
                Version = version.Version,
                ReleaseDate = version.Date ?? published,
                Branch = branch,
                Changes = new UpdateChanges
                {
                    New = lines.Where(l => l.Kind != ChangeKind.Fixed).Select(l => l.Text).ToList(),
                    Fixed = lines.Where(l => l.Kind == ChangeKind.Fixed).Select(l => l.Text).ToList()
                }
            };
        }
    }
}
