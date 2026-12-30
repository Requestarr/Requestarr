using System;
using System.Collections.Generic;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Help
{
    // What admins' help says of this server, looked up each time a card opens. Members: everything a member could have here.
    public record AdminHelpViewer(HelpViewer Members)
    {
        // The apps connected, as "Sonarr".
        public IReadOnlyList<string> Apps { get; init; } = Array.Empty<string>();

        // How long someone who was denied waits before asking again; 0: they don't.
        public int DaysToAskAgain { get; init; } = Access.AccessSettings.DefaultDenialCooldownDays;

        // How long whoever asked for a title has to answer when an admin wants to remove it.
        public string RequesterHas { get; init; } = DiscordText.Plural(Removals.RemovalSettings.DefaultRequesterTimeoutDays, "day");

        public int PollMinutes { get; init; } = Availability.AvailabilitySettingsStore.DefaultPollMinutes;

        // The part on updating in this kind of server's guide.
        public string UpdateGuide { get; init; } = Announcements.NewVersionText.GuideFor(isBeta: false);

        public string AdminRole { get; init; } = RoleOf(null);

        public HelpChannels Channels => Members.Channels;

        // The kinds connected; every kind an access menu is there for until one is.
        public IReadOnlyCollection<ContentType> Kinds => Members.CanAsk ? Members.Kinds : ContentTypes.Offered;

        // The role itself once Requestarr knows it, its usual name until then.
        public static string RoleOf(DiscordGuildConfig config) =>
            string.IsNullOrEmpty(config?.AdminRoleId) ? $"**{DiscordSettings.DefaultAdminRoleName}**" : $"<@&{config.AdminRoleId}>";
    }
}
