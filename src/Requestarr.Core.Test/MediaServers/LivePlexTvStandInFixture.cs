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
using Requestarr.Core.Test.Framework;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.MediaServers
{
    // Live: the dev stack's plex.tv stand-in (docker/plex-tv-stand-in.py) still answers like real plex.tv, so the fast
    // checks that use it prove something. Each call Requestarr makes to plex.tv is made to both, as the test server owner
    // on real plex.tv (PlexTvTestAccounts) and signed in at the stand-in, both about the dev stack's test Plex: signing
    // in, the server list, the server's libraries, its shares, and inviting the test member, updating and ending the
    // share, then updating and ending it again once it's gone. Every field the stand-in answers with must be in real
    // plex.tv's answer, of the same kind, and both must answer each call alike (a success, or the same refusal). Only
    // the names of fields are logged, never values. At the end the share is ended on both. Never runs in CI
    // (ManualTest). Needs the dev stack up, its test Plex claimed by the test server owner.
    [TestFixture]
    [ManualTest]
    public class LivePlexTvStandInFixture : CoreTest
    {
        private static readonly HttpClient StandIn = new() { BaseAddress = new Uri($"http://localhost:{Environment.GetEnvironmentVariable("DEV_PLEX_TV_TEST_PORT") ?? "33401"}") };

        private readonly List<string> _differences = new();

        [Test]
        public async Task the_stand_in_answers_like_plex_tv()
        {
            if (PlexTvTestAccounts.NotReady() is { } why)
            {
                Assert.Ignore(why);
            }

            if (!await LivePlexSharingFixture.StandInReadyAsync(StandIn))
            {
                Assert.Ignore("the dev stack's plex.tv stand-in isn't up (docker\\dev.ps1 -Stack dev up)");
            }

            var serverId = PlexTvTestAccounts.DevServerId();
            if (serverId == null)
            {
                Assert.Ignore("the dev stack's test Plex isn't claimed by the test server owner (docker\\dev.ps1 -Stack dev up)");
            }

            UseRealHttp();
            var real = new Side("plex.tv", PlexTvTestAccounts.PlexTvAddress, PlexTvTestAccounts.OwnerToken);
            var standIn = new Side("the stand-in", StandIn.BaseAddress.ToString().TrimEnd('/'), LivePlexSharingFixture.SignInAtStandIn(Mocker, StandIn, out _));

            try
            {
                Compare(real, standIn, serverId);
            }
            finally
            {
                var (shares, invites, friend) = PlexTvTestAccounts.CleanUp(serverId);
                using (await StandIn.DeleteAsync("/stand-in/shares"))
                {
                }

                TestContext.Progress.WriteLine($"[cleanup] plex.tv: {shares} shares ended, {invites} invites declined, {(friend ? "the accounts no longer friends" : "the accounts weren't friends")}; the stand-in's shares ended");
            }

            _differences.Should().BeEmpty("the stand-in answers every call Requestarr makes as plex.tv does");
        }

        private void Compare(Side real, Side standIn, string serverId)
        {
            var member = PlexTvTestAccounts.Member().Username;
            var pins = Both(real, standIn, "create a sign-in", HttpMethod.Post, _ => "/api/v2/pins?strong=true", token: false);
            Both(real, standIn, "read the sign-in", HttpMethod.Get, side => $"/api/v2/pins/{JsonDocument.Parse(side == real ? pins.Real : pins.StandIn).RootElement.GetProperty("id")}", token: false);
            Both(real, standIn, "list the servers", HttpMethod.Get, _ => "/api/v2/resources?includeHttps=1");
            var servers = Both(real, standIn, "the server's libraries", HttpMethod.Get, _ => $"/api/servers/{serverId}", xml: true);
            Both(real, standIn, "its shares, none yet", HttpMethod.Get, _ => $"/api/servers/{serverId}/shared_servers", xml: true);

            var movies = new Dictionary<Side, string> { [real] = MoviesId(servers.Real), [standIn] = MoviesId(servers.StandIn) };
            var invite = (Func<Side, string>)(side => $"{{\"server_id\":\"{serverId}\",\"shared_server\":{{\"library_section_ids\":[{movies[side]}],\"invited_email\":\"{member}\"}},\"sharing_settings\":{{}}}}");
            var invited = Both(real, standIn, "invite the test member", HttpMethod.Post, _ => $"/api/servers/{serverId}/shared_servers", xml: true, body: invite);
            var listed = Both(real, standIn, "its shares, the invite", HttpMethod.Get, _ => $"/api/servers/{serverId}/shared_servers", xml: true);
            Log($"the invite's answer names the share: plex.tv {Names(invited.Real)}, the stand-in {Names(invited.StandIn)}");

            var share = new Dictionary<Side, string> { [real] = ShareId(listed.Real), [standIn] = ShareId(listed.StandIn) };
            var update = (Func<Side, string>)(side => $"{{\"server_id\":\"{serverId}\",\"shared_server\":{{\"library_section_ids\":[{movies[side]}]}}}}");
            Both(real, standIn, "update the share", HttpMethod.Put, side => $"/api/servers/{serverId}/shared_servers/{share[side]}", xml: true, body: update);
            Both(real, standIn, "end the share", HttpMethod.Delete, side => $"/api/servers/{serverId}/shared_servers/{share[side]}", xml: true);
            Both(real, standIn, "update the share once it's gone", HttpMethod.Put, side => $"/api/servers/{serverId}/shared_servers/{share[side]}", xml: true, body: update);
            Both(real, standIn, "end the share once it's gone", HttpMethod.Delete, side => $"/api/servers/{serverId}/shared_servers/{share[side]}", xml: true);
        }

        // One call to both sides; its answers' fields compared and logged. The answers, for the next calls.
        private (string Real, string StandIn) Both(Side real, Side standIn, string call, HttpMethod method, Func<Side, string> path, bool xml = false, bool token = true, Func<Side, string> body = null)
        {
            var (realStatus, realAnswer) = real.Send(method, path(real), xml, token, body?.Invoke(real));
            var (standInStatus, standInAnswer) = standIn.Send(method, path(standIn), xml, token, body?.Invoke(standIn));
            var missing = Fields(standInAnswer).Except(Fields(realAnswer)).ToList();
            var alike = (realStatus / 100 == 2 && standInStatus / 100 == 2) || realStatus == standInStatus;

            if (!alike)
            {
                _differences.Add($"{call}: plex.tv answered HTTP {realStatus}, the stand-in {standInStatus}");
            }

            if (missing.Count > 0)
            {
                _differences.Add($"{call}: the stand-in answers with fields plex.tv doesn't: {string.Join(", ", missing)}");
            }

            Log($"{call}: plex.tv HTTP {realStatus}, the stand-in HTTP {standInStatus}; {(alike && missing.Count == 0 ? "alike" : "DIFFERENT")} ({Fields(standInAnswer).Count} of the stand-in's fields, {Fields(realAnswer).Count} of plex.tv's)");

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

        private static string ShareId(string shares) =>
            (string)XDocument.Parse(shares).Descendants("SharedServer").Last().Attribute("id");

        // For the log: the element names and whether one carries an id.
        private static string Names(string answer)
        {
            var fields = Fields(answer);
            return fields.Count == 0 ? "nothing" : string.Join(" ", fields.Where(f => !f.Contains('@') || f.EndsWith("@id")));
        }

        private static void Log(string line) => TestContext.Progress.WriteLine("[compare] " + line);

        private sealed class Side
        {
            private readonly string _address;
            private readonly string _token;

            public Side(string name, string address, string token)
            {
                Name = name;
                _address = address;
                _token = token;
            }

            public string Name { get; }

            // The call as PlexTv makes it; the status and the answer (null when it's empty).
            public (int Status, string Answer) Send(HttpMethod method, string path, bool xml, bool token, string body)
            {
                using var request = new HttpRequestMessage(method, _address + path);
                request.Headers.Add("X-Plex-Client-Identifier", PlexTvTestAccounts.ClientId);
                request.Headers.Add("X-Plex-Product", "Requestarr automated checks");
                request.Headers.Add("Accept", xml ? "application/xml" : "application/json");
                if (token)
                {
                    request.Headers.Add("X-Plex-Token", _token);
                }

                if (body != null)
                {
                    request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                }

                using var http = new HttpClient();
                using var answer = http.Send(request);
                return ((int)answer.StatusCode, answer.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            }
        }
    }
}
