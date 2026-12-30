using Requestarr.Core.Discord.Help;

namespace Requestarr.Core.MediaServers
{
    // Plex's own part of members' help: the steps of PlexSetup, a task at a time, and what its accounts need.
    public static class PlexHelp
    {
        public static readonly MediaServerOwnHelp Own = new(
            new[] { PinLibraries, HideExtras },
            "If you don't have a Plex account, make a free one at plex.tv first.",
            "Plex may also need you to have Plex Pass.");

        private static HelpGuide PinLibraries => new("pin", "Pin the libraries", "Put them in Plex's main menu.")
        {
            Title = "How to pin the libraries in Plex",
            Steps = HelpLines.Of(
                "After you accept the invite, refresh Plex, or close and reopen the app.",
                "In the left menu, choose More.",
                "Find one of the shared libraries and open its three dots.",
                "Choose Pin.",
                "Do the same for the others."),
            GoodToKnow = HelpLines.Of(
                "Pins are saved on each device, so do this on your TV and phone too.",
                "On a TV, choose More. On a phone, open Libraries and tap the name at the top. If there's a heart instead of a pin, press that.")
        };

        private static HelpGuide HideExtras => new("extras", "Hide Plex's extras", "Turn off Plex's own movies and channels.")
        {
            Title = "How to hide Plex's own movies and channels",
            Steps = HelpLines.Of(
                "Open Plex in a browser and sign in.",
                "Open Settings, then Online Media Sources.",
                "Set Live TV, Movies & Shows and Discover Source to Disabled, and press Save Changes on each.",
                "Close and reopen Plex on your devices."),
            GoodToKnow = HelpLines.Of("This is optional. You only do it once, and it covers all your devices.")
        };
    }
}
