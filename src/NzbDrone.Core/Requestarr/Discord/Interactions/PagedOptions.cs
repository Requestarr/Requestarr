using System;
using System.Collections.Generic;
using System.Linq;

namespace Requestarr.Core.Discord.Interactions
{
    // A menu with more choices than Discord shows at once: a page at a time, with Earlier and Later around it. Those two
    // carry "page:{number}" as their value.
    public static class PagedOptions
    {
        private const string PageValue = "page";
        private const int PerPage = DiscordLimits.ChoicesPerMenu - 2;

        // The page a menu's value asks for, or null when it's a pick.
        public static int? PageOf(string value) =>
            value?.StartsWith(PageValue + ":", StringComparison.Ordinal) == true && int.TryParse(value[(PageValue.Length + 1)..], out var page) ? page : null;

        // The page a choice is on, by its place in the whole list.
        public static int PageWith(int index, int count) => count <= DiscordLimits.ChoicesPerMenu ? 0 : Math.Max(index, 0) / PerPage;

        // Up to a menu's worth at once; a longer list a page at a time. Picked is marked as chosen.
        public static List<InteractionSelectOption> Page(IReadOnlyList<InteractionSelectOption> all, int page, string picked)
        {
            var marked = all.Select(o => o with { Default = o.Value == picked }).ToList();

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
