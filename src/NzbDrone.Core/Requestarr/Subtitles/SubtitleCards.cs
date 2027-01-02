using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Discord.Waiting;
using Requestarr.Core.Library;
using Requestarr.Core.Requests;

namespace Requestarr.Core.Subtitles
{
    // The custom IDs of /subtitles: its card's menus and buttons, and the form that asks for another language.
    public static class SubtitleRoutes
    {
        public const string Command = "subtitles";

        // Which of several titles a typed one meant.
        public const string Title = "subtitles-title";

        public const string Season = "subtitles-season";
        public const string Episode = "subtitles-episode";
        public const string Language = "subtitles-language";
        public const string Type = "subtitles-type";
        public const string Go = "subtitles-go";
        public const string Cancel = "subtitles-cancel";
        public const string Info = "subtitles-info";
        public const string OtherLanguage = "subtitles-other";
        public const string LanguageField = "language";
    }

    // What's picked on the card so far, kept in its custom IDs. Episode: null for all of the season's. Language (its code)
    // and Type: null for the server's default.
    public record SubtitlePick(int BackendId, int ItemId, int? Season, int? Episode, string Language, string Type, int SeasonPage, int EpisodePage)
    {
        private const string Unset = "-";

        public string Id => string.Join(":", BackendId, ItemId, Text(Season), Text(Episode), Language ?? Unset, Type ?? Unset, SeasonPage, EpisodePage);

        public static SubtitlePick Parse(IReadOnlyList<string> args)
        {
            if (args.Count < 8 || !int.TryParse(args[0], out var backendId) || !int.TryParse(args[1], out var itemId))
            {
                return null;
            }

            return new SubtitlePick(backendId, itemId, Number(args[2]), Number(args[3]), Known(args[4]), Known(args[5]), Number(args[6]) ?? 0, Number(args[7]) ?? 0);
        }

        private static string Text(int? value) => value?.ToString() ?? Unset;

        private static string Known(string text) => text == Unset ? null : text;

        private static int? Number(string text) => int.TryParse(text, out var number) ? number : null;
    }

    // The card only the member sees: a show's season and episode, then the language and the type, each starting on what
    // most people want, so Get subtitles works at once.
    public static class SubtitleCards
    {
        public const string DefaultValue = "default";
        public const string OtherValue = "other";
        public const string AllValue = "all";

        // Note: a line under the title, or null.
        public static InteractionReply Card(SubtitleView view, SubtitlePick pick, string note = null)
        {
            var menus = new List<InteractionSelectMenu>();

            if (view.IsShow)
            {
                var episodes = EpisodeOptions.Episodes(view.Episodes, pick.Season).Prepend(new InteractionSelectOption(SubtitleText.AllEpisodes, AllValue)).ToList();
                menus.Add(Menu(SubtitleRoutes.Season, pick, PagedOptions.Page(EpisodeOptions.Seasons(view.Episodes), pick.SeasonPage, pick.Season?.ToString()), SubtitleText.SeasonPlaceholder));
                menus.Add(Menu(SubtitleRoutes.Episode, pick, PagedOptions.Page(episodes, pick.EpisodePage, pick.Episode?.ToString() ?? AllValue), SubtitleText.EpisodePlaceholder));
            }

            menus.Add(Menu(SubtitleRoutes.Language, pick, Languages(view, pick), SubtitleText.LanguagePlaceholder));
            menus.Add(Menu(SubtitleRoutes.Type, pick, Types(view, pick), SubtitleText.TypePlaceholder));

            var heading = SubtitleText.CardText(DiscordText.TitleAndKind(Titles.WithYear(view.Item.Title, view.Item.Year), view.Key.Type));

            return OpenCardLook.Box(note == null ? heading : $"{heading}\n{note}", new InteractionReply
            {
                Ephemeral = true,
                SelectMenu = menus[0],
                MoreMenus = menus.Skip(1).ToList(),
                Buttons = new List<InteractionButton>
                {
                    new() { CustomId = $"{SubtitleRoutes.Go}:{pick.Id}", Label = SubtitleText.GetLabel, Style = ButtonStyle.Success },
                    new() { CustomId = SubtitleRoutes.Cancel, Label = SubtitleText.CancelLabel, Style = ButtonStyle.Secondary },
                    new() { CustomId = SubtitleRoutes.Info, Label = SubtitleText.InfoLabel, Style = ButtonStyle.Secondary }
                }
            });
        }

        // The server's default, the common ones, the one picked by typing it, and Another language.
        private static List<InteractionSelectOption> Languages(SubtitleView view, SubtitlePick pick)
        {
            var picked = pick.Language != null && SubtitleLanguages.Common.All(l => l.Code != pick.Language)
                ? new[] { new SubtitleLanguage(pick.Language, view.LanguageName) }
                : Enumerable.Empty<SubtitleLanguage>();

            return SubtitleLanguages.Common.Concat(picked)
                .Select(l => new InteractionSelectOption(l.Name, l.Code, Default: l.Code == pick.Language))
                .Prepend(new InteractionSelectOption(SubtitleText.ServerDefault(view.DefaultLanguageName), DefaultValue, Default: pick.Language == null))
                .Append(new InteractionSelectOption(SubtitleText.AnotherLanguage, OtherValue)).ToList();
        }

        private static List<InteractionSelectOption> Types(SubtitleView view, SubtitlePick pick) =>
            SubtitleTypes.Choices.Select(t => new InteractionSelectOption(t.Name, t.Key, Default: t.Key == pick.Type))
                .Prepend(new InteractionSelectOption(SubtitleText.ServerDefault(SubtitleTypes.NameOf(view.Defaults.Type)), DefaultValue, Default: pick.Type == null)).ToList();

        private static InteractionSelectMenu Menu(string route, SubtitlePick pick, List<InteractionSelectOption> options, string placeholder) =>
            new() { CustomId = $"{route}:{pick.Id}", Placeholder = placeholder, Options = options };
    }
}
