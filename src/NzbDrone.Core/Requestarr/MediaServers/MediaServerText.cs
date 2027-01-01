using System.Net;

namespace Requestarr.Core.MediaServers
{
    // What a media server connection says to the admin, in plain words. Server: the kind that's connected
    // (MediaServerDefinition.Kind); no server's name is written here, and what only one of them can say is with its own parts.
    public static class MediaServerText
    {
        public static string AlreadyConnected(string server) => $"{server} is already connected. Change the connection that's there instead.";

        // A share the server lists without a username or an email, and a link whose invite can't be told from others yet.
        public const string InviteNotAccepted = "Invite not accepted yet";

        public static string NoName(string server) => $"No name from {server}";

        public const string NoAccessNow = "That account doesn't have access any more.";

        public static string DownloadsSet(string account, bool allowed) => $"Downloads are {OnOrOff(allowed)} for {account}.";

        public static string DownloadsOffFor(int people) => $"Downloads are off for {(people == 1 ? "1 person" : $"{people} people")}.";

        public static string OnOrOff(bool on) => on ? "on" : "off";

        public static string OwnerUnclear(MediaServerProvider server, string account) =>
            $"{server} can't tell whether {account} still owns the server. Unlink that account and link the right one.";

        // Picked: the one the admin chose, by its own name.
        public static string NoAddress(string server, string picked) =>
            $"{server} doesn't know an address for {picked}. Type the address Requestarr reaches it at.";

        public static string DifferentServer(string server, string url) =>
            $"The {server} server at {url} isn't the one picked. Check the address, or pick that server.";

        public static string Refused(string server, string url, int status) =>
            status == (int)HttpStatusCode.Unauthorized
                ? $"The {server} server at {url} didn't accept the sign-in. Sign in again with the account that owns it."
                : $"The {server} server at {url} refused the request ({status}).";

        public static string Unreachable(string server, string url, string reason) => $"Requestarr couldn't reach {server} at {url}: {reason}";

        public static string AnsweredOddly(string server, string url) => $"Something answered at {url}, but it isn't a {server} server.";

        // Why a title someone reported isn't put right.
        public static string FolderNotThere(string server, string folder) => $"none of {server}'s libraries has the folder \"{folder}\", or it's empty there. Check that {server} can reach the same files.";

        public static string FileGone(string server, string file) => $"the folder {server} looks in doesn't have the file \"{file}\".";

        public static string FileNotTaken(string server, string file) => $"{server} sees the file \"{file}\" but doesn't add it. It may be empty or damaged.";

        // On a title's own page, when what the server shows can't be said.
        public const string LookUnreachable = "Can't be reached";
        public const string LookTwoFolders = "Can't tell: two folders have its files";
        public const string LookOutsideFolder = "Can't tell: its files aren't in its folder";

        public static string TwoFolders(string server, string file, string folder) => $"{server} has the file \"{file}\" in more than one folder named \"{folder}\", and Requestarr can't tell which is the title's.";

        public static string AndMore(string problem, int more) => $"{problem} {(more == 1 ? "There's one more problem with it." : $"There are {more} more problems with it.")}";

        public static string FileUnreadable(string server, string file) => $"{server} can't play the file \"{file}\". It looks damaged.";

        public static string FilesUnsure(string shown) => $"the files may really be {shown}.";

        // Another title's files are under it too, and nobody but an admin can put that right.
        public static string HasOthers(string server, string other) => other == null
            ? $"{server} has more files under it than its own, and the app that knows whose they are can't be asked."
            : $"{server} has files of {other} under it too, and Requestarr can't tell for sure that they belong there.";

        public static string KeepsOthers(string server, string other) => $"{server} keeps files of {other} under it.";

        public static string LeftOver(string server, string shown) => $"its old entry \"{shown}\" is still in {server}, with no file. Requestarr isn't sure enough to clear it.";

        // Why an entry that's no app's title can't be cleared.
        public static string LibraryGone(string server) => $"its library isn't in {server} any more.";

        public static string NotSurelyGone(string shown) => $"the files of \"{shown}\" may only be on a disk that's away, so it stays.";
    }
}
