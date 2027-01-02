using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using FluentAssertions;
using Moq;
using Newtonsoft.Json.Linq;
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

        private const string Shares = "<MediaContainer><SharedServer id=\"41\" username=\"Alice\" email=\"alice@example.com\" /></MediaContainer>";

        private static readonly (HttpMethod Method, string Path, HttpStatusCode Status, string Content) NoneWaiting = (HttpMethod.Get, "/owned/pending", HttpStatusCode.OK, "[]");

        private readonly List<HttpRequest> _sent = new();

        // Each request answered by the first rule its method and address match: (method, address ends with, status, content).
        private void Answers(params (HttpMethod Method, string Path, HttpStatusCode Status, string Content)[] rules) =>
            Mocker.GetMock<IHttpClient>().Setup(h => h.Execute(It.IsAny<HttpRequest>()))
                .Returns((HttpRequest r) =>
                {
                    _sent.Add(r);
                    var rule = rules.First(a => a.Method == r.Method && r.Url.FullUri.EndsWith(a.Path));
                    var response = new HttpResponse(r, new HttpHeader(), new CookieCollection(), rule.Content, 0, rule.Status);

                    // As the real client: an error is thrown, unless the call expects that status.
                    return response.HasHttpError && r.SuppressHttpErrorStatusCodes?.Contains(rule.Status) != true ? throw new HttpException(response) : response;
                });

        private JObject Sent(HttpMethod method) => JObject.Parse(Encoding.UTF8.GetString(_sent.Single(r => r.Method == method).ContentData));

        [SetUp]
        public void Setup()
        {
            _sent.Clear();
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

        [Test]
        public void numbers_the_libraries_by_the_servers_own_keys()
        {
            Answer("<MediaContainer><Server><Section id=\"1001\" key=\"1\" /><Section id=\"1002\" key=\"2\" /></Server></MediaContainer>");

            Subject.SectionIds("token", "abc").Should().Equal(new Dictionary<string, int> { ["1"] = 1001, ["2"] = 1002 });
        }

        [Test]
        public void invites_an_account_not_shared_yet_and_finds_its_share()
        {
            Mocker.GetMock<IHttpClient>().Setup(h => h.Execute(It.IsAny<HttpRequest>()))
                .Returns((HttpRequest r) =>
                {
                    var isInvited = _sent.Any(s => s.Method == HttpMethod.Post);
                    _sent.Add(r);
                    var shares = isInvited ? Shares : "<MediaContainer />";
                    return new HttpResponse(r, new HttpHeader(), new CookieCollection(), r.Url.FullUri.EndsWith(NoneWaiting.Path) ? NoneWaiting.Content : shares, 0, HttpStatusCode.OK);
                });

            Subject.Invite("token", "abc", "alice", new[] { 1001 }, false).Should().Be("41");

            var invite = _sent.Single(r => r.Method == HttpMethod.Post);
            invite.Url.FullUri.Should().EndWith("/api/servers/abc/shared_servers");
            invite.Headers.ContentType.Should().Be("application/json");
            var body = JObject.Parse(Encoding.UTF8.GetString(invite.ContentData));
            ((string)body["shared_server"]["invited_email"]).Should().Be("alice");
            body["shared_server"]["library_section_ids"].ToObject<int[]>().Should().Equal(1001);
        }

        [TestCase(true, "1")]
        [TestCase(false, "0")]
        public void an_invite_always_says_whether_they_may_download(bool downloads, string sent)
        {
            Answers((HttpMethod.Get, "/shared_servers", HttpStatusCode.OK, "<MediaContainer />"), NoneWaiting, (HttpMethod.Post, "/shared_servers", HttpStatusCode.OK, Shares));

            Subject.Invite("token", "abc", "alice", new[] { 1001 }, downloads);

            ((string)Sent(HttpMethod.Post)["sharing_settings"]["allowSync"]).Should().Be(sent);
        }

        [Test]
        public void each_share_says_whether_the_account_may_download()
        {
            Answers((HttpMethod.Get, "/shared_servers", HttpStatusCode.OK,
                "<MediaContainer><SharedServer id=\"41\" username=\"alice\" userID=\"7\" allowSync=\"1\" /><SharedServer id=\"42\" username=\"bob\" userID=\"8\" allowSync=\"0\" /><SharedServer id=\"43\" username=\"carol\" /></MediaContainer>"));

            Subject.Shares("token", "abc").Select(s => (s.AccountId, s.Downloads)).Should().Equal(("7", true), ("8", false), (null, null));
        }

        [Test]
        public void an_invite_to_an_email_with_no_account_is_listed_once_and_only_for_this_server()
        {
            Answers((HttpMethod.Get, "/shared_servers", HttpStatusCode.OK, Shares),
                (HttpMethod.Get, "/owned/pending", HttpStatusCode.OK, """
                    [{"id":41,"invitedEmail":"alice@example.com","machineIdentifier":"abc"},
                     {"id":57,"invitedId":null,"invitedEmail":"new@example.com","machineIdentifier":"abc","sharingSettings":{"allowSync":true},"libraries":[{"id":1001,"key":1}]},
                     {"id":58,"invitedEmail":"other@example.com","machineIdentifier":"another"}]
                    """));

            var shares = Subject.Shares("token", "abc");

            shares.Select(s => s.Id).Should().Equal("41", "57");
            shares[1].Should().BeEquivalentTo(new { Account = "new@example.com", Downloads = true, Libraries = new[] { "1001" }, Accepted = (System.DateTime?)null, Unnamed = (string)null });
        }

        [Test]
        public void without_the_waiting_invites_everyone_else_is_listed_unless_nobody_may_be_missed()
        {
            Answers((HttpMethod.Get, "/shared_servers", HttpStatusCode.OK, Shares), (HttpMethod.Get, "/owned/pending", HttpStatusCode.InternalServerError, ""));

            Subject.Shares("token", "abc").Select(s => s.Id).Should().Contain("41");
            Subject.Invoking(p => p.EveryShare("token", "abc")).Should().Throw<MediaServerException>();
        }

        [Test]
        public void turning_downloads_on_or_off_sends_only_that_for_the_account_or_the_email_invited()
        {
            Answers((HttpMethod.Post, "/api/v2/sharing_settings", HttpStatusCode.Created, "{}"));

            Subject.SetDownloads("token", new MediaServerShare("41", "alice", "alice@example.com") { AccountId = "7" }, true);
            Sent(HttpMethod.Post).ToString(Newtonsoft.Json.Formatting.None).Should().Be("""{"invitedId":7,"settings":{"allowSync":true}}""");
            _sent.Clear();
            Subject.SetDownloads("token", new MediaServerShare("57", "", "new@example.com"), false);
            Sent(HttpMethod.Post).ToString(Newtonsoft.Json.Formatting.None).Should().Be("""{"invitedEmail":"new@example.com","settings":{"allowSync":false}}""");
        }

        [Test]
        public void an_invite_still_waiting_for_the_account_keeps_the_share_plex_tv_answers_with()
        {
            // As plex.tv answers: the new share in the answer, while the list doesn't show it under the account's name yet.
            Answers((HttpMethod.Get, "/shared_servers", HttpStatusCode.OK, "<MediaContainer />"),
                NoneWaiting,
                (HttpMethod.Post, "/shared_servers", HttpStatusCode.OK, "<MediaContainer><SharedServer id=\"57\"><Section id=\"1001\" /></SharedServer></MediaContainer>"));

            Subject.Invite("token", "abc", "alice", new[] { 1001 }, false).Should().Be("57");

            _sent.Last().Headers.Accept.Should().Be("application/xml");
        }

        [Test]
        public void an_account_already_shared_keeps_its_share_brought_up_to_date()
        {
            Answers((HttpMethod.Get, "/shared_servers", HttpStatusCode.OK, Shares), NoneWaiting, (HttpMethod.Put, "/shared_servers/41", HttpStatusCode.OK, ""));

            Subject.Invite("token", "abc", "alice@example.com", new[] { 1001, 1002 }, false).Should().Be("41");

            _sent.Should().NotContain(r => r.Method == HttpMethod.Post);
        }

        [Test]
        public void nobody_is_invited_while_plex_wont_say_which_invites_wait()
        {
            Answers((HttpMethod.Get, "/shared_servers", HttpStatusCode.OK, Shares), (HttpMethod.Get, "/owned/pending", HttpStatusCode.InternalServerError, ""));

            Subject.Invoking(p => p.Invite("token", "abc", "bob", new[] { 1001 }, false)).Should().Throw<MediaServerException>();

            _sent.Should().NotContain(r => r.Method == HttpMethod.Post);
        }

        [TestCase("<Response code=\"400\" status=\"You're already sharing this server with bob@example.com.&#10;Please edit your existing share.\" />", "Plex said: \"You're already sharing this server with (email hidden). Please edit your existing share.\"")]
        [TestCase("<Response status=\"Shared with o'brien@example.com already\" />", "Plex said: \"Shared with (email hidden) already\"")]
        [TestCase("<errors><error>Invalid library section</error></errors>", "Plex said: \"Invalid library section\"")]
        [TestCase("<errors><error code=\"1000\" message=\"Invalid server\" status=\"400\" /></errors>", "Plex said: \"Invalid server\"")]
        [TestCase("{\"errors\":[{\"code\":1000,\"message\":\"Invalid parameter\",\"status\":400}]}", "Plex said: \"Invalid parameter\"")]
        [TestCase("<Response code=\"400\" status=\"400\" />", "Plex's account service refused the request (400).")]
        [TestCase("<html><h1>Bad Request</h1></html>", "Plex's account service refused the request (400).")]
        [TestCase("{\"errors\":[]}", "Plex's account service refused the request (400).")]
        [TestCase("[]", "Plex's account service refused the request (400).")]
        [TestCase("", "Plex's account service refused the request (400).")]
        public void a_refusal_says_plexs_reason_when_it_gives_one(string answer, string said)
        {
            Answers((HttpMethod.Put, "/shared_servers/41", HttpStatusCode.BadRequest, answer));

            Subject.Invoking(p => p.UpdateShare("token", "abc", "41", new[] { 1001 })).Should().Throw<MediaServerException>().WithMessage(said);
        }

        [TestCase("<MediaContainer />", true)]
        [TestCase("<MediaContainer><User id=\"6\" username=\"Bob\" email=\"b@example.com\" /></MediaContainer>", false)]
        [TestCase("<MediaContainer><User id=\"5\" username=\"\" email=\"bob\" /></MediaContainer>", false)]
        public void a_second_invite_plex_refuses_waits_unless_the_account_is_already_connected(string users, bool waits)
        {
            Answers((HttpMethod.Get, "/shared_servers", HttpStatusCode.OK, "<MediaContainer />"),
                (HttpMethod.Get, "/owned/pending", HttpStatusCode.OK, "[{\"id\":77,\"invitedId\":5,\"invitedEmail\":\"bob@example.com\",\"machineIdentifier\":\"abc\",\"libraries\":[{\"id\":1001}]}]"),
                (HttpMethod.Get, "/api/users", HttpStatusCode.OK, users),
                (HttpMethod.Post, "/shared_servers", HttpStatusCode.BadRequest, "<Response code=\"400\" status=\"You're already sharing this server with bob. Please edit your existing share.\"/>"));

            var refused = Subject.Invoking(p => p.Invite("token", "abc", "bob", new[] { 1001 }, false)).Should().Throw<MediaServerException>()
                .WithMessage("Plex said: \"You're already sharing this server with bob. Please edit your existing share.\"").Which;
            (refused is AlreadySharedException).Should().Be(waits);
        }

        [Test]
        public void an_invite_waiting_for_someone_connected_is_found_by_their_number_and_brought_up_to_date()
        {
            Answers((HttpMethod.Get, "/shared_servers", HttpStatusCode.OK, "<MediaContainer />"),
                (HttpMethod.Get, "/owned/pending", HttpStatusCode.OK, "[{\"id\":77,\"invitedId\":5,\"invitedEmail\":\"old@example.com\",\"machineIdentifier\":\"abc\",\"libraries\":[{\"id\":1001}]}]"),
                (HttpMethod.Get, "/api/users", HttpStatusCode.OK, "<MediaContainer><User id=\"5\" username=\"Bob\" email=\"bob@example.com\" /></MediaContainer>"),
                (HttpMethod.Put, "/shared_servers/77", HttpStatusCode.OK, ""));

            Subject.EveryShare("token", "abc").Single().Should().BeEquivalentTo(new { Username = "Bob", Email = "old@example.com", Accepted = (DateTime?)null });
            Subject.Invite("token", "abc", "bob", new[] { 1001 }, false).Should().Be("77", "a second invite would be refused");
        }

        [Test]
        public void a_refused_sign_in_still_says_to_sign_in_again()
        {
            Answers((HttpMethod.Get, "/api/v2/user", HttpStatusCode.Unauthorized, "{\"errors\":[{\"message\":\"Invalid token\"}]}"));

            Subject.Invoking(p => p.Account("token")).Should().Throw<MediaServerException>().WithMessage("Plex said: \"Invalid token\" Sign in again.");
        }

        [Test]
        public void the_servers_shares_list_each_accounts_name_and_email()
        {
            Answers((HttpMethod.Get, "/shared_servers", HttpStatusCode.OK,
                "<MediaContainer><SharedServer id=\"41\" username=\"Alice\" email=\"alice@example.com\"><Section id=\"1001\" shared=\"1\" /><Section id=\"1002\" shared=\"0\" /></SharedServer>" +
                "<SharedServer id=\"42\" email=\"new@example.com\" allLibraries=\"1\"><Section id=\"1001\" shared=\"0\" /><Section id=\"1002\" shared=\"0\" /></SharedServer></MediaContainer>"));

            var shares = Subject.Shares("token", "abc");

            shares.Select(s => (s.Id, s.Username, s.Email)).Should().Equal(("41", "Alice", "alice@example.com"), ("42", string.Empty, "new@example.com"));
            shares[0].Libraries.Should().Equal("1001");
            shares[1].Libraries.Should().Equal("1001", "1002");
        }

        [Test]
        public void a_share_says_when_it_was_accepted()
        {
            Answers((HttpMethod.Get, "/shared_servers", HttpStatusCode.OK,
                "<MediaContainer><SharedServer id=\"41\" username=\"alice\" acceptedAt=\"1798594768\" /><SharedServer id=\"42\" username=\"bob\" acceptedAt=\"0\" /><SharedServer id=\"43\" username=\"carol\" acceptedAt=\"\" /></MediaContainer>"));

            Subject.Shares("token", "abc").Select(s => s.Accepted).Should().Equal(new System.DateTime(2026, 12, 30, 1, 39, 28, System.DateTimeKind.Utc), null, null);
        }

        [Test]
        public void a_share_without_a_name_says_whats_known_of_it()
        {
            Answers(
                (HttpMethod.Get, "/shared_servers", HttpStatusCode.OK,
                    "<MediaContainer><SharedServer id=\"41\" username=\"Alice\" userID=\"1\" acceptedAt=\"9\" /><SharedServer id=\"42\" username=\"\" userID=\"2\" acceptedAt=\"9\" />" +
                    "<SharedServer id=\"43\" userID=\"3\" acceptedAt=\"9\" /><SharedServer id=\"44\" /></MediaContainer>"),
                (HttpMethod.Get, "/api/users", HttpStatusCode.OK, "<MediaContainer><User id=\"1\" title=\"Alice\" /><User id=\"2\" title=\"Kids\" username=\"\" email=\"\" home=\"1\" /></MediaContainer>"));

            Subject.Shares("token", "abc").Select(s => s.Unnamed).Should().Equal(null, "Kids", "No name from Plex", "Invite not accepted yet");
        }

        [Test]
        public void names_that_cant_be_read_leave_the_shares_listed()
        {
            Answers(
                (HttpMethod.Get, "/shared_servers", HttpStatusCode.OK, "<MediaContainer><SharedServer id=\"43\" userID=\"3\" acceptedAt=\"9\" /></MediaContainer>"),
                (HttpMethod.Get, "/api/users", HttpStatusCode.OK, "<html>Down for maintenance"));

            Subject.Shares("token", "abc").Single().Unnamed.Should().Be("No name from Plex");
        }

        [Test]
        public void the_account_signed_in_is_read_with_both_its_names()
        {
            Answer("""{"id":7,"username":"boss","email":"boss@example.com","subscription":{"active":true}}""");

            Subject.Account("tok").Should().Be(new PlexAccount("7", "boss", "boss@example.com"));
        }

        [Test]
        public void a_share_the_member_left_is_reported_gone_and_ending_it_again_is_fine()
        {
            Answers((HttpMethod.Put, "/shared_servers/41", HttpStatusCode.NotFound, ""), (HttpMethod.Delete, "/shared_servers/41", HttpStatusCode.NotFound, ""));

            Subject.UpdateShare("token", "abc", "41", new[] { 1001 }).Should().BeFalse();
            Subject.Invoking(t => t.Unshare("token", "abc", "41")).Should().NotThrow();
        }

        [TestCase("<html>Down for maintenance</html>")]
        [TestCase("""{"code":"c"}""")]
        public void an_answer_plex_never_sends_says_so(string content)
        {
            Answer(content);

            var act = () => Subject.CreatePin();

            act.Should().Throw<MediaServerException>().WithMessage(PlexText.AccountsAnsweredOddly);
        }
    }
}
