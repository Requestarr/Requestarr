using System.Net;

namespace Requestarr.Core.MediaServers
{
    // What only Plex can say: its sign-in, its account service, Plex Pass, and what its own menus are called. Only Plex's own
    // parts use it; what any server could say is in MediaServerText, with the server's name.
    public static class PlexText
    {
        public const string Name = nameof(MediaServerProvider.Plex);

        public const string SignInFirst = "Sign in with Plex first.";
        public const string SignInNotFinished = "Plex's sign-in wasn't finished. Sign in again.";
        public const string PickServer = "Pick one of your Plex servers.";

        // Plex's help, "Downloads Sync FAQ": the person downloading needs Plex Pass, except on accounts from before August 2022.
        public const string DownloadsNote = "To download, most people also need their own Plex Pass.";

        public const string AccountsAnsweredOddly = "Plex's account service answered with something Requestarr couldn't read. Try again in a minute.";

        public const string NoneOfTheLibraries = "Plex's account service doesn't list any of the libraries to share.";

        public static string NoPlexPass(string server) =>
            $"{server}: Editions is on, but the account has no Plex Pass, so request cards offer no versions.";

        // reason: Plex's own words, null when it gave none.
        public static string AccountsRefused(int status, string reason)
        {
            var refused = reason == null ? $"Plex's account service refused the request ({status})." : $"Plex said: \"{reason}\"";

            return status == (int)HttpStatusCode.Unauthorized ? $"{refused} Sign in again." : refused;
        }

        public static string AccountsUnreachable(string reason) => $"Requestarr couldn't reach Plex's account service: {reason}";

        // Why a title someone reported isn't put right, where Plex's own menus help.
        public static string UnsureFolder(string folder, string shown) => $"Plex shows the folder \"{folder}\" as \"{shown}\", and Requestarr can't tell if it's this title's folder. If it is, use Fix Match on it in Plex.";

        public static string StillAnother(string shown) => $"Plex keeps showing it as \"{shown}\". Use Fix Match on it in Plex.";

        // Another title's files under one, when no app has that other title.
        public static string PartOthers(string other) => $"If they're from {other}, use Split Apart in Plex, then Fix Match on them.";

        public static string KeptInTrash(string shown) => $"Plex keeps \"{shown}\" in its trash. Empty that library's trash in Plex to remove it.";

        public static string StillTwice(string shown) => $"Plex keeps \"{shown}\" there twice. Use Merge on them in Plex.";

        public static string UnknownId(string id) => $"Plex doesn't know the title by its ID ({id}). Use Fix Match on it in Plex.";
    }
}
