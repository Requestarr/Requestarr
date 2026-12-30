using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Extensions;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord.Help;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Subtitles;
using Requestarr.Core.Upgrades;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord
{
    // Who a member's own welcome is for and what they can use. RepairIn: the media server /repair is for, if any.
    public record MemberWelcomeParts(string DiscordUserId, IReadOnlyList<ContentType> CanRequest, MediaServerProvider? LinkOffer, int OldRequests, bool Subtitles = false, MediaServerProvider? RepairIn = null, string FeedChannelId = null);

    // The two welcomes (the owner's wording, 2026-12-30): the welcome channel's three steps to get in, and the first message in
    // a member's own channel, which takes them through a first request.
    public static class WelcomeText
    {
        private static readonly IReadOnlyList<ContentType> WithoutApps = new[] { ContentType.Movie, ContentType.Tv };

        // A card: a big heading, then normal-size text.
        public static string Channel(IReadOnlyList<ContentType> types)
        {
            var request = $"Press **{DiscordText.RequestAccessLabel}**";
            var send = $"**{DiscordText.SendAskLabel}**";

            return string.Join(
                "\n",
                "# Welcome to Requestarr",
                $"Ask for {DiscordText.AskedForThings(types.Count == 0 ? WithoutApps : types)}, and it's added to the library.",
                string.Empty,
                "**Get started in 3 steps**",
                types.Count > 1 ? $"1. {request}, choose the media types you want access to, and press {send}." : $"1. {request}, then {send}.",
                "2. An admin reviews your request. When it's approved, you get a private message with a link to your own private channel.",
                "3. Open your channel. A welcome message there shows you how to make requests and use the help guide.",
                string.Empty,
                "**Already have access?**",
                $"Your channel is under **{ChannelLayout.UsersCategoryName}**.");
        }

        // Each part only when the member can use it.
        public static string Member(MemberWelcomeParts parts) => string.Join("\n\n", HelpLines.Of(
            $"{MemberGreeting(parts.DiscordUserId)} This is your private request channel. Only you and the admins can see it.",
            parts.CanRequest.Any() ? FirstRequest(parts.CanRequest) : null,
            parts.CanRequest.Any() ? Fixes(parts) : null,
            $"**Need help?**\nType {CommandMentions.Of("help")}. It lists every command, and has step-by-step guides for everything you can do here.",
            $"**See what's being added**\nOpen <#{parts.FeedChannelId}>, and press **{DiscordText.FeedFollowLabel}** on a title to hear when it's ready.".When(parts.FeedChannelId != null),
            Link(parts.LinkOffer),
            OldRequests(parts.OldRequests).When(parts.OldRequests > 0)));

        // How a member's welcome starts, which also finds it in their channel again.
        public static string MemberGreeting(string discordUserId) => $"Welcome, <@{discordUserId}>!";

        public static string BringOverLabel(int oldRequests) => $"Bring over my old requests ({oldRequests})";

        // As the request cards go: a movie has one button, a show and an artist ask how much of them.
        private static string FirstRequest(IReadOnlyList<ContentType> types)
        {
            var kinds = types.OrderBy(t => t).Select(t => t switch
            {
                ContentType.Movie => "movie",
                ContentType.Tv => "TV",
                _ => DiscordText.Label(t).ToLowerInvariant()
            }).ToList();

            return string.Join(
                "\n",
                "**Make your first request**",
                $"1. Type {CommandMentions.Of("request")} and pick {DiscordText.Listed(kinds, "or")}.",
                $"2. Type {Named(types)}, send it, and pick it from the results.",
                $"3. {Finish(types)} You're told here when it's ready.");
        }

        private static string Named(IReadOnlyList<ContentType> types)
        {
            var names = HelpLines.Of("a title".When(types.Any(t => t != ContentType.Music)), "an artist's name".When(types.Contains(ContentType.Music)));

            return DiscordText.Listed(names, "or");
        }

        private static string Finish(IReadOnlyList<ContentType> types)
        {
            var parts = HelpLines.Of("seasons".When(types.Contains(ContentType.Tv)), "albums".When(types.Contains(ContentType.Music)));
            var pick = parts.Count == 0 ? null : $"pick the {DiscordText.Listed(parts, "or")} you want";
            var ways = HelpLines.Of($"press **{DiscordText.RequestLabel}**".When(types.Contains(ContentType.Movie)), pick);

            return $"{string.Join(", or ", ways).FirstCharToUpper()}.";
        }

        private static string Fixes(MemberWelcomeParts parts) => string.Join("\n", HelpLines.Of(
            "**Fix something in the library**",
            Command(ReplaceRoutes.Command, "Bad picture, bad sound or the wrong version."),
            Command(RepairRoutes.Command, $"Missing or wrong in {parts.RepairIn}.").When(parts.RepairIn != null),
            Command(UpgradeRoutes.Command, "Get a better-quality copy."),
            Command(SubtitleRoutes.Command, "Get subtitles in any language.").When(parts.Subtitles && parts.CanRequest.Any(t => t != ContentType.Music))));

        // What it's for goes on the line under it, in the same list item.
        private static string Command(string command, string what) => $"- {CommandMentions.Of(command)}\n  {what}";

        private static string Link(MediaServerProvider? server) => server == null
            ? null
            : $"**No {server} access yet?**\nPress **{DiscordText.PanelLink(server.ToString())}** below and enter your {server} username or email. An admin will approve it.";

        // Only while some aren't in their channel yet; the button under the message brings them, and so does /history.
        private static string OldRequests(int count)
        {
            var yours = count == 1 ? "Your 1 request from the old one is saved" : $"Your {count} requests from the old one are saved";

            return $"New bot, same requests. This server switched to a new request bot. {yours}, and you can see them here as cards if you want them.\n" +
                   Command("history", "Post what you asked for with the old request bot.");
        }
    }
}
