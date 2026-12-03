using System.Net;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Framework;

namespace Requestarr.Core.Test.MediaServers
{
    [TestFixture]
    public class PlexTvFixture : CoreTest<PlexTv>
    {
        private void Answer(string content) =>
            Mocker.GetMock<IHttpClient>().Setup(h => h.Execute(It.IsAny<HttpRequest>()))
                .Returns((HttpRequest r) => new HttpResponse(r, new HttpHeader(), new CookieCollection(), content, 0, HttpStatusCode.OK));

        [SetUp]
        public void Setup()
        {
            Mocker.GetMock<IConfigService>().SetupGet(c => c.PlexClientIdentifier).Returns("client");
            Subject.Variable = name => name == PlexTv.AddressVariable ? "http://stand-in:8080/" : null;
        }

        [Test]
        public void lists_only_the_servers_the_account_owns_at_a_local_address()
        {
            Answer("""
                [{"name":"Home","clientIdentifier":"abc","provides":"server","owned":true,
                  "connections":[{"uri":"https://relay","local":false,"relay":true},{"uri":"http://10.0.0.2:32400","local":true,"relay":false}]},
                 {"name":"Friend's","clientIdentifier":"def","provides":"server","owned":false,"connections":[]},
                 {"name":"Phone","clientIdentifier":"ghi","provides":"player","owned":true,"connections":[]}]
                """);

            Subject.Servers("token").Should().BeEquivalentTo(new[] { new PlexServerChoice("abc", "Home", "http://10.0.0.2:32400") });
        }

        [Test]
        public void reads_the_token_once_the_sign_in_is_finished()
        {
            Answer("""{"id":7,"code":"c","authToken":null}""");
            Subject.TokenFor(7).Should().BeNull();

            Answer("""{"id":7,"code":"c","authToken":"tok"}""");
            Subject.TokenFor(7).Should().Be("tok");
        }

        [TestCase("<html>Down for maintenance</html>")]
        [TestCase("""{"code":"c"}""")]
        public void an_answer_plex_never_sends_says_so(string content)
        {
            Answer(content);

            var act = () => Subject.CreatePin();

            act.Should().Throw<MediaServerException>().WithMessage(MediaServerText.PlexTvAnsweredOddly);
        }
    }
}
