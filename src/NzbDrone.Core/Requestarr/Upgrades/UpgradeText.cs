using System;

namespace Requestarr.Core.Upgrades
{
    // What /upgrade says, to the member and on its admin card (the wording the owner approved, 2026-12-20).
    public static class UpgradeText
    {
        public const string Command = "Get a better-quality copy of a movie, show or artist";
        public const string OptionTitle = "The title, from the whole library";
        public const string TitleNotFound = "That title isn't in the library. Pick one from the list as you type.";
        public const string AskNotFound = "That upgrade ask is gone.";
        public const string ChoiceGone = "That choice isn't available any more. Run /upgrade again.";
        public const string PickFirst = "Pick something to change first.";
        public const string Working = "One moment…";

        // The card.
        public const string ResolutionPlaceholder = "Resolution";
        public const string QualityPlaceholder = "Quality";
        public const string UpgradeLabel = "Upgrade";
        public const string NeedsOk = " (an admin will need to OK it)";

        public static string CardText(string title, TieredProfile from) => $"**Upgrade {title}**\nYou have: {from.Label}{Meaning(from)}";

        public static string Keep(TieredProfile from) => $"Keep {from.Quality?.Text ?? from.Label}";

        public static string KeepTier(string tier) => $"Keep {UpgradeTiers.Display(tier)}";

        public static string Upgrading(string title, string to) => $"Upgrading {title} to {to}. It'll swap in when it's found.";

        public static string Asked(UpgradeOption option) => option.Within
            ? $"A better {TierName(option.To.Tier)} copy needs an admin's OK. Asked. You'll hear back here."
            : $"Going to {TierName(option.To.Tier)} needs an admin's OK. Asked. You'll hear back here.";

        public static string AlreadyBest(string title) => $"{title} is already the best quality this server keeps.";

        // To the admin who approves an ask the title has caught up with; Deny closes it.
        public static string AlreadyThere(string title, string to) => $"{title} is already {to} or better, so there's nothing to upgrade.";

        public static string UnknownQuality(string title) => $"Can't tell what quality {title} is, so it can't be upgraded.";

        public static string AlreadyAsked(string title) => $"An upgrade for {title} is already waiting for an admin.";

        public static string AppUnavailable(string instance) => $"{instance} couldn't be reached, so nothing changed. Try again in a minute.";

        public static string AskCard(UpgradeAsk ask, string asker, string instance) =>
            $"⬆️ **Upgrade asked** by {asker}\n**{ask.Title}** on {instance}: {ask.FromLabel} → {ask.ToLabel}";

        public static string AskWaitingSince(UpgradeAsk ask, string asker, string instance) =>
            $"⬆️ {asker} asks to upgrade **{ask.Title}** on {instance ?? "a removed connection"}: {ask.FromLabel} → {ask.ToLabel}, since <t:{new DateTimeOffset(DateTime.SpecifyKind(ask.Asked, DateTimeKind.Utc)).ToUnixTimeSeconds()}:R>";

        public static string AskDecidedCard(UpgradeAsk ask, string asker, string by) =>
            $"{(ask.Status == UpgradeAskStatus.Approved ? "✅ **Upgrade approved**" : "❌ **Upgrade denied**")} by {by ?? "an admin"}\n**{ask.Title}**: {ask.FromLabel} → {ask.ToLabel}, asked by {asker}";

        public static string AskAlreadyDecided(UpgradeAsk ask) =>
            ask.Status == UpgradeAskStatus.Approved ? $"The upgrade of {ask.Title} was already approved." : $"The upgrade of {ask.Title} was already denied.";

        public static string ApprovedNotice(UpgradeAsk ask) => $"An admin approved it. {Upgrading(ask.Title, ask.ToLabel)}";

        public static string DeniedNotice(UpgradeAsk ask) => $"An admin said no to upgrading {ask.Title} to {ask.ToLabel}.";

        public static string Approved(UpgradeAsk ask) => $"Approved: {ask.Title} goes to {ask.ToLabel}.";

        public static string Denied(UpgradeAsk ask, string asker) => $"Denied: {ask.Title} stays at {ask.FromLabel}. {asker} has been told.";

        public static string Finished(string name, string quality) => $"The upgrade is in: **{name}** is now {quality}.";

        // Nothing came in the connection's time. Has: what the member still has, null when there's no copy yet.
        public static string NothingBetter(string title, int days, string has) =>
            $"No better copy of {title} turned up in {Days(days)}." + (has == null ? string.Empty : $" You still have {has}.");

        // In the admins' feed.
        public const string FeedWaiting = "waiting for an admin";
        public const string FeedSearching = "searching";
        public const string FeedReplaced = "stopped: another upgrade of it was asked for";

        // The app couldn't be read, so what it has isn't known.
        public const string FeedWhyUnread = "wants a better copy";

        public static string FeedWhy(string from, string to) => $"has {from}, wants {to}";

        public static string FeedApproved(string by) => $"approved by {by ?? "an admin"}, searching";

        public static string FeedDenied(string by) => $"denied by {by ?? "an admin"}";

        public static string FeedDone(string quality) => $"the better copy is in: {quality}";

        public static string FeedNothing(int days) => $"nothing better turned up in {Days(days)}";

        // Its quality profile was changed there, or it was removed.
        public static string FeedLeft(string instance) => $"stopped: the title was changed or removed in {instance}";

        public static string FeedAway(string instance) => $"nothing changed: {instance} can't be reached";

        public static string FeedDisconnected(string instance) => $"stopped: {instance} was removed from Requestarr";

        private static string Days(int days) => days == 1 ? "1 day" : $"{days} days";

        // A profile's meaning, when its name has one: " (streaming copy)".
        private static string Meaning(TieredProfile profile) => string.IsNullOrEmpty(profile.Quality?.Meaning) ? string.Empty : $" ({profile.Quality.Meaning})";

        // 2160p is what members call 4K; Lidarr's tiers read in lower case in a sentence.
        private static string TierName(string tier) => tier switch
        {
            UpgradeTiers.Uhd => "4K",
            UpgradeTiers.Lossless or UpgradeTiers.Lossy => tier.ToLowerInvariant(),
            _ => tier
        };
    }

    // The custom IDs of /upgrade and its ask's card.
    public static class UpgradeRoutes
    {
        public const string Command = "upgrade";
        public const string Approve = "upgrade-approve";
        public const string Deny = "upgrade-deny";

        // Which of several titles a typed one meant.
        public const string Title = "upgrade-title";

        // The member's card: the resolution and quality menus, Upgrade and Cancel.
        public const string Tier = "upgrade-tier";
        public const string Quality = "upgrade-quality";
        public const string Go = "upgrade-go";
        public const string Cancel = "upgrade-cancel";
    }
}
