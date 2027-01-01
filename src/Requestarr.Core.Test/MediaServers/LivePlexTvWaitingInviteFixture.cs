using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NUnit.Framework;
using Requestarr.Core.Test.Framework;
using Requestarr.Test.Common.Categories;

namespace Requestarr.Core.Test.MediaServers
{
    [TestFixture]
    [ManualTest]
    public class LivePlexTvWaitingInviteFixture : CoreTest
    {
        private const string NoAccount = "requestarr-check@example.com";
        private static readonly HttpClient Http = new();
        private string _name;
        private string _email;
        private string _server;

        [Test]
        public void probe()
        {
            _server = PlexTvTestAccounts.DevServerId();
            var user = JsonDocument.Parse(Send("who", HttpMethod.Get, "/api/v2/user", null, PlexTvTestAccounts.MemberToken, quiet: true)).RootElement;
            _name = user.GetProperty("username").GetString();
            _email = user.GetProperty("email").GetString();
            var before = PlexTvTestAccounts.MemberDownloads();
            PlexTvTestAccounts.CleanUp(_server);
            var sections = XDocument.Parse(Send("sections", HttpMethod.Get, $"/api/servers/{_server}", null, quiet: true)).Descendants("Section").Select(s => (string)s.Attribute("id")).ToList();

            try
            {
                foreach (var (who, other, label) in new[] { (_name, _email, "by name"), (_email, _name, "by email"), (NoAccount, NoAccount.ToUpperInvariant(), "no account") })
                {
                    Log($"=== {label}");
                    var id = (string)XDocument.Parse(Invite("first invite", who, sections.Take(1))).Descendants("SharedServer").First().Attribute("id");
                    Lists();
                    Send("change libraries", HttpMethod.Put, $"/api/servers/{_server}/shared_servers/{id}", Body(sections.Take(2)));
                    Lists();
                    Invite("second invite, same words", who, sections.Take(2));
                    Invite("second invite, other words", other, sections.Take(2));
                    Lists();

                    foreach (var invite in PlexTvTestAccounts.Invites())
                    {
                        PlexTvTestAccounts.Accept(invite);
                        Log($"accepted, {invite.Libraries} libraries");
                    }

                    Lists();
                    Send("change libraries after", HttpMethod.Put, $"/api/servers/{_server}/shared_servers/{id}", Body(sections.Take(1)));
                    Invite("invite again after", who, sections.Take(1));
                    Lists();
                    Send("end", HttpMethod.Delete, $"/api/servers/{_server}/shared_servers/{id}", null);
                    Log(PlexTvTestAccounts.CleanUp(_server));
                }
            }
            finally
            {
                Log(PlexTvTestAccounts.CleanUp(_server));
                if (before is { } b)
                {
                    PlexTvTestAccounts.SetMemberDownloads(b);
                }
            }
        }

        private string Body(IEnumerable<string> sections) => $"{{\"server_id\":\"{_server}\",\"shared_server\":{{\"library_section_ids\":[{string.Join(",", sections)}]}}}}";

        private string Invite(string call, string who, IEnumerable<string> sections) =>
            Send(call, HttpMethod.Post, $"/api/servers/{_server}/shared_servers", $"{{\"server_id\":\"{_server}\",\"shared_server\":{{\"library_section_ids\":[{string.Join(",", sections)}],\"invited_email\":\"{who}\"}},\"sharing_settings\":{{\"allowSync\":\"0\"}}}}");

        private void Lists()
        {
            foreach (var s in XDocument.Parse(Send("list", HttpMethod.Get, $"/api/servers/{_server}/shared_servers", null, quiet: true)).Descendants("SharedServer"))
            {
                Log("  shared: " + string.Join(" ", s.Attributes().Where(a => a.Name.LocalName is "id" or "username" or "email" or "userID" or "acceptedAt" or "numLibraries").Select(a => $"{a.Name.LocalName}={Hide(a.Value)}")) + $" sections={s.Descendants("Section").Count(x => (string)x.Attribute("shared") == "1")}");
            }

            foreach (var i in JsonDocument.Parse(Send("pending", HttpMethod.Get, "/api/v2/shared_servers/owned/pending", null, quiet: true, xml: false)).RootElement.EnumerateArray())
            {
                if (i.GetProperty("machineIdentifier").GetString() == _server)
                {
                    Log("  pending: " + Hide(string.Join(" ", i.EnumerateObject().Where(p => p.Name is "id" or "invitedId" or "invitedEmail" or "ownerId" or "inviteToken" == false && p.Name.StartsWith("invited")).Select(p => $"{p.Name}={p.Value}"))) + $" libraries={i.GetProperty("libraries").GetArrayLength()}");
                }
            }
        }

        private string Send(string call, HttpMethod method, string path, string body, string token = null, bool quiet = false, bool? xml = null)
        {
            using var request = new HttpRequestMessage(method, PlexTvTestAccounts.PlexTvAddress + path);
            request.Headers.Add("X-Plex-Client-Identifier", PlexTvTestAccounts.ClientId);
            request.Headers.Add("X-Plex-Product", PlexTvTestAccounts.Product);
            request.Headers.Add("Accept", xml ?? !path.Contains("/v2/") ? "application/xml" : "application/json");
            request.Headers.Add("X-Plex-Token", token ?? PlexTvTestAccounts.OwnerToken);
            request.Content = body == null ? null : new StringContent(body, Encoding.UTF8, "application/json");
            using var answer = Http.Send(request);
            var text = answer.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!quiet || !answer.IsSuccessStatusCode)
            {
                Log($"{call}: HTTP {(int)answer.StatusCode} {answer.Content.Headers.ContentType?.MediaType} {(answer.IsSuccessStatusCode ? text.Length + " chars" : Hide(text))}");
            }

            return text;
        }

        private string Hide(string text)
        {
            text = _email == null ? "(hidden)" : text.Replace(_email, "{email}", StringComparison.OrdinalIgnoreCase).Replace(_name, "{name}", StringComparison.OrdinalIgnoreCase);
            return Regex.Replace(text, @"[^\s@<>""']+@[^\s@<>""']+", "{other email}");
        }

        private static void Log(string line) => TestContext.Progress.WriteLine("[waiting] " + line);
    }
}
