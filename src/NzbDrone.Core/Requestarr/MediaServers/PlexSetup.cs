using System;
using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Discord;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // Setting up Plex after accepting an invite (the owner's wording, 2026-12-29, corrected to Plex's web app 4.163 and its
    // help pages as of December 2026): a new share isn't in the left menu until it's pinned, and phones and newer TV apps
    // have hearts instead of pins.
    public static class PlexSetup
    {
        public const string ExtrasUrl = "https://app.plex.tv/desktop/#!/settings/online-media-sources";
        public const string PlexUrl = "https://app.plex.tv/desktop/";
        private const string ExtrasLabel = "Turn off extras";

        // The steps naming no library, as in help.
        public static MediaServerSetup InGeneral => For(Array.Empty<string>(), Array.Empty<ContentType>());

        // Libraries: the names of those they were given. Kinds: what they hold.
        public static MediaServerSetup For(IReadOnlyList<string> libraries, IEnumerable<ContentType> kinds)
        {
            var held = kinds.Distinct().OrderBy(k => k).Select(k => k == ContentType.Tv ? "TV" : DiscordText.Label(k).ToLowerInvariant()).ToList();
            var ours = held.Count == 0 ? "libraries" : DiscordText.Listed(held, "and");
            var names = libraries.Count == 0 ? "our libraries" : DiscordText.Listed(libraries, "and");

            return new MediaServerSetup("You're in. Let's set up Plex", Steps(ours, names), new[] { new MediaServerSetupLink(ExtrasLabel, ExtrasUrl), new MediaServerSetupLink("Open Plex", PlexUrl) });
        }

        private static string Steps(string ours, string names) =>
            $"This takes about two minutes, and it puts our {ours} up front.\n\n" +
            "**1. Turn off Plex's extras (optional)**\n" +
            $"Press **{ExtrasLabel}** below and sign in. Set Live TV, Movies & Shows and Discover Source to Disabled, pressing Save Changes on each. You only do this once.\n\n" +
            "**2. Reopen Plex**\n" +
            "Refresh the page, or close the app and open it again.\n\n" +
            "**3. Pin our libraries**\n" +
            $"In the left menu, choose More. Find {names}, open the three dots next to each one, and choose Pin.\n\n" +
            "Pins are saved on each device. On a TV, choose More; on a phone, open Libraries and tap the name at the top. Then press the heart next to each one, or pin it if there's no heart.";
    }
}
