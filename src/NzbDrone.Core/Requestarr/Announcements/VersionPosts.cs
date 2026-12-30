using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;

namespace Requestarr.Core.Announcements
{
    // A version post found in a channel: a card, or (Card null) a post from before cards.
    internal record FoundPost(Version Version, List<ChannelMessage> Messages, VersionCard Card);

    // The version posts Requestarr has in a channel. Only its own are ever found, so nothing else is moved or removed.
    internal class VersionPosts
    {
        // How many of a channel's newest messages are read to find this server's version posts again.
        public const int ScanLimit = 1000;

        // The admin channel is read this far back once, for the cards that leave it: they may be from its first days.
        private const int MoveScanLimit = 10000;

        // Posts from before version cards (task 4e), found so they can be replaced by cards.
        private static readonly Regex AdminPost = new(@"^📋 \*\*Requestarr (?<version>\d+\.\d+\.\d+): what's new\*\*");

        // Users' posts carry their version since task 4d; older ones have none.
        private static readonly Regex UsersPost = new(@"^✨ \*\*What's new in Requestarr(?: (?<version>\d+\.\d+\.\d+))?\*\*");

        private readonly IDiscordGuildGateway _gateway;

        public VersionPosts(IDiscordGuildGateway gateway)
        {
            _gateway = gateway;
        }

        // The admin channel's, from before the updates channel.
        public Task<List<FoundPost>> LeavingAsync(ulong adminChannel) => FindAsync(adminChannel, VersionAudience.Admins, MoveScanLimit);

        // Oldest first: cards (found by their button), and posts from before cards (found by their header line; one split
        // over several messages continues in "(continued)" messages).
        public async Task<List<FoundPost>> FindAsync(ulong channel, VersionAudience audience, int limit = ScanLimit)
        {
            var posts = new List<FoundPost>();
            var legacy = audience == VersionAudience.Admins ? AdminPost : UsersPost;

            foreach (var message in await _gateway.GetOwnMessagesAsync(channel, limit))
            {
                if (VersionCards.Parse(message.CustomIds, audience) is { } version)
                {
                    posts.Add(new FoundPost(version, new List<ChannelMessage> { message }, new VersionCard(version, message.EmbedTitle, message.EmbedDescription, null)));
                    continue;
                }

                var match = legacy.Match(message.Content ?? string.Empty);

                if (!match.Success)
                {
                    continue;
                }

                var old = match.Groups["version"].Success ? Version.Parse(match.Groups["version"].Value) : null;
                var continued = message.Content.Split('\n')[0].EndsWith(" (continued)");

                if (continued && old != null && posts.Count > 0 && posts[^1].Version == old && posts[^1].Card == null)
                {
                    posts[^1].Messages.Add(message);
                }
                else
                {
                    posts.Add(new FoundPost(old, new List<ChannelMessage> { message }, null));
                }
            }

            return posts;
        }

        // The admins' cards go to their updates channel as they were posted, oldest first and without a notification. Each
        // leaves only once its copy is there: after a restart halfway, one already copied is only removed. False while
        // Discord hasn't removed them all.
        public async Task<bool> MoveAsync(IReadOnlyList<FoundPost> cards, ulong from, ulong to)
        {
            var haveAllLeft = true;
            var there = (await FindAsync(to, VersionAudience.Admins)).Select(p => p.Version).ToHashSet();

            foreach (var post in cards)
            {
                if (there.Add(post.Version))
                {
                    await _gateway.SendMessageAsync(to, VersionCards.Again(post.Card));
                }

                haveAllLeft &= await DeleteAsync(from, post);
            }

            return haveAllLeft;
        }

        public Task SendAsync(ulong channel, VersionCard card) => _gateway.SendMessageAsync(channel, card.Reply);

        public Task<bool> DeleteAsync(ulong channel, FoundPost post) => DeleteAllAsync(channel, new[] { post });

        // False when Discord didn't remove them all.
        public async Task<bool> DeleteAllAsync(ulong channel, IEnumerable<FoundPost> posts)
        {
            var isGone = true;

            foreach (var message in posts.SelectMany(p => p.Messages))
            {
                isGone &= await _gateway.DeleteMessageAsync(channel, message.Id);
            }

            return isGone;
        }

        // A build whose servers need a new compose file says so in the admin channel too, once: its card is elsewhere. Known
        // by its file's link, so a build shown under another label isn't told again.
        public async Task TellComposeAsync(ulong adminChannel, string shown, string link)
        {
            if ((await ComposeMessagesAsync(adminChannel)).All(m => !m.Content.Contains(link)))
            {
                await _gateway.SendMessageAsync(adminChannel, new InteractionReply { Content = DiscordText.BuildNeedsComposeFile(shown, link) });
            }
        }

        // QA and dev: the message goes with its build's card. link: the one that stays, null for none.
        public async Task ForgetComposeAsync(ulong adminChannel, string link)
        {
            foreach (var message in (await ComposeMessagesAsync(adminChannel)).Where(m => link == null || !m.Content.Contains(link)))
            {
                await _gateway.DeleteMessageAsync(adminChannel, message.Id);
            }
        }

        private async Task<List<ChannelMessage>> ComposeMessagesAsync(ulong adminChannel) =>
            (await _gateway.GetOwnMessagesAsync(adminChannel, ScanLimit)).Where(m => m.Content?.StartsWith(DiscordText.BuildNeedsComposeStart, StringComparison.Ordinal) == true).ToList();
    }
}
