using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace NzbDrone.Common.EnvironmentInfo
{
    public static class BuildInfo
    {
        static BuildInfo()
        {
            var assembly = Assembly.GetExecutingAssembly();

            Version = assembly.GetName().Version;

            var attributes = assembly.GetCustomAttributes(true);

            Branch = "unknown";

            var config = attributes.OfType<AssemblyConfigurationAttribute>().FirstOrDefault();
            if (config != null)
            {
                Branch = config.Configuration;
            }

            Release = $"{Version}-{Branch}";

            // Requestarr: who holds the copyright, as the build says it (Directory.Build.props), for the About page.
            Copyright = attributes.OfType<AssemblyCopyrightAttribute>().FirstOrDefault()?.Copyright ?? string.Empty;

            Shown = ShownAs(Version, Environment.GetEnvironmentVariable(ReleaseVersionVariable));
        }

        // Requestarr: the build's label, set in the image when it is built and by the local stacks: its number, then for
        // dev and QA the stack, and for a dev build between goals its commit too (docs/development.md#versions).
        public const string ReleaseVersionVariable = "REQUESTARR_RELEASE_VERSION";

        // From 0.7 a version's last part is a running build number people see with four digits; before, x.y.z.
        private static readonly Version FirstBuildNumbered = new(0, 7);

        private static readonly Regex Label = new(@"^(?<number>\d+\.\d+\.\d+)(?:-(?:dev|qa)|-(?:dev|qa|test)\.[0-9a-f]{7,40})?$");

        // Requestarr: the running build as people and the log see it (0.7.0005, or 0.7.0005-dev.4f2a9c1 on dev). .NET's
        // own version reads 0.7.5.11935: the build number without its zeros, and a last part each assembly takes from
        // the time it was compiled.
        public static string Shown { get; }

        // How people see a version: 0.7.0004 from 0.7 on (.NET reads it as 0.7.4), the old 0.6.0 before.
        public static string Display(Version version)
        {
            var release = new Version(version.Major, version.Minor, Math.Max(version.Build, 0));
            var buildFormat = release >= FirstBuildNumbered ? "D4" : "D";

            return $"{release.Major}.{release.Minor}.{release.Build.ToString(buildFormat, CultureInfo.InvariantCulture)}";
        }

        // The version as its label when the label is one for that number, otherwise as its number.
        public static string ShownAs(Version version, string label)
        {
            var number = Display(version);
            var match = Label.Match((label ?? string.Empty).Trim());

            return match.Success && match.Groups["number"].Value == number ? match.Value : number;
        }

        public static string AppName { get; } = "Requestarr";

        public static Version Version { get; }
        public static string Branch { get; }
        public static string Release { get; }
        public static string Copyright { get; }

        public static DateTime BuildDateTime
        {
            get
            {
                var fileLocation = Assembly.GetCallingAssembly().Location;
                return new FileInfo(fileLocation).LastWriteTimeUtc;
            }
        }

        public static bool IsDebug
        {
            get
            {
#if DEBUG
                return true;
#else
                return false;
#endif
            }
        }
    }
}
