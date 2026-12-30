namespace Requestarr.Core.Discord.Help.Admins
{
    public static class ChannelGuides
    {
        private const string Key = "channels";

        public static HelpIndex Topic(AdminHelpViewer viewer) => HelpIndex.Of(
            Key,
            "Channels and admins",
            "What each channel is for, and who runs it.",
            Channels(viewer.Channels),
            PostNews(viewer.Channels),
            MakeAdmin(viewer));

        private static HelpGuide Channels(HelpChannels channels) => new("each", "What each channel is for", "And who can see it.")
        {
            Title = "What each channel is for",
            Meanings = HelpLines.Of(
                new HelpMeaning(channels.Admin, "Things that need you, and the admin panel. Admins only."),
                new HelpMeaning(channels.AdminFeed, "Who asked for a repair, replacement or upgrade, and how it ended. Admins only."),
                new HelpMeaning(channels.AdminUpdates, "What's new in each version. Admins only."),
                new HelpMeaning(channels.Announcements, "News and outages. Members read it."),
                new HelpMeaning(channels.Feed, "What's being added. Members read it."),
                new HelpMeaning(channels.BugReports, "Problems with Requestarr. Members read it."),
                new HelpMeaning(channels.Welcome, "Where new people ask for access. Everyone reads it."),
                new HelpMeaning(ChannelLayout.UsersCategoryName, "The group with each member's own channel.")),
            GoodToKnow = HelpLines.Of(
                "If a channel is deleted, Requestarr makes it again the next time it starts, but its old messages are gone.",
                "A member's own channel isn't made again. Remove the member, then add them again.")
        };

        private static HelpGuide PostNews(HelpChannels channels) => new("news", "Post news to members", "In the announcements channel.")
        {
            Title = "How to post news to members",
            Steps = HelpLines.Of(
                $"Open {channels.Announcements}.",
                "Write your message and send it."),
            Next = HelpLines.Of("Every member can read it."),
            GoodToKnow = HelpLines.Of("Members can't write there. Requestarr posts its own updates there too.")
        };

        private static HelpGuide MakeAdmin(AdminHelpViewer viewer) => new("admin", "Make someone an admin", "And show them /admin.")
        {
            Title = "How to make someone an admin",
            Steps = HelpLines.Of(
                $"In Discord, open the person's profile and give them the {viewer.AdminRole} role.",
                "If they can't see `/admin`, open Server Settings, then Integrations, then Requestarr.",
                "Pick `/admin`, and allow the role to use it."),
            Next = HelpLines.Of("They can use the admin channel and its buttons."),
            GoodToKnow = HelpLines.Of("The server's owner is always an admin.")
        };
    }
}
