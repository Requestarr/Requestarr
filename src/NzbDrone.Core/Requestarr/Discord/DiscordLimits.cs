using System;

namespace Requestarr.Core.Discord
{
    public static class DiscordLimits
    {
        public const int MessageLength = 2000;
        public const int EmbedDescriptionLength = 4096;
        public const int EmbedTitleLength = 256;
        public const int ChoicesPerMenu = 25;
        public const int OptionLabelLength = 100;
        public const int PlaceholderLength = 150;
        public const int ModalTitleLength = 45;
        public const int ChannelNameLength = 100;
        public const int CustomIdLength = 100;

        // In one message with cards: its parts (each text, button, menu, row and box is one), and all its text together.
        public const int CardParts = 40;
        public const int CardTextLength = 4000;

        // Pictures in one media gallery.
        public const int GalleryItems = 10;

        // Discord allows 50 channels per category and 500 channels per server, categories included. Every member has a
        // channel of their own, so the server's channels are what limits how many members fit. Requestarr stops a few
        // channels short so the admin can still create channels by hand.
        public const int ChannelsPerCategory = 50;
        public const int ChannelsPerServer = 500;
        public const int ChannelHeadroom = 5;

        // From this many members left, onboarding says how many more fit.
        public const int FewMembersLeft = 25;

        // How many more members fit: each takes a channel, first in the room the users groups have, then in new groups,
        // each of which takes a channel itself and holds ChannelsPerCategory.
        public static int MembersThatFit(int freeChannels, int roomInGroups)
        {
            var free = Math.Max(freeChannels, 0);
            var inGroups = Math.Min(free, Math.Max(roomInGroups, 0));
            var left = free - inGroups;
            var newGroups = left / (ChannelsPerCategory + 1);
            var lastGroup = left % (ChannelsPerCategory + 1);

            return inGroups + (newGroups * ChannelsPerCategory) + Math.Max(lastGroup - 1, 0);
        }

        public static string Truncate(string value, int max)
        {
            if (value == null || value.Length <= max)
            {
                return value;
            }

            return value.Substring(0, max - 1) + "…";
        }
    }
}
