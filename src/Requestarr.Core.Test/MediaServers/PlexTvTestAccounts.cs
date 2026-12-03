using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Xml.Linq;

namespace Requestarr.Core.Test.MediaServers
{
    // The live plex.tv checks' two throwaway Plex accounts (docker\dev.ps1 plex-sign-in): the test server owner, whose
    // account claims the dev stack's test Plex, and the test member it's shared with. Their tokens come from the
    // environment (docker/secrets.env, loaded for the live checks) and are never logged, nor are the accounts' names.
    // The member's side is read as their Plex apps read it: their invites and the servers they can use, through plex.tv,
    // and the libraries the dev stack's test Plex shows them.
    public static class PlexTvTestAccounts
    {
        public const string DevServerName = "Requestarr Dev test Plex";
        public const string PlexTvAddress = "https://plex.tv";
        public const string Product = "Requestarr automated checks";

        // How often a call plex.tv asked to slow down is tried in all, and how long it waits when plex.tv doesn't say.
        private const int TooManyTries = 4;
        private static readonly TimeSpan TooManyWait = TimeSpan.FromSeconds(30);

        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

        public static string OwnerToken => Environment.GetEnvironmentVariable("PLEX_TEST_OWNER_TOKEN");

        public static string MemberToken => Environment.GetEnvironmentVariable("PLEX_TEST_MEMBER_TOKEN");

        public static string ClientId => Environment.GetEnvironmentVariable("PLEX_TEST_CLIENT_ID") is { Length: > 0 } id ? id : "requestarr-checks";

        public static string DevPlexUrl => $"http://localhost:{Environment.GetEnvironmentVariable("DEV_PLEX_TEST_PORT") ?? "33400"}";

        // Why the plex.tv checks can't run, or null.
        public static string NotReady() =>
            string.IsNullOrWhiteSpace(OwnerToken) || string.IsNullOrWhiteSpace(MemberToken)
                ? "the Plex test accounts aren't signed in (docker\\dev.ps1 -Stack dev plex-sign-in)"
                : null;

        // The member's Plex account: its username and email.
        public static (string Username, string Email) Member()
        {
            var user = JsonDocument.Parse(Send(HttpMethod.Get, PlexTvAddress + "/api/v2/user", MemberToken)).RootElement;
            return (user.GetProperty("username").GetString(), user.GetProperty("email").GetString());
        }

        // The dev stack's test Plex, as the owner's account lists it: the one online when an older copy is listed too.
        public static string DevServerId() =>
            Resources(OwnerToken)
                .Where(r => r.GetProperty("name").GetString() == DevServerName && r.GetProperty("owned").GetBoolean())
                .OrderByDescending(r => r.TryGetProperty("presence", out var presence) && presence.ValueKind == JsonValueKind.True)
                .Select(r => r.GetProperty("clientIdentifier").GetString())
                .FirstOrDefault();

        // The invites waiting for the member to the dev stack's test Plex, as Plex shows them to the member.
        public static IReadOnlyList<PlexTvInvite> Invites() =>
            XDocument.Parse(Send(HttpMethod.Get, PlexTvAddress + "/api/invites/requests", MemberToken, xml: true)).Descendants("Invite")
                .Select(i => new PlexTvInvite((string)i.Attribute("id"), (string)i.Attribute("friend"), (string)i.Attribute("server"), (string)i.Attribute("home"), LibrariesOf(i)))
                .Where(i => i.Libraries != null)
                .ToList();

        // How many libraries of the dev stack's test Plex the invite shares; null when it's not to that server.
        private static int? LibrariesOf(XElement invite) =>
            invite.Elements("Server").Where(s => (string)s.Attribute("name") == DevServerName).Select(s => (int?)s.Attribute("numLibraries")).FirstOrDefault();

        public static void Accept(PlexTvInvite invite) => Send(HttpMethod.Put, InviteAddress(invite), MemberToken, xml: true);

        private static void Decline(PlexTvInvite invite) => Send(HttpMethod.Delete, InviteAddress(invite), MemberToken, xml: true, missingIsFine: true);

        // The libraries the dev stack's test Plex shows the member: none unless plex.tv lists the server among theirs.
        public static IReadOnlyList<string> MemberLibraries(string serverId)
        {
            var server = Resources(MemberToken).FirstOrDefault(r => r.GetProperty("clientIdentifier").GetString() == serverId);

            if (server.ValueKind == JsonValueKind.Undefined || !server.TryGetProperty("accessToken", out var access) || access.GetString() is not { Length: > 0 } token)
            {
                return Array.Empty<string>();
            }

            return XDocument.Parse(Send(HttpMethod.Get, DevPlexUrl + "/library/sections", token, xml: true)).Descendants("Directory")
                .Select(d => (string)d.Attribute("title"))
                .ToList();
        }

        // Every share of the dev stack's test Plex ended (only the checks share it), every invite to it declined, and the
        // member no longer the owner's Plex friend: both accounts as they were before the check. Says what it ended, for the log.
        public static string CleanUp(string serverId)
        {
            // The invites first: once a share is ended its invite may no longer name the server.
            var invites = Invites();
            foreach (var invite in invites)
            {
                Decline(invite);
            }

            var shares = Shares(serverId);
            foreach (var share in shares)
            {
                Send(HttpMethod.Delete, $"{PlexTvAddress}/api/servers/{serverId}/shared_servers/{(string)share.Attribute("id")}", OwnerToken, xml: true, missingIsFine: true);
            }

            var (username, email) = Member();
            var friend = XDocument.Parse(Send(HttpMethod.Get, PlexTvAddress + "/api/users", OwnerToken, xml: true)).Descendants("User")
                .Where(u => Is(u, "username", username) || Is(u, "email", email))
                .Select(u => (string)u.Attribute("id"))
                .FirstOrDefault();
            if (friend != null)
            {
                Send(HttpMethod.Delete, $"{PlexTvAddress}/api/friends/{friend}", OwnerToken, xml: true, missingIsFine: true);
            }

            return $"plex.tv: {shares.Count} shares ended, {invites.Count} invites declined, {(friend != null ? "the accounts no longer friends" : "the accounts weren't friends")}";
        }

        // The dev stack's test Plex's shares, as the owner's account lists them.
        private static List<XElement> Shares(string serverId) =>
            XDocument.Parse(Send(HttpMethod.Get, $"{PlexTvAddress}/api/servers/{serverId}/shared_servers", OwnerToken, xml: true)).Descendants("SharedServer").ToList();

        // The libraries plex.tv lists the owner's share of the test Plex with.
        public static IReadOnlyList<string> SharedOnPlexTv(string serverId) =>
            Shares(serverId).SelectMany(s => s.Descendants("Section")).Where(s => (string)s.Attribute("shared") == "1").Select(s => (string)s.Attribute("title")).ToList();

        // The servers plex.tv lists for the account.
        private static IEnumerable<JsonElement> Resources(string token) =>
            JsonDocument.Parse(Send(HttpMethod.Get, PlexTvAddress + "/api/v2/resources?includeHttps=1", token)).RootElement.EnumerateArray();

        private static string InviteAddress(PlexTvInvite invite) =>
            $"{PlexTvAddress}/api/invites/requests/{invite.Id}?friend={invite.Friend}&server={invite.Server}&home={invite.Home}";

        private static bool Is(XElement user, string attribute, string value) =>
            !string.IsNullOrEmpty(value) && string.Equals((string)user.Attribute(attribute), value, StringComparison.OrdinalIgnoreCase);

        // plex.tv (or the test Plex) as Plex's own apps call it. Asked to slow down, it waits as long as plex.tv says (or
        // TooManyWait) and asks again, a few times. An answer that isn't a success says which call and its status, never
        // what came back (it can hold the account's details).
        private static string Send(HttpMethod method, string address, string token, bool xml = false, bool missingIsFine = false)
        {
            using var answer = SendPolitely(() =>
            {
                var request = new HttpRequestMessage(method, address);
                request.Headers.Add("X-Plex-Token", token);
                request.Headers.Add("X-Plex-Client-Identifier", ClientId);
                request.Headers.Add("X-Plex-Product", Product);
                request.Headers.Add("Accept", xml ? "application/xml" : "application/json");
                return request;
            });

            if (!answer.IsSuccessStatusCode && !(missingIsFine && answer.StatusCode == HttpStatusCode.NotFound))
            {
                throw new InvalidOperationException($"{method} {new Uri(address).AbsolutePath} answered HTTP {(int)answer.StatusCode}");
            }

            return answer.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        }

        private static HttpResponseMessage SendPolitely(Func<HttpRequestMessage> request)
        {
            for (var tries = 1; ; tries++)
            {
                using var sent = request();
                var answer = Http.Send(sent);
                if (answer.StatusCode != HttpStatusCode.TooManyRequests || tries == TooManyTries)
                {
                    return answer;
                }

                var wait = answer.Headers.RetryAfter?.Delta ?? TooManyWait;
                answer.Dispose();
                Thread.Sleep(wait);
            }
        }
    }

    // An invite waiting for the member, as plex.tv lists it; Libraries: how many it shares of the dev stack's test Plex.
    public sealed record PlexTvInvite(string Id, string Friend, string Server, string Home, int? Libraries);
}
