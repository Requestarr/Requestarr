using System;
using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Users;

namespace Requestarr.Core.BadEpisodes
{
    // The picks on a /replace card so far, carried in its menus' and buttons' custom IDs: the title on its connection,
    // then the season and episode (TV) or the album and track (music; track 0 is the whole album), the reason, and which
    // page of each long menu shows.
    public record ReplaceState(int BackendId, int ItemId, int? Part, int? Piece, string Reason, int PartPage, int PiecePage)
    {
        private const string Unset = "-";

        public string Id => $"{BackendId}:{ItemId}:{Text(Part)}:{Text(Piece)}:{Reason ?? Unset}:{PartPage}:{PiecePage}";

        public static ReplaceState Start(int backendId, int itemId) => new(backendId, itemId, null, null, null, 0, 0);

        public static ReplaceState Parse(IReadOnlyList<string> args)
        {
            if (args.Count < 7 || !int.TryParse(args[0], out var backendId) || !int.TryParse(args[1], out var itemId))
            {
                return null;
            }

            return new ReplaceState(backendId, itemId, Number(args[2]), Number(args[3]), args[4] == Unset ? null : args[4], Number(args[5]) ?? 0, Number(args[6]) ?? 0);
        }

        private static string Text(int? value) => value?.ToString() ?? Unset;

        private static int? Number(string value) => int.TryParse(value, out var number) ? number : null;
    }

    // What a /replace card shows: the title and the parts of it with files to pick from. Parts: a show's seasons or an
    // artist's albums; Pieces: the picked season's episodes or the picked album's tracks (the whole album first).
    public record ReplaceView(string Title, ContentType Type, IReadOnlyList<InteractionSelectOption> Parts, IReadOnlyList<InteractionSelectOption> Pieces);

    // The member's /replace card, seen only by them: TV asks the season, then the episode; music the album, then the
    // whole album or one track; a movie nothing. Then the reason, then Replace and Cancel.
    public static class ReplaceCards
    {
        public const string PageValue = "page";

        // A long menu shows this many at a time, with Earlier and Later around them.
        private const int PerPage = DiscordLimits.ChoicesPerMenu - 2;

        public static InteractionReply Card(ReplaceView view, ReplaceState state, IReadOnlyList<(string Value, string Label)> reasons)
        {
            var menus = new List<InteractionSelectMenu>();

            if (view.Type != ContentType.Movie)
            {
                menus.Add(Menu(ReplaceRoutes.Part, state, Paged(view.Parts, state.PartPage, state.Part), view.Type == ContentType.Tv ? DiscordText.ReplaceSeasonPlaceholder : DiscordText.ReplaceAlbumPlaceholder));

                if (state.Part != null && view.Pieces.Count > 0)
                {
                    menus.Add(Menu(ReplaceRoutes.Piece, state, Paged(view.Pieces, state.PiecePage, state.Piece), view.Type == ContentType.Tv ? DiscordText.ReplaceEpisodePlaceholder : DiscordText.ReplaceTrackPlaceholder));
                }
            }

            var reasonOptions = reasons.Select(r => new InteractionSelectOption(r.Label, r.Value, Default: r.Value == state.Reason)).ToList();
            menus.Add(Menu(ReplaceRoutes.Reason, state, reasonOptions, DiscordText.ReplaceReasonPlaceholder));

            return new InteractionReply
            {
                Content = DiscordText.ReplaceCardText(view.Title),
                Ephemeral = true,
                SelectMenu = menus[0],
                MoreMenus = menus.Skip(1).ToList(),
                Buttons = new List<InteractionButton>
                {
                    new() { CustomId = $"{ReplaceRoutes.Go}:{state.Id}", Label = DiscordText.ReplaceLabel, Style = ButtonStyle.Danger },
                    new() { CustomId = ReplaceRoutes.Cancel, Label = DiscordText.CancelLabel, Style = ButtonStyle.Secondary }
                }
            };
        }

        // Whether the card has everything Replace needs.
        public static bool Complete(ReplaceState state, ContentType type) => state.Reason != null && (type == ContentType.Movie || (state.Part != null && state.Piece != null));

        // A menu's value: a page of it to show, or a pick.
        public static int? PageOf(string value) =>
            value?.StartsWith(PageValue + ":", StringComparison.Ordinal) == true && int.TryParse(value[(PageValue.Length + 1)..], out var page) ? page : null;

        private static InteractionSelectMenu Menu(string route, ReplaceState state, List<InteractionSelectOption> options, string placeholder) =>
            new() { CustomId = $"{route}:{state.Id}", Placeholder = placeholder, Options = options };

        // Up to a menu's worth at once; a longer list a page at a time, with Earlier and Later to move.
        private static List<InteractionSelectOption> Paged(IReadOnlyList<InteractionSelectOption> all, int page, int? picked)
        {
            var marked = all.Select(o => o with { Default = o.Value == picked?.ToString() }).ToList();

            if (marked.Count <= DiscordLimits.ChoicesPerMenu)
            {
                return marked;
            }

            var last = (marked.Count - 1) / PerPage;
            var shown = Math.Clamp(page, 0, last);
            var options = marked.Skip(shown * PerPage).Take(PerPage).ToList();

            if (shown > 0)
            {
                options.Insert(0, new InteractionSelectOption(DiscordText.EarlierChoice, $"{PageValue}:{shown - 1}"));
            }

            if (shown < last)
            {
                options.Add(new InteractionSelectOption(DiscordText.LaterChoice, $"{PageValue}:{shown + 1}"));
            }

            return options;
        }
    }
}
