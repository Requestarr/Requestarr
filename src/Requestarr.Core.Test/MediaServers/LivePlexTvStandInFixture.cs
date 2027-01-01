using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Framework;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.MediaServers
{
    // Live: the dev stack's plex.tv stand-in (docker/plex-tv-stand-in.py) still answers like real plex.tv, so the fast
    // checks that use it prove something. Each call Requestarr makes to plex.tv is made to both, as the test server owner
    // on real plex.tv (PlexTvTestAccounts) and signed in at the stand-in, both about the dev stack's test Plex: signing
    // in, the server list, the server's libraries, its shares, and inviting the test member, changing whether they may
    // download, updating and ending the share, then updating and ending it again once it's gone; and inviting an email
    // with no account, which waits, changing its libraries and downloads and ending it. Inviting either again is refused,
    // in the words Requestarr knows that by. Every field the stand-in answers with must be in real
    // plex.tv's answer, of the same kind, and both must answer each call alike (a success, or the same refusal). Only
    // the names of fields are logged, never values. At the end the share is ended on both. Never runs in CI
    // (ManualTest). Needs the dev stack up, its test Plex claimed by the test server owner.
    [TestFixture]
    [ManualTest]
    public class LivePlexTvStandInFixture : CoreTest
    {
        // An address nobody has (example.com is kept for that), so its invite only ever waits.
        private const string NoAccount = "requestarr-check@example.com";

        // The dev stack's stand-in already shares with the test member by their own name, and invites nobody twice.
        private const string StandInMember = "automated-check-member";

        private const string SettingsPath = "/api/v2/sharing_settings";

        private readonly List<string> _differences = new();

        // The share this check made at the stand-in, ended at the end: the dev stack's test member keeps their own.
        private string _standInShare;

        [Test]
        public async Task the_stand_in_answers_like_plex_tv()
        {
            if (PlexTvTestAccounts.NotReady() is { } why)
            {
                Assert.Ignore(why);
            }

            if (!await LivePlexSharingFixture.StandInReadyAsync())
            {
                Assert.Ignore("the dev stack's plex.tv stand-in isn't up (docker\\dev.ps1 -Stack dev up)");
            }

            var serverId = PlexTvTestAccounts.DevServerId();
            if (serverId == null)
            {
                Assert.Ignore("the dev stack's test Plex isn't claimed by the test server owner (docker\\dev.ps1 -Stack dev up)");
            }

            UseRealHttp();
            var downloadsBefore = PlexTvTestAccounts.MemberDownloads();
            var real = new Side(PlexTvTestAccounts.PlexTvAddress, PlexTvTestAccounts.OwnerToken);
            var standIn = new Side(LivePlexSharingFixture.StandIn.BaseAddress.ToString().TrimEnd('/'), LivePlexSharingFixture.SignInAtStandIn(Mocker, out _));

            try
            {
                Compare(real, standIn, serverId);
            }
            finally
            {
                var endedOnPlexTv = PlexTvTestAccounts.CleanUp(serverId);
                if (downloadsBefore is { } before)
                {
                    PlexTvTestAccounts.SetMemberDownloads(before);
                }

                await LivePlexSharingFixture.EndStandInSharesAsync("username", NoAccount);
                if (_standInShare != null)
                {
                    await LivePlexSharingFixture.EndStandInSharesAsync("id", _standInShare);
                }

                TestContext.Progress.WriteLine($"[cleanup] {endedOnPlexTv}; {(_standInShare == null ? "no share made at the stand-in" : "the check's share at the stand-in ended")}");
            }

            _differences.Should().BeEmpty("the stand-in answers every call Requestarr makes as plex.tv does");
        }

        private void Compare(Side real, Side standIn, string serverId)
        {
            var member = PlexTvTestAccounts.MemberUsername();
            var pins = Both(real, standIn, "create a sign-in", HttpMethod.Post, _ => "/api/v2/pins?strong=true", token: false);
            Both(real, standIn, "read the sign-in", HttpMethod.Get, side => $"/api/v2/pins/{JsonDocument.Parse(side == real ? pins.Real : pins.StandIn).RootElement.GetProperty("id")}", token: false);
            Both(real, standIn, "the account signed in", HttpMethod.Get, _ => "/api/v2/user");
            Both(real, standIn, "the names of its users", HttpMethod.Get, _ => "/api/users", xml: true);
            Both(real, standIn, "list the servers", HttpMethod.Get, _ => "/api/v2/resources?includeHttps=1");
            var servers = Both(real, standIn, "the server's libraries", HttpMethod.Get, _ => $"/api/servers/{serverId}", xml: true);
            var sharesPath = $"/api/servers/{serverId}/shared_servers";

            // Only the answers are compared here: the stand-in may already share the test Plex with the dev stack's test member.
            Both(real, standIn, "its shares, before the invite", HttpMethod.Get, _ => sharesPath, xml: true, fields: false);

            var movies = new Dictionary<Side, string> { [real] = MoviesId(servers.Real), [standIn] = MoviesId(servers.StandIn) };
            var invite = (Func<Side, string, string>)((side, who) => $"{{\"server_id\":\"{serverId}\",\"shared_server\":{{\"library_section_ids\":[{movies[side]}],\"invited_email\":\"{who}\"}},\"sharing_settings\":{{\"allowSync\":\"0\"}}}}");
            var members = new Dictionary<Side, string> { [real] = member, [standIn] = StandInMember };
            var invited = Both(real, standIn, "invite the test member", HttpMethod.Post, _ => sharesPath, xml: true, body: side => invite(side, members[side]));
            InvitedAgain(real, standIn, "invite the test member again", sharesPath, side => invite(side, members[side]));
            var listed = Both(real, standIn, "its shares, the invite", HttpMethod.Get, _ => sharesPath, xml: true);
            Log($"the invite's answer names the share: plex.tv {Names(invited.Real)}, the stand-in {Names(invited.StandIn)}");

            var share = new Dictionary<Side, string> { [real] = ShareId(listed.Real), [standIn] = ShareId(listed.StandIn) };
            _standInShare = share[standIn];
            var sharePath = (Func<Side, string>)(side => $"{sharesPath}/{share[side]}");
            var account = new Dictionary<Side, string> { [real] = AccountId(listed.Real), [standIn] = AccountId(listed.StandIn) };
            Both(real, standIn, "allow the member's downloads", HttpMethod.Post, _ => SettingsPath, body: side => $"{{\"invitedId\":{account[side]},\"settings\":{{\"allowSync\":true}}}}");
            var update = (Func<Side, string>)(side => $"{{\"server_id\":\"{serverId}\",\"shared_server\":{{\"library_section_ids\":[{movies[side]}]}}}}");
            Both(real, standIn, "update the share", HttpMethod.Put, sharePath, xml: true, body: update);
            Both(real, standIn, "end the share", HttpMethod.Delete, sharePath, xml: true);
            Both(real, standIn, "update the share once it's gone", HttpMethod.Put, sharePath, xml: true, body: update);
            Both(real, standIn, "end the share once it's gone", HttpMethod.Delete, sharePath, xml: true);

            var waiting = Both(real, standIn, "invite an email with no account", HttpMethod.Post, _ => sharesPath, xml: true, body: side => invite(side, NoAccount));
            Both(real, standIn, "the invites waiting", HttpMethod.Get, _ => "/api/v2/shared_servers/owned/pending");
            Both(real, standIn, "allow the invited email's downloads", HttpMethod.Post, _ => SettingsPath, body: _ => $"{{\"invitedEmail\":\"{NoAccount}\",\"settings\":{{\"allowSync\":true}}}}");
            var connected = XDocument.Parse(real.Send(HttpMethod.Get, "/api/users", true, true, null).Answer).Descendants("User")
                .SelectMany(u => new[] { (string)u.Attribute("username"), (string)u.Attribute("email") })
                .ToList();
            Log($"connected to the owner on plex.tv: the test member: {connected.Contains(member)}, the email whose invite waits: {connected.Contains(NoAccount)}");
            connected.Should().Contain(member).And.NotContain(NoAccount, "that's how Requestarr tells an invite that waits from a refusal");
            InvitedAgain(real, standIn, "invite the email again", sharesPath, side => invite(side, NoAccount));
            var invites = new Dictionary<Side, string> { [real] = ShareId(waiting.Real), [standIn] = ShareId(waiting.StandIn) };
            Both(real, standIn, "update the waiting invite", HttpMethod.Put, side => $"{sharesPath}/{invites[side]}", xml: true, body: update);
            Both(real, standIn, "end the waiting invite", HttpMethod.Delete, side => $"{sharesPath}/{invites[side]}", xml: true);
        }

        private void InvitedAgain(Side real, Side standIn, string call, string sharesPath, Func<Side, string> invite)
        {
            var refused = Both(real, standIn, call, HttpMethod.Post, _ => sharesPath, xml: true, body: invite);
            var known = new[] { refused.Real, refused.StandIn }.Select(r => PlexRefusal.IsAlreadyShared(PlexRefusal.ReasonIn(r))).ToList();
            Log($"{call}: refused as already shared by plex.tv: {known[0]}, by the stand-in: {known[1]}");
            known.Should().AllBeEquivalentTo(true);
        }

        // One call to both sides; its answers (and, unless fields is false, their fields) compared and logged. The
        // answers, for the next calls.
        private (string Real, string StandIn) Both(Side real, Side standIn, string call, HttpMethod method, Func<Side, string> path, bool xml = false, bool token = true, Func<Side, string> body = null, bool fields = true)
        {
            var (realStatus, realAnswer) = real.Send(method, path(real), xml, token, body?.Invoke(real));
            var (standInStatus, standInAnswer) = standIn.Send(method, path(standIn), xml, token, body?.Invoke(standIn));
            var realFields = Fields(realAnswer);
            var standInFields = Fields(standInAnswer);
            var missing = fields ? standInFields.Except(realFields).ToList() : new List<string>();
            var alike = (realStatus / 100 == 2 && standInStatus / 100 == 2) || realStatus == standInStatus;

            if (!alike)
            {
                _differences.Add($"{call}: plex.tv answered HTTP {realStatus}, the stand-in {standInStatus}");
            }

            if (missing.Count > 0)
            {
                _differences.Add($"{call}: the stand-in answers with fields plex.tv doesn't: {string.Join(", ", missing)}");
            }

            Log($"{call}: plex.tv HTTP {realStatus}, the stand-in HTTP {standInStatus}; {(alike && missing.Count == 0 ? "alike" : "DIFFERENT")} ({standInFields.Count} of the stand-in's fields, {realFields.Count} of plex.tv's)");

            return (realAnswer, standInAnswer);
        }

        // An answer's fields with their kinds, as paths ("[].connections[].uri:String", "MediaContainer/Server/Section@key").
        // An empty or null value says nothing about its kind.
        private static HashSet<string> Fields(string answer)
        {
            var fields = new HashSet<string>();
            var text = (answer ?? string.Empty).Trim();

            if (text.StartsWith('<'))
            {
                try
                {
                    AddFields(XDocument.Parse(text).Root, string.Empty, fields);
                }
                catch (XmlException)
                {
                    fields.Add("(not XML)");
                }
            }
            else if (text.StartsWith('{') || text.StartsWith('['))
            {
                AddFields(JsonDocument.Parse(text).RootElement, string.Empty, fields);
            }

            return fields;
        }

        private static void AddFields(XElement element, string path, HashSet<string> fields)
        {
            var here = path + "/" + element.Name.LocalName;
            fields.Add(here);
            fields.UnionWith(element.Attributes().Select(a => here + "@" + a.Name.LocalName));

            foreach (var child in element.Elements())
            {
                AddFields(child, here, fields);
            }
        }

        private static void AddFields(JsonElement element, string path, HashSet<string> fields)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var property in element.EnumerateObject())
                    {
                        AddFields(property.Value, path + "." + property.Name, fields);
                    }

                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                    {
                        AddFields(item, path + "[]", fields);
                    }

                    break;
                case JsonValueKind.Null:
                    fields.Add(path);
                    break;
                default:
                    fields.Add(path);
                    fields.Add(path + ":" + (element.ValueKind is JsonValueKind.True or JsonValueKind.False ? "Boolean" : element.ValueKind.ToString()));
                    break;
            }
        }

        private static string MoviesId(string server) =>
            (string)XDocument.Parse(server).Descendants("Section").First(s => (string)s.Attribute("title") == "Movies").Attribute("id");

        // The newest share: the invite just made (the stand-in may also hold the dev stack's test member's, made earlier).
        private static string ShareId(string shares) =>
            (string)XDocument.Parse(shares).Descendants("SharedServer").Last().Attribute("id");

        private static string AccountId(string shares) =>
            (string)XDocument.Parse(shares).Descendants("SharedServer").Last().Attribute("userID");

        // For the log: the element names and whether one carries an id.
        private static string Names(string answer)
        {
            var fields = Fields(answer);
            return fields.Count == 0 ? "nothing" : string.Join(" ", fields.Where(f => !f.Contains('@') || f.EndsWith("@id")));
        }

        private static void Log(string line) => TestContext.Progress.WriteLine("[compare] " + line);

        private sealed class Side
        {
            private static readonly HttpClient Http = new();

            private readonly string _address;
            private readonly string _token;

            public Side(string address, string token)
            {
                _address = address;
                _token = token;
            }

            // The call as PlexTv makes it; the status and the answer (null when it's empty).
            public (int Status, string Answer) Send(HttpMethod method, string path, bool xml, bool token, string body)
            {
                using var request = new HttpRequestMessage(method, _address + path);
                request.Headers.Add("X-Plex-Client-Identifier", PlexTvTestAccounts.ClientId);
                request.Headers.Add("X-Plex-Product", PlexTvTestAccounts.Product);
                request.Headers.Add("Accept", xml ? "application/xml" : "application/json");
                if (token)
                {
                    request.Headers.Add("X-Plex-Token", _token);
                }

                if (body != null)
                {
                    request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                }

                using var answer = Http.Send(request);
                return ((int)answer.StatusCode, answer.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            }
        }
    }
}
