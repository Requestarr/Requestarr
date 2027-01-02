using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Discord.Waiting;
using Requestarr.Core.Library;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // The custom IDs of /repair and its card.
    public static class RepairRoutes
    {
        public const string Command = "repair";

        // Which of several titles a typed one meant.
        public const string Title = "repair-title";

        public const string Season = "repair-season";
        public const string Episode = "repair-episode";
        public const string Reason = "repair-reason";
        public const string Go = "repair-go";
        public const string Cancel = "repair-cancel";
    }

    // What's picked on the card so far, kept in its custom IDs. Season and Episode: null for all of them.
    public record RepairState(int BackendId, int ItemId, int? Season, int? Episode, RepairReason? Reason, int SeasonPage, int EpisodePage)
    {
        private const string Unset = "-";

        public string Id => string.Join(":", BackendId, ItemId, Text(Season), Text(Episode), Text((int?)Reason), SeasonPage, EpisodePage);

        public static RepairState Start(LibraryKey title) => new(title.BackendId, title.ItemId, null, null, null, 0, 0);

        public static RepairState Parse(IReadOnlyList<string> args)
        {
            if (args.Count < 7 || !int.TryParse(args[0], out var backendId) || !int.TryParse(args[1], out var itemId))
            {
                return null;
            }

            return new RepairState(backendId, itemId, Number(args[2]), Number(args[3]), ReasonOf(args[4]), Number(args[5]) ?? 0, Number(args[6]) ?? 0);
        }

        // Null for one that isn't in the menu.
        public static RepairReason? ReasonOf(string value) =>
            Number(value) is { } number && RepairText.Reasons.Any(r => (int)r.Reason == number) ? (RepairReason)number : null;

        private static string Text(int? value) => value?.ToString() ?? Unset;

        private static int? Number(string text) => int.TryParse(text, out var number) ? number : null;
    }

    // The card only the member sees: for a show, which episodes; then what's wrong, Repair and Cancel.
    public static class RepairCards
    {
        public const string AllValue = "all";

        // Episodes: a show's downloaded ones; none for anything else. Title: with its kind.
        public static InteractionReply Card(string title, ContentType type, IReadOnlyList<EpisodeInfo> episodes, RepairState state, string server)
        {
            var menus = new List<InteractionSelectMenu>();

            if (type == ContentType.Tv)
            {
                menus.Add(Menu(RepairRoutes.Season, state, WithAll(EpisodeOptions.Seasons(episodes), state.SeasonPage, state.Season), RepairText.SeasonPlaceholder));

                if (state.Season != null)
                {
                    menus.Add(Menu(RepairRoutes.Episode, state, WithAll(EpisodeOptions.Episodes(episodes, state.Season), state.EpisodePage, state.Episode), RepairText.EpisodePlaceholder));
                }
            }

            var reasons = RepairText.Reasons.Select(r => new InteractionSelectOption(r.Label, ((int)r.Reason).ToString(), Default: r.Reason == state.Reason)).ToList();
            menus.Add(Menu(RepairRoutes.Reason, state, reasons, DiscordLimits.Truncate(RepairText.ReasonPlaceholder(server), DiscordLimits.PlaceholderLength)));

            return OpenCardLook.Box(RepairText.CardText(title), new InteractionReply
            {
                Ephemeral = true,
                SelectMenu = menus[0],
                MoreMenus = menus.Skip(1).ToList(),
                Buttons = new List<InteractionButton>
                {
                    new() { CustomId = $"{RepairRoutes.Go}:{state.Id}", Label = RepairText.CardLabel, Style = ButtonStyle.Primary },
                    new() { CustomId = RepairRoutes.Cancel, Label = RepairText.CancelLabel, Style = ButtonStyle.Secondary }
                }
            });
        }

        private static List<InteractionSelectOption> WithAll(IEnumerable<InteractionSelectOption> options, int page, int? picked) =>
            PagedOptions.Page(options.Prepend(new InteractionSelectOption(RepairText.AllEpisodes, AllValue)).ToList(), page, picked?.ToString() ?? AllValue);

        private static InteractionSelectMenu Menu(string route, RepairState state, List<InteractionSelectOption> options, string placeholder) =>
            new() { CustomId = $"{route}:{state.Id}", Placeholder = placeholder, Options = options };
    }
}
