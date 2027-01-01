using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Requestarr.Core.Discord;

namespace Requestarr.Core.MediaServers
{
    // Plex's own words in an answer that refuses a call. Its account service explains itself in XML or JSON, whichever the
    // call answers in: <Response code="400" status="..."/>, <error message="..."/>, {"errors":[{"message":"..."}]}.
    public static partial class PlexRefusal
    {
        private const int LongestReason = 200;
        private const string HiddenEmail = "(email hidden)";

        // On one line, without anyone's email address, since it's posted in Discord; null when Plex gives no reason.
        public static string ReasonIn(string answer)
        {
            var words = Spaces().Replace(InJson(answer) ?? InXml(answer) ?? string.Empty, " ").Trim();

            // A bare number is the status again, not a reason.
            return words.Any(char.IsLetter) ? DiscordLimits.Truncate(Email().Replace(words, HiddenEmail), LongestReason) : null;
        }

        // Plex's words for a second invite to someone: "You're already sharing this server with ... Please edit your existing
        // share."
        public static bool IsAlreadyShared(string reason) =>
            reason?.Contains("already sharing this server", StringComparison.OrdinalIgnoreCase) == true;

        private static string InJson(string answer)
        {
            try
            {
                return (string)JObject.Parse(answer ?? string.Empty).SelectToken("errors[0].message");
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException)
            {
                return null;
            }
        }

        private static string InXml(string answer)
        {
            try
            {
                var said = XDocument.Parse(answer ?? string.Empty).Descendants().FirstOrDefault(e => e.Name.LocalName is "Response" or "error");

                return (string)said?.Attribute("message") ?? (string)said?.Attribute("status") ?? said?.Value;
            }
            catch (XmlException)
            {
                return null;
            }
        }

        [GeneratedRegex(@"\s+")]
        private static partial Regex Spaces();

        [GeneratedRegex(@"[^\s@<>""(),;:]+@[^\s@<>""'(),;:]+\b")]
        private static partial Regex Email();
    }
}
