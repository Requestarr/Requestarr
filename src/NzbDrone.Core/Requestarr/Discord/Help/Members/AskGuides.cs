using System.Linq;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;
using static Requestarr.Core.Discord.Help.Members.MemberHelpText;

namespace Requestarr.Core.Discord.Help.Members
{
    public static class AskGuides
    {
        public const string Key = "ask";

        private const string OneMatch = "If there's only one, its card opens by itself.";

        public static HelpIndex Topic(HelpViewer viewer) => HelpIndex.Of(
            Key,
            "Ask for something",
            Hint(viewer),
            Movie.When(viewer.Movies),
            HelpIndex.Of("show", "A TV show", "A whole show, some seasons, or more later.", WholeShow, CertainSeasons, MoreSeasons).When(viewer.Shows),
            HelpIndex.Of("music", "Music", "Everything by an artist, or certain albums.", WholeArtist, CertainAlbums).When(viewer.Music),
            HelpIndex.Of("anime", "Anime", "Dubbed or subtitled.", Anime, SwitchLanguage).When(viewer.HasAnime),
            Version(viewer).When(viewer.Versions.Any()),
            ById(viewer).When(viewer.Watches));

        private static string Hint(HelpViewer viewer)
        {
            var kinds = HelpLines.Of("movies".When(viewer.Movies), "shows".When(viewer.Shows), "music".When(viewer.Music), "anime".When(viewer.HasAnime));

            return kinds.Count == 0 ? null : DiscordText.Capitalize(DiscordText.Listed(kinds, "and")) + ".";
        }

        private static string Ask => $"{Type("request")}.";

        private static string PickType(ContentType type) => $"Pick **{DiscordText.Label(type)}** as the type.";

        private static string PickTypeAndSend(ContentType type, string what) => $"Pick **{DiscordText.Label(type)}** as the type, then type the {what} and send it.";

        private static HelpGuide Movie => new("movie", "A movie", "Ask for one movie.")
        {
            Title = "How to ask for a movie",
            Steps = HelpLines.Of(
                Ask,
                PickType(ContentType.Movie),
                "Type the title and send it.",
                $"Pick the movie from the results. {OneMatch}",
                $"Check the poster and year, then press **{DiscordText.RequestLabel}**."),
            Next = HelpLines.Of(MayWait, KeepsChanging),
            GoodToKnow = HelpLines.Of(
                "If it's in the library already, the card says so.",
                $"If someone else asked for it, press **{DiscordText.FollowLabel}** instead.")
        };

        private static HelpGuide WholeShow => new("whole", "The whole show", "Every season, and new ones as they air.")
        {
            Title = "How to ask for a whole show",
            Steps = HelpLines.Of(
                Ask,
                PickType(ContentType.Tv),
                "Type the title and send it.",
                $"Pick the show from the results. {OneMatch}",
                $"Press **{DiscordText.AllSeasons}**."),
            Next = HelpLines.Of(MayWait, "New seasons are added by themselves as they air.", KeepsChanging),
            GoodToKnow = HelpLines.Of("Specials aren't included. To get them, choose certain seasons instead.")
        };

        private static HelpGuide CertainSeasons => new("seasons", "Certain seasons", "Only the seasons you pick.")
        {
            Title = "How to ask for certain seasons",
            Steps = HelpLines.Of(
                Ask,
                PickTypeAndSend(ContentType.Tv, "title"),
                $"Pick the show from the results. {OneMatch}",
                $"Press **{DiscordText.ChooseSeasonsLabel}**.",
                "Tick the seasons you want. Use the arrows if there's more than one page.",
                $"Turn on **{DiscordText.FutureSeasons}** if you want future ones too.",
                $"Press **{DiscordText.ContinueLabel}** and check what it says you're asking for.",
                $"Press **{DiscordText.RequestLabel}**."),
            Next = HelpLines.Of(MayWait, KeepsChanging),
            GoodToKnow = HelpLines.Of(
                "Specials are in the list if the show has them.",
                $"Press **{DiscordText.BackLabel}** to change your picks.")
        };

        private static HelpGuide MoreSeasons => new("more", "More seasons later", "Add to a show you asked for.")
        {
            Title = "How to add seasons later",
            Steps = HelpLines.Of(
                "In your channel, find the show's message.",
                $"Press **{DiscordText.AddSeasonsLabel}**.",
                "Pick the seasons you want.",
                $"Press **{DiscordText.AddTheseSeasonsLabel}**."),
            Next = HelpLines.Of(
                "The search for them starts right away.",
                "If the show is still waiting for approval, they're added with it."),
            GoodToKnow = HelpLines.Of(
                "It needs no approval and doesn't count toward your limit.",
                "It works on shows you follow, too.")
        };

        private static HelpGuide WholeArtist => new("whole", "Everything by an artist", "All albums, and new ones as they come out.")
        {
            Title = "How to ask for everything by an artist",
            Steps = HelpLines.Of(
                Ask,
                PickType(ContentType.Music),
                "Type the artist's name and send it.",
                $"Pick the artist from the results. {OneMatch}",
                "Pick a quality, or leave it as it is.",
                $"Press **{MusicText.AllAlbums}**."),
            Next = HelpLines.Of(MayWait, "New releases are added as they come out.", KeepsChanging),
            GoodToKnow = HelpLines.Of("The quality applies to everything by that artist, for everyone.")
        };

        private static HelpGuide CertainAlbums => new("albums", "Certain albums", "Only the albums you pick.")
        {
            Title = "How to ask for certain albums",
            Steps = HelpLines.Of(
                Ask,
                PickTypeAndSend(ContentType.Music, "artist's name"),
                $"Pick the artist from the results. {OneMatch}",
                $"Press **{MusicText.ChooseAlbumsLabel}**.",
                "Pick a kind of release, such as studio albums or live albums, then pick the albums. You can switch kinds and keep your picks.",
                $"Press **{DiscordText.ContinueLabel}** and check what it says you're asking for.",
                $"Press **{DiscordText.RequestLabel}**."),
            Next = HelpLines.Of(MayWait, KeepsChanging),
            GoodToKnow = HelpLines.Of("The quality on the card applies to everything by that artist, for everyone.")
        };

        private static HelpGuide Anime => new("ask", "Ask for anime", "It works like any other show.")
        {
            Title = "How to ask for anime",
            Steps = HelpLines.Of(
                Ask,
                PickTypeAndSend(ContentType.Tv, "title"),
                $"Pick the show from the results. {OneMatch}",
                $"Check the card. It says if you'll get {DiscordText.Label(AnimeLanguage.Dub)} or {DiscordText.Label(AnimeLanguage.Sub)}.",
                $"Press **{DiscordText.AllSeasons}** or **{DiscordText.ChooseSeasonsLabel}**."),
            Next = HelpLines.Of(MayWait, KeepsChanging),
            GoodToKnow = HelpLines.Of(
                "Dub is English audio. Sub is the original audio with subtitles.",
                "The server decides which one new anime gets.")
        };

        private static HelpGuide SwitchLanguage => new("switch", "Switch Dub or Sub", "Ask an admin to change it.")
        {
            Title = "How to switch a show to Dub or Sub",
            Steps = HelpLines.Of(
                $"{Type("request")} and find the show.",
                "Open its card.",
                $"Press **{DiscordText.AskSwitchLabel(AnimeLanguage.Dub)}** or **{DiscordText.AskSwitchLabel(AnimeLanguage.Sub)}**."),
            Next = HelpLines.Of(
                "An admin approves or denies it, and you're told either way.",
                "New and missing episodes come in the new language."),
            GoodToKnow = HelpLines.Of(
                "A show is one language for everyone, so an admin decides.",
                "Episodes already downloaded stay as they are.")
        };

        private static HelpGuide Version(HelpViewer viewer) => new("version", "A certain version", viewer.Versions.Contains(ContentType.Movie) ? "Such as a director's cut." : "Such as extended episodes.")
        {
            Title = "How to ask for a certain version",
            Steps = HelpLines.Of(
                Ask,
                "Pick the type, then type the title and send it.",
                $"Pick it from the results. {OneMatch}",
                $"Open the **{DiscordText.VersionLabel}** menu on the card and pick the one you want.",
                "Finish your request as usual."),
            Next = HelpLines.Of(KeepsChanging),
            GoodToKnow = HelpLines.Of(
                "The menu can take a moment to appear. Wait for it before you press anything on the card.",
                "It's only there when there's more than one version to pick from.")
        };

        private static HelpGuide ById(HelpViewer viewer)
        {
            var site = (viewer.Movies, viewer.Shows) switch
            {
                (true, true) => "themoviedb.org for a movie, or thetvdb.com for a show",
                (true, _) => "themoviedb.org",
                _ => "thetvdb.com"
            };
            var forms = HelpLines.Of(
                "For a movie, type `tmdb:` and the number, such as `tmdb:603`.".When(viewer.Movies),
                "For a show, type `tvdb:` and the number, such as `tvdb:12345`.".When(viewer.Shows));

            return new("id", "Something you can't find", "Search by its ID.")
            {
                Title = "How to search by ID",
                Steps = HelpLines.Of(
                    $"Find the title on {site}.",
                    "Copy its ID number.",
                    $"{Type("request")} and pick the type.",
                    string.Join(" ", forms),
                    "Send it, and carry on as usual.")
            };
        }
    }
}
