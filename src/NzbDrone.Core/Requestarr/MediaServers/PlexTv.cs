using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;

namespace Requestarr.Core.MediaServers
{
    // A Plex sign-in waiting for the admin to finish it in their browser.
    public record PlexPin(int Id, string Code);

    // One of the admin's own Plex servers, as Plex's account service lists it. Address: where Requestarr should reach it.
    public record PlexServerChoice(string Id, string Name, string Address);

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
    }

    public class PlexTv : IPlexTv
    {
        public const string AddressVariable = "REQUESTARR_PLEX_TV_URL";
        public const string SignInAddressVariable = "REQUESTARR_PLEX_SIGN_IN_URL";
        private const string PlexAddress = "https://plex.tv";
        private const string PlexSignInAddress = "https://app.plex.tv";
        private const string Product = "Requestarr";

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
                throw new MediaServerException(MediaServerText.PlexTvAnsweredOddly, ex);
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
                throw new MediaServerException(MediaServerText.PlexTvRefused((int)ex.Response.StatusCode), ex);
            }
            catch (Exception ex) when (ex is not MediaServerException)
            {
                throw new MediaServerException(MediaServerText.PlexTvUnreachable(ex.Message), ex);
            }
        }

        private HttpRequestBuilder Builder(string resource, string token = null)
        {
            var builder = new HttpRequestBuilder($"{Address(AddressVariable, PlexAddress)}/{resource}")
                .Accept(HttpAccept.Json)
                .SetHeader("X-Plex-Client-Identifier", _config.PlexClientIdentifier)
                .SetHeader("X-Plex-Product", Product)
                .SetHeader("X-Plex-Version", BuildInfo.Version.ToString());

            return token == null ? builder : builder.SetHeader("X-Plex-Token", token);
        }

        private string Address(string variable, string plex) =>
            (Variable(variable) is { Length: > 0 } set ? set : plex).TrimEnd('/');
    }
}
