using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using Requestarr.Core.Announcements;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.Announcements
{
    // What's read from GitHub to know a newer version is out: whose, how old, and that nothing of this server is sent.
    [TestFixture]
    public class ReleaseFeedFixture : CoreTest<ReleaseFeed>
    {
        private const string Older = "1111111111111111111111111111111111111111";
        private const string Newer = "2222222222222222222222222222222222222222";

        private static readonly DateTime Now = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

        private readonly List<HttpRequest> _asked = new();
        private string _runs;
        private DateTime _now;

        [SetUp]
        public void Publish()
        {
            _asked.Clear();
            _now = Now;
            _runs = Runs((Newer, Now.AddHours(-23)), (Older, Now.AddDays(-3)));
            Mocker.GetMock<IHttpClient>().Setup(h => h.GetAsync(It.IsAny<HttpRequest>())).Returns<HttpRequest>(request =>
            {
                _asked.Add(request);

                return Task.FromResult(new HttpResponse(request, new HttpHeader(), new CookieCollection(), Answer(request.Url.ToString())));
            });
            Runs("beta");
            Subject.Clock = () => _now;
            Subject.Variable = _ => null;
        }

        private string Answer(string url)
        {
            if (url.Contains("/runs"))
            {
                return _runs;
            }

            var build = url.Contains(Newer) ? "73" : "72";

            return $"# Changelog\n\n## 0.7.00{build}\n\n### For admins\n- **A:** b.\n";
        }

        private static string Runs(params (string Commit, DateTime Finished)[] runs) =>
            $"{{\"workflow_runs\":[{string.Join(",", runs.Select(r => $"{{\"head_sha\":\"{r.Commit}\",\"updated_at\":\"{r.Finished:yyyy-MM-ddTHH:mm:ssZ}\"}}"))}]}}";

        private void Runs(string kind) => Mocker.GetMock<IReleaseEnvironment>().Setup(e => e.IconSet).Returns(kind);

        private async Task<string> Newest() => (await Subject.ReadAsync())?.Changes.For(null).Versions(new HashSet<string>())[0].Version.ToString();

        [Test]
        public async Task a_version_is_told_only_once_it_has_been_out_for_a_day()
        {
            (await Newest()).Should().Be("0.7.72", "the newer one has been out for 23 hours");

            _now = Now.AddHours(1);
            (await Newest()).Should().Be("0.7.73");

            _runs = Runs((Newer, _now.AddMinutes(-5)));
            (await Subject.ReadAsync()).Should().BeNull();

            _runs = Runs();
            (await Subject.ReadAsync()).Should().BeNull("nothing of this kind has been released yet");
        }

        [TestCase("beta", "branch=staging&")]
        [TestCase("production", "branch=main&")]
        public async Task each_kind_of_server_looks_only_at_its_own_versions(string kind, string branch)
        {
            Runs(kind);

            await Subject.ReadAsync();

            _asked[0].Url.ToString().Should().Contain(branch).And.Contain("status=success").And.Contain("event=push");
        }

        [TestCase("qa")]
        [TestCase("dev")]
        public async Task the_test_servers_never_look(string kind)
        {
            Runs(kind);

            (await Subject.ReadAsync()).Should().BeNull();

            Subject.Variable = _ => File.ReadAllText(RepoFiles.Path("docker", "new-version.md"));
            (await Newest()).Should().Be("1.1.1", "the made-up version the stacks show");
            _asked.Should().BeEmpty();
        }

        [Test]
        public async Task a_real_server_never_reads_the_made_up_version()
        {
            Subject.Variable = _ => File.ReadAllText(RepoFiles.Path("docker", "new-version.md"));

            (await Newest()).Should().Be("0.7.72");
        }

        [Test]
        public async Task nothing_about_the_server_is_sent()
        {
            await Subject.ReadAsync();

            _asked.Should().HaveCount(2).And.OnlyContain(r => r.Url.Host == "api.github.com" || r.Url.Host == "raw.githubusercontent.com");
            _asked.Should().OnlyContain(r => r.Headers.UserAgent == "Requestarr" && r.Credentials == null && r.ContentData == null);
            _asked.SelectMany(r => r.Headers).Select(h => h.Key).Distinct().Should().BeSubsetOf(new[] { "User-Agent", "Accept" });
        }

        [TestCase("<html>")]
        [TestCase("{}")]
        [TestCase("{\"workflow_runs\":[{\"head_sha\":\"../evil\",\"updated_at\":\"2026-12-01T00:00:00Z\"}]}")]
        public async Task an_odd_answer_is_no_answer(string answer)
        {
            _runs = answer;

            await FluentActions.Awaiting(Subject.ReadAsync).Should().ThrowAsync<Exception>();
        }
    }
}
