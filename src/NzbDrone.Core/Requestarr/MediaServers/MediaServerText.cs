using System.Net;

namespace Requestarr.Core.MediaServers
{
    // What a media server connection says to the admin, in plain words.
    public static class MediaServerText
    {
        public const string SignInFirst = "Sign in with Plex first.";
        public const string SignInNotFinished = "Plex's sign-in wasn't finished. Sign in again.";
        public const string PickServer = "Pick one of your Plex servers.";
        public static string AlreadyConnected(string server) => $"{server} is already connected. Change the connection that's there instead.";

        // A share Plex lists without a username or an email.
        public const string InviteNotAccepted = "Invite not accepted yet";
        public const string NoNameFromPlex = "No name from Plex";

        // Plex's help, "Downloads Sync FAQ": the person downloading needs Plex Pass, except on accounts from before August 2022.
        public const string PlexDownloadsNote = "To download, most people also need their own Plex Pass.";

        public const string NoAccessNow = "That account doesn't have access any more.";

        public static string DownloadsSet(string account, bool allowed) => $"Downloads are {OnOrOff(allowed)} for {account}.";

        public static string DownloadsOffFor(int people) => $"Downloads are off for {(people == 1 ? "1 person" : $"{people} people")}.";

        public static string OnOrOff(bool on) => on ? "on" : "off";

        public static string OwnerUnclear(MediaServerProvider server, string account) =>
            $"{server} can't tell whether {account} still owns the server. Unlink that account and link the right one.";

        public static string NoAddress(string server) =>
            $"Plex doesn't know an address for {server}. Type the address Requestarr reaches it at.";

        public static string DifferentServer(string url) =>
            $"The Plex server at {url} isn't the one picked. Check the address, or pick that server.";

        public static string NoPlexPass(string server) =>
            $"{server}: Editions is on, but the account has no Plex Pass, so request cards offer no versions.";

        public static string PlexTvRefused(int status)
        {
            var refused = $"Plex's account service refused the request ({status}).";

            return status == (int)HttpStatusCode.Unauthorized ? $"{refused} Sign in again." : refused;
        }

        public const string PlexTvAnsweredOddly = "Plex's account service answered with something Requestarr couldn't read. Try again in a minute.";

        public static string PlexTvUnreachable(string reason) => $"Requestarr couldn't reach Plex's account service: {reason}";

        public static string PlexServerRefused(string url, int status) =>
            status == (int)HttpStatusCode.Unauthorized
                ? $"The Plex server at {url} didn't accept the sign-in. Sign in again with the account that owns it."
                : $"The Plex server at {url} refused the request ({status}).";

        public static string PlexServerUnreachable(string url, string reason) => $"Requestarr couldn't reach Plex at {url}: {reason}";

        public static string PlexAnsweredOddly(string url) => $"Something answered at {url}, but it isn't a Plex server.";

        // Why a title someone reported isn't put right.
        public static string FolderNotThere(string folder) => $"none of Plex's libraries has the folder \"{folder}\", or it's empty there. Check that Plex can reach the same files.";

        public static string FileGone(string file) => $"the folder Plex looks in doesn't have the file \"{file}\".";

        public static string FileNotTaken(string file) => $"Plex sees the file \"{file}\" but doesn't add it. It may be empty or damaged.";

        // On a title's own page, when what the server shows can't be said.
        public const string LookUnreachable = "Can't be reached";
        public const string LookTwoFolders = "Can't tell: two folders have its files";
        public const string LookOutsideFolder = "Can't tell: its files aren't in its folder";

        public static string TwoFolders(string file, string folder) => $"Plex has the file \"{file}\" in more than one folder named \"{folder}\", and Requestarr can't tell which is the title's.";

        public static string UnsureFolder(string folder, string shown) => $"Plex shows the folder \"{folder}\" as \"{shown}\", and Requestarr can't tell if it's this title's folder. If it is, use Fix Match on it in Plex.";

        public static string AndMore(string problem, int more) => $"{problem} {(more == 1 ? "There's one more problem with it." : $"There are {more} more problems with it.")}";

        public static string FileUnreadable(string file) => $"Plex can't play the file \"{file}\". It looks damaged.";

        public static string StillAnother(string shown) => $"Plex keeps showing it as \"{shown}\". Use Fix Match on it in Plex.";

        public static string FilesUnsure(string shown) => $"the files may really be {shown}.";

        // Another title's files are under it too, and nobody but an admin can put that right.
        public static string HasOthers(string server, string other) => other == null
            ? $"{server} has more files under it than its own, and the app that knows whose they are can't be asked."
            : $"{server} has files of {other} under it too, and Requestarr can't tell for sure that they belong there.";

        public static string KeepsOthers(string server, string other) => $"{server} keeps files of {other} under it.";

        public static string LeftOver(string shown) => $"its old entry \"{shown}\" is still in Plex, with no file. Requestarr isn't sure enough to clear it.";

        // Why an entry that's no app's title can't be cleared.
        public const string LibraryGone = "its library isn't in Plex any more.";

        public static string KeptInTrash(string shown) => $"Plex keeps \"{shown}\" in its trash. Empty that library's trash in Plex to remove it.";

        public static string NotSurelyGone(string shown) => $"the files of \"{shown}\" may only be on a disk that's away, so it stays.";

        public static string StillTwice(string shown) => $"Plex keeps \"{shown}\" there twice. Use Merge on them in Plex.";

        public static string UnknownId(string id) => $"Plex doesn't know the title by its ID ({id}). Use Fix Match on it in Plex.";
    }
}
