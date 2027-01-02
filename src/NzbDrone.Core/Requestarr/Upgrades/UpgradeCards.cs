using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Discord.Waiting;

namespace Requestarr.Core.Upgrades
{
    // The member's /upgrade card, seen only by them (the owner's approved mockup, 2026-12-21). Sonarr and Radarr: a
    // Resolution menu, "Keep" their own and each higher one the setting allows, shown when there is one; and a Quality
    // menu for the resolution picked, only versions above theirs. Lidarr: one Quality menu, no Keep. The best offered is
    // picked to start with; a menu with nothing above the member's copy isn't shown. Upgrade and Cancel under them.
    public static class UpgradeCards
    {
        public const string KeepValue = "keep";

        // Tier: the resolution picked, the title's own when null. Pick: a profile's ID, KeepValue, or null for the best.
        public static InteractionReply Card(UpgradeView view, bool music, int? tier, string pick)
        {
            var menu = view.Menu;
            var shownTier = music ? menu.From.TierIndex : tier ?? StartTier(menu);
            var options = music ? menu.Options : menu.In(shownTier);
            var picked = Picked(options, pick);
            var state = $"{view.Instance.Id}:{view.ItemId}";
            var menus = new List<InteractionSelectMenu>();

            if (!music && menu.HigherTiers.Count > 0)
            {
                menus.Add(ResolutionMenu(menu, shownTier, state));
            }

            if (options.Count > 0)
            {
                menus.Add(QualityMenu(options, picked, keep: music || shownTier != menu.From.TierIndex ? null : menu.From, $"{UpgradeRoutes.Quality}:{state}:{shownTier}"));
            }

            return OpenCardLook.Box(UpgradeText.CardText(DiscordText.TitleAndKind(view.Title, DiscordText.TypeOf(view.Instance)), menu.From), new InteractionReply
            {
                Ephemeral = true,
                SelectMenu = menus.FirstOrDefault(),
                MoreMenus = menus.Skip(1).ToList(),
                Buttons = new List<InteractionButton>
                {
                    new() { CustomId = $"{UpgradeRoutes.Go}:{state}:{picked?.ToString() ?? KeepValue}", Label = UpgradeText.UpgradeLabel, Style = ButtonStyle.Primary },
                    new() { CustomId = UpgradeRoutes.Cancel, Label = DiscordText.CancelLabel, Style = ButtonStyle.Secondary }
                }
            });
        }

        // The member's own resolution when there's a better copy in it, else the next one up: the card opens on a pick.
        private static int StartTier(UpgradeMenu menu) => menu.In(menu.From.TierIndex).Count > 0 ? menu.From.TierIndex : menu.HigherTiers[0];

        // The profile picked: the one named if it's offered, none for Keep, else the best offered.
        private static int? Picked(IReadOnlyList<UpgradeOption> options, string pick)
        {
            if (pick == KeepValue)
            {
                return null;
            }

            if (int.TryParse(pick, out var id) && options.Any(o => o.To.Id == id))
            {
                return id;
            }

            return options.Count > 0 ? options[0].To.Id : null;
        }

        private static InteractionSelectMenu ResolutionMenu(UpgradeMenu menu, int shownTier, string state)
        {
            var tiers = menu.HigherTiers.Select(index => menu.In(index)[0])
                .Select(o => new InteractionSelectOption(UpgradeTiers.Display(o.To.Tier) + (o.NeedsApproval ? UpgradeText.NeedsOk : string.Empty), o.To.TierIndex.ToString(), Default: o.To.TierIndex == shownTier));

            return new InteractionSelectMenu
            {
                CustomId = $"{UpgradeRoutes.Tier}:{state}",
                Placeholder = UpgradeText.ResolutionPlaceholder,
                Options = tiers.Prepend(new InteractionSelectOption(UpgradeText.KeepTier(menu.From.Tier), menu.From.TierIndex.ToString(), Default: shownTier == menu.From.TierIndex)).ToList()
            };
        }

        // Keep: the member's own copy, offered first, when the menu is for their own resolution.
        private static InteractionSelectMenu QualityMenu(IReadOnlyList<UpgradeOption> options, int? picked, TieredProfile keep, string customId)
        {
            var choices = options.Select(o => new InteractionSelectOption(Name(o) + (o.NeedsApproval ? UpgradeText.NeedsOk : string.Empty), o.To.Id.ToString(), Default: o.To.Id == picked)).ToList();

            if (keep != null)
            {
                choices.Insert(0, new InteractionSelectOption(UpgradeText.Keep(keep), KeepValue, Default: picked == null));
            }

            return new InteractionSelectMenu { CustomId = customId, Placeholder = UpgradeText.QualityPlaceholder, Options = choices };
        }

        private static string Name(UpgradeOption option) => option.To.Quality?.Text ?? option.To.Label;
    }
}
