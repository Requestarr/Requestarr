using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;
using Requestarr.Core.Discord;
using Requestarr.Core.Discord.Interactions;

namespace Requestarr.Core.Announcements
{
    // The message that a newer version is out: what's in it, and what an admin has to do before upgrading.
    public static class NewVersionText
    {
        public const string ReadChangesRoute = "newversions";
        public const string HowToUpdateLabel = "How to update";
        public const string NoneLeft = "This server has the newest version.";
        public const string NotReadNow = "The changes can't be read right now. Try again later.";

        // A version admins must act on first says so in a For admins line led by this (docs/development.md#versions).
        public const string UpgradeLead = "**Before you upgrade:**";

        private const string Guides = "https://github.com/Requestarr/Requestarr/blob";
        private const string ProductionGuide = $"{Guides}/main/docs/setup-guide.md#34-updating";
        private const string BetaGuide = $"{Guides}/staging/docs/setup-guide.md#34-updating";

        public static InteractionReply Message(NewVersions found, bool isBeta)
        {
            var parts = new[] { Summary(found.Versions), BeforeYouUpgrade(found.Versions), NewComposeFile(found.Versions, isBeta) };

            return new InteractionReply
            {
                Embeds = new List<InteractionEmbed>
                {
                    new()
                    {
                        Title = $"Requestarr {Shown(found.Versions[0].Version, isBeta)} is out",
                        Description = DiscordLimits.Truncate(string.Join("\n", parts.Where(p => p != null)), VersionCards.CardTextLength),
                        Color = VersionCards.AdminsColor
                    }
                },
                Buttons = new List<InteractionButton>
                {
                    new() { CustomId = ReadChangesRoute, Label = DiscordText.ReadChangesLabel, Style = ButtonStyle.Secondary },
                    new() { Label = HowToUpdateLabel, Url = GuideFor(isBeta) }
                },
                Quiet = true
            };
        }

        public static string GuideFor(bool isBeta) => isBeta ? BetaGuide : ProductionGuide;

        // Every release is a minor up, so two numbers name it; beta builds share theirs.
        private static string Shown(Version version, bool isBeta) => isBeta ? BuildInfo.Display(version) : $"{version.Major}.{version.Minor}";

        // As version cards say it, without what's told apart below. Null when that's all there is.
        private static string Summary(IReadOnlyList<ChangelogVersion> versions)
        {
            var lines = versions.SelectMany(v => v.Admins.Concat(v.Users)).Select(l => l.Text).Where(t => !IsUpgradeLine(t) && !VersionCards.IsComposeLine(t)).ToList();

            if (lines.Count == 0)
            {
                return null;
            }

            var others = lines.Count - 1;

            return $"{VersionCards.MainChange(lines[0])}{(others > 0 ? $", and {DiscordText.Plural(others, "more change")}" : string.Empty)}.";
        }

        private static string BeforeYouUpgrade(IReadOnlyList<ChangelogVersion> versions)
        {
            var needed = versions.Reverse()
                .SelectMany(v => v.Admins.Where(l => IsUpgradeLine(l.Text)).Select(l => (v.Version, Text: l.Text[UpgradeLead.Length..].Trim().FirstCharToUpper())))
                .ToList();

            return needed.Count switch
            {
                0 => null,
                1 => $"{UpgradeLead} {needed[0].Text}",
                _ => string.Join("\n", needed.Select(n => $"- **{BuildInfo.Display(n.Version)}:** {n.Text}").Prepend(UpgradeLead))
            };
        }

        // The newest one's file replaces those before it.
        private static string NewComposeFile(IReadOnlyList<ChangelogVersion> versions, bool isBeta) => versions.FirstOrDefault(VersionCards.NeedsCompose) is { } version
            ? DiscordText.NewComposeFile(VersionCards.ComposeFile(version.Version, isProduction: !isBeta))
            : null;

        private static bool IsUpgradeLine(string line) => line.StartsWith(UpgradeLead, StringComparison.Ordinal);
    }
}
