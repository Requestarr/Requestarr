using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Xml;
using System.Xml.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Configuration;

namespace Requestarr.Core.MediaServers
{
    // A Plex sign-in waiting for the admin to finish it in their browser.
    public record PlexPin(int Id, string Code);

    // One of the admin's own Plex servers, as Plex's account service lists it. Address: where Requestarr should reach it.
    public record PlexServerChoice(string Id, string Name, string Address);

    // A Plex account: its ID, username and email.
    public record PlexAccount(string Id, string Username, string Email);

    // Plex's account service (plex.tv), which signs the admin in and knows their servers: the calls Plex's own sign-in uses
    // for apps (a PIN the admin approves in their browser, as Sonarr's PlexTvService and Overseerr do). Its address can be
    // changed only by the server's environment (REQUESTARR_PLEX_TV_URL, REQUESTARR_PLEX_SIGN_IN_URL), so the dev stack's
    // stand-in can play it; everywhere else it is Plex's.
    public interface IPlexTv
    {
        PlexPin CreatePin();
        string SignInUrl(PlexPin pin, string callbackUrl);

        // The token once the admin finished signing in; null until then.
        string TokenFor(int pinId);
        IReadOnlyList<PlexServerChoice> Servers(string token);

        // The account signed in.
        PlexAccount Account(string token);

        // Whether the signed-in account has Plex Pass now.
        bool HasPlexPass(string token);

        // The server's libraries as plex.tv numbers them for sharing, by the server's own key for each.
        IReadOnlyDictionary<string, int> SectionIds(string token, string serverId);

        // Invites the Plex account (username or email) to these libraries, allowed to download from them or not; the
        // share's id. One it's already shared with keeps the setting it has.
        string Invite(string token, string serverId, string username, IReadOnlyCollection<int> sectionIds, bool downloads);

        // Shares exactly these libraries on an existing share; false when the share is gone (the member left it).
        bool UpdateShare(string token, string serverId, string shareId, IReadOnlyCollection<int> sectionIds);

        void Unshare(string token, string serverId, string shareId);

        // Every account the server is shared with, invites not yet accepted included.
        IReadOnlyList<MediaServerShare> Shares(string token, string serverId);

        // The same, failing when plex.tv won't say which invites wait, where Shares lists everyone else.
        IReadOnlyList<MediaServerShare> EveryShare(string token, string serverId);

        // Whether the share's account may download. Plex keeps one such setting for a person, whichever of the owner's
        // servers they use.
        void SetDownloads(string token, MediaServerShare share, bool allowed);
    }

    public class PlexTv : IPlexTv
    {
        public const string AddressVariable = "REQUESTARR_PLEX_TV_URL";
        public const string SignInAddressVariable = "REQUESTARR_PLEX_SIGN_IN_URL";
        private const string PlexAddress = "https://plex.tv";
        private const string PlexSignInAddress = "https://app.plex.tv";
        private const string Product = "Requestarr";

        // The sharing calls answer in XML whatever is asked for; asking for it keeps that plain.
        private static readonly HttpAccept Xml = new("application/xml");

        private readonly IHttpClient _http;
        private readonly IConfigService _config;

        public PlexTv(IHttpClient http, IConfigService config)
        {
            _http = http;
            _config = config;
        }

        public Func<string, string> Variable { get; set; } = Environment.GetEnvironmentVariable;

        public PlexPin CreatePin()
        {
            var request = Builder("api/v2/pins").AddQueryParam("strong", "true").Post().Build();
            return Read(request, pin => new PlexPin(pin.Value<int?>("id") ?? throw new FormatException("no PIN"), (string)pin["code"]));
        }

        // Plex's own sign-in page for apps, which sends the browser back to callbackUrl once the admin approves.
        public string SignInUrl(PlexPin pin, string callbackUrl) =>
            $"{Address(SignInAddressVariable, PlexSignInAddress)}/auth#?clientID={Uri.EscapeDataString(_config.PlexClientIdentifier)}" +
            $"&code={Uri.EscapeDataString(pin.Code)}&forwardUrl={Uri.EscapeDataString(callbackUrl ?? string.Empty)}" +
            $"&context%5Bdevice%5D%5Bproduct%5D={Product}";

        public string TokenFor(int pinId)
        {
            var token = Read(Builder($"api/v2/pins/{pinId}").Build(), pin => (string)pin["authToken"]);

            return string.IsNullOrWhiteSpace(token) ? null : token;
        }

        // Only servers the admin owns: Plex lets only a server's owner share it.
        public IReadOnlyList<PlexServerChoice> Servers(string token)
        {
            var request = Builder("api/v2/resources", token).AddQueryParam("includeHttps", 1).Build();
            return Read(request, resources => resources
                .Where(r => (bool?)r["owned"] == true && ((string)r["provides"] ?? string.Empty).Split(',').Contains("server"))
                .Select(r => new PlexServerChoice((string)r["clientIdentifier"], (string)r["name"], AddressOf(r)))
                .ToList());
        }

        public PlexAccount Account(string token) =>
            Read(Builder("api/v2/user", token).Build(), user =>
                new PlexAccount((string)user["id"], (string)user["username"] ?? string.Empty, (string)user["email"] ?? string.Empty));

        public bool HasPlexPass(string token) =>
            Read(Builder("api/v2/user", token).Build(), user => (bool?)user["subscription"]?["active"] == true);

        // plex.tv's sharing calls (the ones Plex's web app makes) answer in XML.
        public IReadOnlyDictionary<string, int> SectionIds(string token, string serverId) =>
            ReadXml(XmlRequest($"api/servers/{serverId}", token), xml => xml.Descendants("Section")
                .ToDictionary(s => (string)s.Attribute("key"), s => (int)s.Attribute("id")));

        public string Invite(string token, string serverId, string username, IReadOnlyCollection<int> sectionIds, bool downloads)
        {
            // An account the server is already shared with (the admin shared it in Plex, say) keeps that share, brought up
            // to date, rather than a second invite.
            if (FindShare(token, serverId, username) is { } existing && UpdateShare(token, serverId, existing, sectionIds))
            {
                return existing;
            }

            var body = new
            {
                server_id = serverId,
                shared_server = new { library_section_ids = sectionIds, invited_email = username },
                sharing_settings = new { allowSync = downloads ? "1" : "0" }
            };
            var invite = WithJson(XmlRequest($"api/servers/{serverId}/shared_servers", token), HttpMethod.Post, body);

            // Refused, it says why to whoever asked; one refused for an invite that waits is no warning, every 15 minutes.
            invite.LogHttpError = false;

            // plex.tv answers with the new share. An invite still waiting for the account may not be listed under its
            // name yet, so the answer's id is the one to keep; the list is only asked when the answer has none.
            return ShareIdIn(SendInvite(token, username, invite).Content)
                ?? FindShare(token, serverId, username)
                ?? throw new MediaServerException(PlexText.AccountsAnsweredOddly);
        }

        // Refused because the account is already shared with, someone not connected to the owner yet has an invite waiting.
        // Anyone connected accepted theirs, so for them it's a refusal like any other.
        private HttpResponse SendInvite(string token, string username, HttpRequest invite)
        {
            try
            {
                return Send(invite);
            }
            catch (MediaServerException ex) when (ex.InnerException is HttpException refused && PlexRefusal.IsAlreadyShared(PlexRefusal.ReasonIn(refused.Response.Content)))
            {
                if (IsConnected(token, username))
                {
                    throw;
                }

                throw new AlreadySharedException(ex.Message, ex);
            }
        }

        // Whether the account is among those connected to the owner: the friends and the Plex Home.
        private bool IsConnected(string token, string username) =>
            Connected(token).Any(p => username.EqualsIgnoreCase(p.Username) || username.EqualsIgnoreCase(p.Email));

        private List<ConnectedPerson> Connected(string token) =>
            ReadXml(XmlRequest("api/users", token), xml => xml.Descendants("User")
                .Select(u => new ConnectedPerson((string)u.Attribute("id") ?? string.Empty, (string)u.Attribute("title"), (string)u.Attribute("username"), (string)u.Attribute("email")))
                .ToList());

        // Title: what the admin called them, for a member of their Plex Home with no account of their own.
        private sealed record ConnectedPerson(string Id, string Title, string Username, string Email);

        // The share an invite's answer names, or null when it names none.
        private static string ShareIdIn(string answer)
        {
            if (string.IsNullOrWhiteSpace(answer))
            {
                return null;
            }

            try
            {
                return XDocument.Parse(answer).Descendants("SharedServer").Select(s => (string)s.Attribute("id")).FirstOrDefault(id => !string.IsNullOrEmpty(id));
            }
            catch (XmlException)
            {
                return null;
            }
        }

        public bool UpdateShare(string token, string serverId, string shareId, IReadOnlyCollection<int> sectionIds)
        {
            var body = new { server_id = serverId, shared_server = new { library_section_ids = sectionIds } };
            var request = WithJson(Builder($"api/servers/{serverId}/shared_servers/{shareId}", token).Build(), HttpMethod.Put, body);
            request.SuppressHttpErrorStatusCodes = new[] { HttpStatusCode.NotFound };

            return Send(request).StatusCode != HttpStatusCode.NotFound;
        }

        public void Unshare(string token, string serverId, string shareId)
        {
            var request = Builder($"api/servers/{serverId}/shared_servers/{shareId}", token).Build();
            request.Method = HttpMethod.Delete;

            // Already gone is what was wanted.
            request.SuppressHttpErrorStatusCodes = new[] { HttpStatusCode.NotFound };
            Send(request);
        }

        // Each share with the libraries it holds, by plex.tv's own section numbers (allLibraries: every one).
        public IReadOnlyList<MediaServerShare> Shares(string token, string serverId) => Shares(token, serverId, InvitedEmailsOrNone);

        public IReadOnlyList<MediaServerShare> EveryShare(string token, string serverId) => Shares(token, serverId, InvitedEmails);

        private IReadOnlyList<MediaServerShare> Shares(string token, string serverId, Func<string, string, IReadOnlyList<MediaServerShare>> invitedEmails)
        {
            var listed = ReadXml(XmlRequest($"api/servers/{serverId}/shared_servers", token), xml => xml.Descendants("SharedServer").Select(ShareOf).ToList());
            var waiting = invitedEmails(token, serverId).ExceptBy(listed.Select(s => s.Id), s => s.Id);
            var shares = listed.Concat(waiting).ToList();

            if (shares.All(s => !string.IsNullOrEmpty(s.Account)))
            {
                return shares;
            }

            var names = HomeNames(token);

            return shares.Select(s => string.IsNullOrEmpty(s.Account) ? s with { Unnamed = Known(s.AccountId, s.Accepted != null) } : s).ToList();

            string Known(string userId, bool isAccepted) =>
                names.GetValueOrDefault(userId ?? string.Empty) ?? (isAccepted ? MediaServerText.NoName(PlexText.Name) : MediaServerText.InviteNotAccepted);
        }

        private static MediaServerShare ShareOf(XElement share) =>
            new((string)share.Attribute("id"), (string)share.Attribute("username") ?? string.Empty, (string)share.Attribute("email") ?? string.Empty, SharedSections(share))
            {
                Accepted = TimeOf(share.Attribute("acceptedAt")),
                AccountId = (string)share.Attribute("userID"),
                Downloads = (string)share.Attribute("allowSync") switch { "1" => true, "0" => false, _ => null }
            };

        // An invite that waits is only on plex.tv's list of waiting ones, which has the email and the account's number but no
        // username. Someone connected to the owner already is named by that number; anyone else's invite isn't found by their
        // username until it's accepted (AlreadySharedException).
        private IReadOnlyList<MediaServerShare> InvitedEmails(string token, string serverId)
        {
            var invites = WaitingInvites(token, serverId);

            if (invites.All(i => i.AccountId == null))
            {
                return invites;
            }

            var names = Connected(token).Where(p => !string.IsNullOrEmpty(p.Username)).ToLookup(p => p.Id, p => p.Username);

            return invites.Select(i => i with { Username = names[i.AccountId ?? string.Empty].FirstOrDefault() ?? string.Empty }).ToList();
        }

        private List<MediaServerShare> WaitingInvites(string token, string serverId) =>
            Read(Builder("api/v2/shared_servers/owned/pending", token).Build(), invites => invites
                .Where(i => (string)i["machineIdentifier"] == serverId)
                .Select(i => new MediaServerShare((string)i["id"], string.Empty, (string)i["invitedEmail"] ?? string.Empty, i.SelectTokens("libraries[*].id").Select(l => (string)l).ToList())
                {
                    AccountId = (string)i["invitedId"],
                    Downloads = (bool?)i.SelectToken("sharingSettings.allowSync")
                })
                .ToList());

        private IReadOnlyList<MediaServerShare> InvitedEmailsOrNone(string token, string serverId)
        {
            try
            {
                return WaitingInvites(token, serverId);
            }
            catch (MediaServerException)
            {
                return Array.Empty<MediaServerShare>();
            }
        }

        // Only this one setting is sent: plex.tv leaves the libraries and the person's other restrictions as they are.
        public void SetDownloads(string token, MediaServerShare share, bool allowed)
        {
            var settings = new { allowSync = allowed };
            object body = long.TryParse(share.AccountId, out var account)
                ? new { invitedId = account, settings }
                : new { invitedEmail = share.Email, settings };

            Send(WithJson(Builder("api/v2/sharing_settings", token).Build(), HttpMethod.Post, body));
        }

        // plex.tv gives times in seconds, and 0 or nothing for what hasn't happened.
        private static DateTime? TimeOf(XAttribute time) =>
            long.TryParse((string)time, out var seconds) && seconds > 0 ? DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime : null;

        // What the admin called each member of their Plex Home who has no account of their own. Without the list, the rows
        // that need it still say what they are.
        private Dictionary<string, string> HomeNames(string token)
        {
            try
            {
                return Connected(token)
                    .Where(p => !string.IsNullOrEmpty(p.Title))
                    .GroupBy(p => p.Id)
                    .ToDictionary(g => g.Key, g => g.First().Title);
            }
            catch (MediaServerException)
            {
                return new Dictionary<string, string>();
            }
        }

        private static IReadOnlyList<string> SharedSections(XElement share)
        {
            var allLibraries = (string)share.Attribute("allLibraries") == "1";

            return share.Descendants("Section")
                .Where(s => allLibraries || (string)s.Attribute("shared") != "0")
                .Select(s => (string)s.Attribute("id"))
                .ToList();
        }

        // The account's share of the server, found by the name or email it went to (plex.tv lists both); null when none. Fails
        // while plex.tv won't say which invites wait: read as none, it would send someone a second one.
        private string FindShare(string token, string serverId, string username) =>
            EveryShare(token, serverId).LastOrDefault(s => s.IsFor(username))?.Id;

        private HttpRequest XmlRequest(string resource, string token) =>
            Builder(resource, token).Accept(Xml).Build();

        private static HttpRequest WithJson(HttpRequest request, HttpMethod method, object body)
        {
            request.Method = method;
            request.Headers.ContentType = "application/json";
            request.SetContent(Json.ToJson(body));

            return request;
        }

        // A local connection first (Requestarr usually runs beside the server), never Plex's relay.
        private static string AddressOf(JToken resource) =>
            (resource["connections"] ?? new JArray())
                .Where(c => (bool?)c["relay"] != true)
                .OrderByDescending(c => (bool?)c["local"] == true)
                .Select(c => (string)c["uri"])
                .FirstOrDefault();

        // The answer's JSON read by read; an answer that isn't what Plex sends says so instead of failing the request.
        private T Read<T>(HttpRequest request, Func<JToken, T> read)
        {
            var content = Send(request).Content;

            try
            {
                return read(JToken.Parse(content));
            }
            catch (Exception ex) when (ex is JsonException or FormatException or InvalidCastException or ArgumentException)
            {
                throw new MediaServerException(PlexText.AccountsAnsweredOddly, ex);
            }
        }

        private T ReadXml<T>(HttpRequest request, Func<XDocument, T> read)
        {
            var content = Send(request).Content;

            try
            {
                return read(XDocument.Parse(content));
            }
            catch (Exception ex) when (ex is XmlException or FormatException or ArgumentException)
            {
                throw new MediaServerException(PlexText.AccountsAnsweredOddly, ex);
            }
        }

        private HttpResponse Send(HttpRequest request)
        {
            try
            {
                return _http.Execute(request);
            }
            catch (HttpException ex)
            {
                throw new MediaServerException(PlexText.AccountsRefused((int)ex.Response.StatusCode, PlexRefusal.ReasonIn(ex.Response.Content)), ex);
            }
            catch (Exception ex) when (ex is not MediaServerException)
            {
                throw new MediaServerException(PlexText.AccountsUnreachable(ex.Message), ex);
            }
        }

        private HttpRequestBuilder Builder(string resource, string token = null)
        {
            var builder = new HttpRequestBuilder($"{Address(AddressVariable, PlexAddress)}/{resource}")
                .Accept(HttpAccept.Json)
                .SetHeader("X-Plex-Client-Identifier", _config.PlexClientIdentifier)
                .SetHeader("X-Plex-Product", Product)
                .SetHeader("X-Plex-Version", BuildInfo.Shown);

            return token == null ? builder : builder.SetHeader("X-Plex-Token", token);
        }

        private string Address(string variable, string plex) =>
            (Variable(variable) is { Length: > 0 } set ? set : plex).TrimEnd('/');
    }
}
