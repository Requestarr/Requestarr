using System.Collections.Generic;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Subtitles;
using Requestarr.Core.Upgrades;

namespace Requestarr.Core.Discord.Help.Members
{
    // Members' help: the commands on the first page, and a guide for everything they do. The wording is the owner's
    // (2026-12-29). A media server is named only by the one connected; what's about one server's own menus or accounts is
    // that server's (IMediaServer.OwnHelp).
    public static class MemberHelp
    {
        public static HelpBook Book(HelpViewer viewer, HelpTree tree = HelpTree.User) => new(tree, "Requestarr help", Intro(viewer), Commands(viewer), Topics(viewer))
        {
            CreditsTmdb = viewer.HasTmdb
        };

        private static string Intro(HelpViewer viewer) => viewer.CanAsk || viewer.HasOldRequests
            ? "Type these in your own channel. Only you and the admins can see it."
            : DiscordText.NothingToRequest;

        private static IReadOnlyList<HelpEntry> Commands(HelpViewer viewer) => HelpLines.Of(
            Command("request", $"Ask for {Things(viewer)}.", AskGuides.Key).When(viewer.CanAsk),
            Command(ReplaceRoutes.Command, "Get a new copy of something that plays badly or is the wrong version.", FixGuides.Replace).When(viewer.CanAsk),
            Command(RepairRoutes.Command, $"Fix a title that's missing or wrong in {viewer.ServerName}.", FixGuides.Repair).When(viewer.CanAsk && viewer.Server != null),
            Command(UpgradeRoutes.Command, "Get a better-quality copy.", FixGuides.Upgrade).When(viewer.CanAsk),
            Command(SubtitleRoutes.Command, "Get subtitles in any language.", FixGuides.Subtitles).When(FixGuides.OffersSubtitles(viewer)),
            Command("history", "Post what you asked for with the old request bot.", FollowGuides.OldRequests).When(viewer.HasOldRequests));

        private static IReadOnlyList<HelpPage> Topics(HelpViewer viewer) => HelpLines.Of<HelpPage>(
            AskGuides.Topic(viewer),
            FollowGuides.Topic(viewer),
            FixGuides.Topic(viewer),
            WatchGuides.Topic(viewer),
            RemoveGuides.Topic(viewer),
            LimitGuides.Topic(viewer),
            NewsGuides.Topic(viewer));

        private static HelpEntry Command(string command, string hint, string path) => new(CommandMentions.Of(command), hint, path);

        private static string Things(HelpViewer viewer) => viewer.CanAsk
            ? DiscordText.Listed(HelpLines.Of("a movie".When(viewer.Movies), "a show".When(viewer.Shows), "an artist".When(viewer.Music)), "or")
            : null;
    }

    // Steps and lines more than one guide has.
    public static class MemberHelpText
    {
        public const string PanelIsLast = "Go to the bottom of your channel.";
        public const string MayWait = "If your requests need approval, it waits for an admin first.";
        public const string KeepsChanging = "Your request's message keeps changing to show how it's doing, and mentions you when it's ready.";

        public static string Type(string command) => $"In your channel, type {CommandMentions.Of(command)}";

        public static string TypeTitle(string command) => $"{Type(command)} and start typing the title.";

        public static string OnPanel(string button) => $"Press **{button}** on the panel.";
    }
}
