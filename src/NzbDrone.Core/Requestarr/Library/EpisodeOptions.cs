using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;

namespace Requestarr.Core.Library
{
    // A show's seasons and a season's episodes as a card's menus offer them, each by its number.
    public static class EpisodeOptions
    {
        public static List<InteractionSelectOption> Seasons(IReadOnlyList<EpisodeInfo> episodes) =>
            episodes.Select(e => e.SeasonNumber).Distinct().OrderBy(s => s)
                .Select(s => new InteractionSelectOption(s == 0 ? DiscordText.Specials : DiscordText.SeasonLabel(s), s.ToString())).ToList();

        public static List<InteractionSelectOption> Episodes(IReadOnlyList<EpisodeInfo> episodes, int? season) =>
            episodes.Where(e => e.SeasonNumber == season).OrderBy(e => e.EpisodeNumber)
                .Select(e => new InteractionSelectOption(DiscordLimits.Truncate(DiscordText.EpisodeChoice(e.EpisodeNumber, e.Title), DiscordLimits.OptionLabelLength), e.EpisodeNumber.ToString())).ToList();
    }
}
