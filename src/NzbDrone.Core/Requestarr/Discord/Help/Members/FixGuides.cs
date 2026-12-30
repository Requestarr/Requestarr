using System.Linq;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Subtitles;
using Requestarr.Core.Upgrades;
using static Requestarr.Core.Discord.Help.Members.MemberHelpText;

namespace Requestarr.Core.Discord.Help.Members
{
    public static class FixGuides
    {
        public const string Replace = Key + "/" + ReplaceKey;
        public const string Repair = Key + "/" + RepairKey;
        public const string Upgrade = Key + "/" + UpgradeKey;
        public const string Subtitles = Key + "/" + SubtitlesKey;

        private const string Key = "fix";
        private const string ReplaceKey = "replace";
        private const string RepairKey = "repair";
        private const string UpgradeKey = "upgrade";
        private const string SubtitlesKey = "subtitles";
        private const string PickFromList = "Pick it from the list and send it.";

        // The card starts at the resolution they have, or the next one up when that has nothing better.
        private const string PickResolution = "Pick the resolution and quality you want. The best quality at your resolution, or the next one up, is picked already.";

        public static bool OffersSubtitles(HelpViewer viewer) => viewer.HasSubtitles && viewer.Watches;

        public static HelpIndex Topic(HelpViewer viewer) => HelpIndex.Of(Key, "Fix something", Hint(viewer), ReplaceIndex(viewer), RepairIndex(viewer), UpgradeIndex(viewer), SubtitlesIndex(viewer));

        private static string Hint(HelpViewer viewer)
        {
            var fixes = HelpLines.Of("Bad copies", $"{viewer.ServerName} mistakes".When(viewer.Server != null), "quality", "subtitles".When(OffersSubtitles(viewer)));

            return DiscordText.Listed(fixes, "and") + ".";
        }

        // The reasons on the card, as it names them.
        private static string PickReason
        {
            get
            {
                var reasons = Handlers.ReplaceHandler.Reasons.Select(r => DiscordText.FlagReasonLabel(r.Reason).ToLowerInvariant()).ToList();

                return $"Pick what's wrong: {string.Join(", ", reasons.SkipLast(1))}, or {reasons[^1]}. If you pick {reasons[^1]}, say what it is.";
            }
        }

        private static HelpIndex ReplaceIndex(HelpViewer viewer) => HelpIndex.Of(
            ReplaceKey,
            "Replace a bad copy",
            "Bad picture, bad sound or the wrong version.",
            ReplaceGuide(new("movie", "A movie", "Get a new copy of a movie.") { Title = "How to replace a movie" }).When(viewer.Movies),
            ReplaceGuide(new("episode", "An episode", "Get a new copy of one episode.") { Title = "How to replace an episode" }, "Pick the season, then the episode.").When(viewer.Shows),
            ReplaceGuide(new("album", "An album or song", "Get a new copy of an album or one track.") { Title = "How to replace an album or song" }, $"Pick the album, then **{DiscordText.WholeAlbumChoice}** or one track.").When(viewer.Music));

        // part: the step that picks a part of the title, for a kind that has parts.
        private static HelpGuide ReplaceGuide(HelpGuide guide, string part = null) => guide with
        {
            Steps = HelpLines.Of(TypeTitle(ReplaceRoutes.Command), PickFromList, part, PickReason, $"Press **{DiscordText.ReplaceLabel}**."),
            Next = HelpLines.Of(
                "The bad copy is deleted right away.",
                "The release it came from is blocked, so it isn't picked again.",
                "A search for another copy starts. You're told when it's in."),
            GoodToKnow = HelpLines.Of(
                $"If no other copy is found, you're told, after {DiscordText.Plural((int)EpisodeFlagService.GiveUpAfter.TotalDays, "day")} at the latest. It stays missing until one turns up.",
                $"If someone asked for the title, you follow it from then on. Press **{DiscordText.UnfollowLabel}** if you don't want its news.")
        };

        private static HelpIndex RepairIndex(HelpViewer viewer)
        {
            var server = viewer.ServerName;

            return HelpIndex.Of(
                RepairKey,
                $"Missing or wrong in {server}",
                $"The copy is fine, but {server} isn't.",
                RepairGuide(server, new("movie", "A movie", "Missing, or shown as something else.") { Title = $"How to repair a movie in {server}" }).When(viewer.Movies),
                RepairGuide(server, new("show", "A TV show", "A whole show or one episode.") { Title = $"How to repair a show in {server}" }, $"Leave it on **{RepairText.AllEpisodes}**, or pick a season and episode.").When(viewer.Shows),
                RepairGuide(server, new("music", "Music", "An artist that's missing or wrong.") { Title = $"How to repair music in {server}" }).When(viewer.Music)).When(viewer.Server != null);
        }

        private static HelpGuide RepairGuide(string server, HelpGuide guide, string part = null) => guide with
        {
            Steps = HelpLines.Of(
                TypeTitle(RepairRoutes.Command),
                PickFromList,
                part,
                "Pick what's wrong: it's missing, it shows as something else, it has the wrong picture or description, or it's there twice.",
                $"Press **{RepairText.CardLabel}**."),
            Next = HelpLines.Of(
                $"Requestarr checks it in {server} and corrects it.",
                "You're told what was fixed, or that nothing was wrong."),
            GoodToKnow = HelpLines.Of(
                "No file is deleted or downloaded.",
                "If it can't be fixed by itself, the admins get it, and you hear when it's settled.",
                $"If the copy itself is bad, use {CommandMentions.Of(ReplaceRoutes.Command)} instead.")
        };

        private static HelpIndex UpgradeIndex(HelpViewer viewer) => HelpIndex.Of(
            UpgradeKey,
            "Get better quality",
            "Such as 4K.",
            UpgradeGuide(new("movie", "A movie", "Upgrade one movie.") { Title = "How to upgrade a movie" }, PickResolution).When(viewer.Movies),
            UpgradeGuide(new("show", "A TV show", "Upgrade a whole show.") { Title = "How to upgrade a show" }, PickResolution).When(viewer.Shows),
            UpgradeGuide(new("music", "Music", "Upgrade everything by an artist.") { Title = "How to upgrade music" }, "Pick the quality you want. The best one allowed is picked already.").When(viewer.Music));

        private static HelpGuide UpgradeGuide(HelpGuide guide, string choice) => guide with
        {
            Steps = HelpLines.Of(
                TypeTitle(UpgradeRoutes.Command),
                $"{PickFromList} The card shows what you have now.",
                choice,
                $"Press **{UpgradeText.UpgradeLabel}**."),
            Next = HelpLines.Of(
                "A search for the better copy starts, or your ask goes to an admin first. The choice says so if an admin has to OK it.",
                "You're told when the better copy is in."),
            GoodToKnow = HelpLines.Of(
                "You keep the copy you have until then.",
                "If nothing better turns up, you're told and nothing changes.")
        };

        private static HelpIndex SubtitlesIndex(HelpViewer viewer) => HelpIndex.Of(
            SubtitlesKey,
            "Get subtitles",
            "In any language.",
            SubtitlesGuide(new("movie", "For a movie", "Find subtitles for a movie.") { Title = "How to get subtitles for a movie" }, "You're told when they're in, or that none turned up.").When(viewer.Movies),
            SubtitlesGuide(new("show", "For a TV show", "One episode, or a whole season.") { Title = "How to get subtitles for a show" }, "You're told how many episodes got them, or that none turned up.", $"Pick a season, then one episode or **{SubtitleText.AllEpisodes}**.").When(viewer.Shows),
            SubtitleTypes).When(OffersSubtitles(viewer));

        private static HelpGuide SubtitlesGuide(HelpGuide guide, string next, string part = null) => guide with
        {
            Steps = HelpLines.Of(
                TypeTitle(SubtitleRoutes.Command),
                PickFromList,
                part,
                $"Pick a language, or leave the usual one. Choose **{SubtitleText.AnotherLanguage}** to type any other.",
                "Pick a type, or leave the usual one.",
                $"Press **{SubtitleText.GetLabel}**."),
            Next = HelpLines.Of(next)
        };

        private static HelpGuide SubtitleTypes => new("types", "Which type to pick", "Full, SDH, forced or all.")
        {
            Title = "Which type of subtitles to pick",
            Meanings = HelpLines.Of(
                new HelpMeaning(SubtitleText.Name(SubtitleKind.Full), "All the spoken words."),
                new HelpMeaning(SubtitleText.Name(SubtitleKind.Sdh), "The spoken words and sounds, for people who are deaf or hard of hearing."),
                new HelpMeaning(SubtitleText.Name(SubtitleKind.Forced), "Only the parts in a foreign language."),
                new HelpMeaning(SubtitleText.AllTypes, "All three, each looked for on its own."))
        };
    }
}
