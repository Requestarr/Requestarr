using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Discord.Harness
{
    // Runs what dev.ps1 fake-download runs (docker/fake-download.py) on this run's test Sonarr and Radarr, with the
    // variables dev.ps1 gives it, and logs its output. The automated run names its Python (LIVE_PYTHON).
    public static class LiveFakeDownload
    {
        private const int WaitMilliseconds = 300000;

        public static void Run(params string[] arguments)
        {
            var script = System.IO.Path.Combine(RepoFiles.Path("docker"), "fake-download.py");
            var python = Environment.GetEnvironmentVariable("LIVE_PYTHON") ?? "python";
            var variables = new Dictionary<string, string>
            {
                ["REQUESTARR_COMPOSE_PROJECT"] = LiveDev.ComposeProject,
                ["RADARR_TEST_PORT"] = new Uri(LiveDev.RadarrUrl).Port.ToString(),
                ["SONARR_TEST_PORT"] = new Uri(LiveDev.SonarrUrl).Port.ToString(),
                ["LIDARR_TEST_PORT"] = new Uri(LiveDev.LidarrUrl).Port.ToString()
            };
            var output = Execute(variables, new[] { python, script }.Concat(arguments).ToArray());
            Log($"[fake-download] fake-download {string.Join(" ", arguments.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))} on {LiveDev.ComposeProject}");

            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                Log($"[fake-download]   {line.TrimEnd('\r')}");
            }
        }

        private static string Execute(Dictionary<string, string> variables, params string[] args)
        {
            var start = new ProcessStartInfo(args[0]) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var arg in args.Skip(1))
            {
                start.ArgumentList.Add(arg);
            }

            foreach (var (name, value) in variables)
            {
                start.Environment[name] = value;
            }

            using var process = Process.Start(start);
            var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit(WaitMilliseconds);
            process.ExitCode.Should().Be(0, output);
            return output;
        }

        private static void Log(string line) => TestContext.Progress.WriteLine(line);
    }
}
