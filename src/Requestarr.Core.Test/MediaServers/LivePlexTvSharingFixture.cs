using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using Requestarr.Core.MediaServers;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.MediaServers
{
    // Live: Plex sharing (LivePlexSharingCheck) against real plex.tv, with the two throwaway Plex accounts
    // (PlexTvTestAccounts). Requestarr signs in as the test server owner with the stored token, picks the dev stack's test
    // Plex and maps its libraries as Plex names them; the test member's own Plex account is linked. After each step the
    // member's side is read back through plex.tv: the invite that arrived (and how many libraries it shares), accepted as
    // the member, then the libraries the test Plex shows the member. At the end every share of the dev test Plex and every
    // invite to it is ended; the accounts stay friends, for the QA stack's share. Never runs in CI (ManualTest). Needs the
    // dev stack up with its test Plex claimed by the test server owner (docker\dev.ps1 -Stack dev plex-sign-in, then up).
    [TestFixture]
    [ManualTest]
    public class LivePlexTvSharingFixture : LivePlexSharingCheck
    {
        private const string DevPlexContainer = "requestarr-dev-plex-test-1";

        // How many times a restarted test Plex is asked whether it's up again, AskEvery apart.
        private const int RestartTries = 30;

        // How long plex.tv and the test Plex may take to show a change on the member's side, asked this often (Plex
        // limits how often an app may call). A running Plex server takes minutes to notice that a share's libraries
        // changed on plex.tv (a new share or an ended one it sees at once), so when the member's view hasn't changed by
        // RestartAfter the test Plex is restarted, which reads every share from plex.tv again.
        private static readonly TimeSpan SeenWithin = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan RestartAfter = TimeSpan.FromSeconds(20);
        private static readonly TimeSpan AskEvery = TimeSpan.FromSeconds(5);

        private string _member;
        private string _serverId;

        // Whether the member could download before the check: Plex keeps that for the two accounts, not for one server.
        private bool? _downloadsBefore;

        protected override string Account => _member;
        protected override string AccountInLog => "the test member's Plex account";

        [Test]
        public Task plex_sharing_follows_the_members_access_on_plex_tv() => RunCheckAsync();

        protected override Task<string> NotReadyAsync()
        {
            if (PlexTvTestAccounts.NotReady() is { } why)
            {
                return Task.FromResult(why);
            }

            _member = PlexTvTestAccounts.MemberUsername();
            _serverId = PlexTvTestAccounts.DevServerId();
            _downloadsBefore = PlexTvTestAccounts.MemberDownloads();

            return Task.FromResult(_serverId == null ? "the dev stack's test Plex isn't claimed by the test server owner (docker\\dev.ps1 -Stack dev up)" : null);
        }

        // Signed in as the test server owner, the dev stack's test Plex picked at its address here, tested, and its
        // libraries mapped as Requestarr first guesses them from Plex's kinds.
        protected override void ConnectPlex()
        {
            Mocker.GetMock<IConfigService>().SetupGet(c => c.PlexClientIdentifier).Returns(PlexTvTestAccounts.ClientId);
            var plexTv = Mocker.Resolve<PlexTv>();
            plexTv.Variable = _ => null;
            Mocker.SetConstant<IPlexTv>(plexTv);
            Mocker.SetConstant<IPlexServerApi>(Mocker.Resolve<PlexServerApi>());

            var token = PlexTvTestAccounts.OwnerToken;
            var server = plexTv.Servers(token).Single(s => s.Id == _serverId);
            var settings = new PlexSettings { AuthToken = token, ServerId = server.Id, Url = PlexTvTestAccounts.DevPlexUrl };
            var plex = Mocker.Resolve<Plex>();
            UsePlex(plex, new MediaServerDefinition { Id = 1, Name = "Plex", Implementation = nameof(Plex), Settings = settings });

            var test = plex.Test();
            var listed = plex.RequestAction(MediaServerActions.Libraries, new Dictionary<string, string>());
            settings.Libraries = ((IEnumerable<PlexLibrary>)listed.GetType().GetProperty("options").GetValue(listed)).ToList();
            Log($"[plex] signed in on plex.tv as the test server owner; picked {server.Name}; its test: {(test.IsValid ? "passed" : string.Join("; ", test.Errors))}; libraries: {string.Join(", ", settings.Libraries.Select(l => $"{l.Title} ({l.Type?.ToString() ?? "not shared"})"))}");
            test.IsValid.Should().BeTrue();
        }

        // What the member has, once plex.tv and the test Plex show what was expected (or the wait runs out). An invite
        // waiting for them is checked (how many libraries it shares) and accepted as the member would.
        protected override async Task<IReadOnlyList<string>> LibrariesAsync(string step, IReadOnlyCollection<string> expected)
        {
            var started = DateTime.UtcNow;
            var restarted = false;
            IReadOnlyList<string> seen;

            while (true)
            {
                foreach (var invite in PlexTvTestAccounts.Invites())
                {
                    // The member's side of an invite says only how many libraries it shares; the owner's side names them.
                    var shared = PlexTvTestAccounts.SharedOnPlexTv(_serverId);
                    Log($"{step} the member's invite, read from their side on plex.tv: {invite.Libraries} libraries of {PlexTvTestAccounts.DevServerName}, shared as {Describe(shared)}; accepted as the member");
                    invite.Libraries.Should().Be(expected?.Count, "the invite shares exactly the libraries their access allows");
                    shared.Should().BeEquivalentTo(expected ?? Array.Empty<string>(), "the invite shares exactly the libraries their access allows");
                    PlexTvTestAccounts.Accept(invite);
                }

                seen = PlexTvTestAccounts.MemberLibraries(_serverId);
                if (Matches(seen, expected) || DateTime.UtcNow > started + SeenWithin)
                {
                    Log($"{step} plex.tv lists the owner's share with: {Describe(PlexTvTestAccounts.SharedOnPlexTv(_serverId))}; the test Plex showed the member {Describe(seen)} after {(DateTime.UtcNow - started).TotalSeconds:0}s");
                    return seen;
                }

                if (!restarted && DateTime.UtcNow > started + RestartAfter)
                {
                    restarted = true;
                    await RestartTestPlexAsync();
                    Log($"{step} the test Plex still showed the member {Describe(seen)}: restarted it, so it reads the share from plex.tv again");
                }

                await Task.Delay(AskEvery);
            }
        }

        private static async Task RestartTestPlexAsync()
        {
            var start = new ProcessStartInfo("docker") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            start.ArgumentList.Add("restart");
            start.ArgumentList.Add(DevPlexContainer);
            using (var process = Process.Start(start))
            {
                await process.WaitForExitAsync();
                process.ExitCode.Should().Be(0, await process.StandardError.ReadToEndAsync());
            }

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            for (var tries = 0; tries < RestartTries; tries++)
            {
                try
                {
                    using var answer = await http.GetAsync(PlexTvTestAccounts.DevPlexUrl + "/identity");
                    if (answer.IsSuccessStatusCode)
                    {
                        return;
                    }
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
                {
                    // Still starting.
                }

                await Task.Delay(AskEvery);
            }
        }

        private static bool Matches(IReadOnlyCollection<string> seen, IReadOnlyCollection<string> expected) =>
            expected == null ? seen.Count == 0 : seen.OrderBy(l => l).SequenceEqual(expected.OrderBy(l => l));

        protected override Task<bool?> DownloadsInPlexAsync() => Task.FromResult(PlexTvTestAccounts.MemberDownloads());

        protected override Task SetDownloadsInPlexAsync(bool allowed)
        {
            PlexTvTestAccounts.SetMemberDownloads(allowed);

            return Task.CompletedTask;
        }

        protected override Task CleanUpAsync()
        {
            Log($"[cleanup] {PlexTvTestAccounts.CleanUp(_serverId)}");

            if (_downloadsBefore is { } before)
            {
                PlexTvTestAccounts.SetMemberDownloads(before);
                Log("[cleanup] the member's downloads as they were");
            }

            return Task.CompletedTask;
        }
    }
}
