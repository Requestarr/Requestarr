using System.Collections.Generic;
using System.Linq;
using Discord;

namespace Requestarr.Core.Discord.Gateway
{
    // Six commands, and the optional ones there are now (OptionalCommands), registered on the one configured server
    // (registering replaces everything, so older commands disappear):
    //   /request {type} {query}  for everyone; type is autocompleted from the caller's access.
    //   /history                 a member's own imported requests in their channel, once.
    //   /replace {type} {title} {reason} [season] [episode] [album] [track] [note]  a member replaces a bad copy of an
    //                            episode, a movie or music; everything but the reason is autocompleted from the library.
    //   /upgrade {type} {title}  a member asks for a better-quality copy of a library title.
    //   /repair {title}          a member has a title put right on the media server; only while one is connected.
    //   /subtitles {title}       a member gets subtitles for something downloaded; only while a subtitle app is connected.
    //   /help                    user help, for everyone.
    //   /admin user|requests|history|help Manage Server default permission, so non-admins never see it.
    // Visibility is cosmetic: Requestarr re-checks admin and channel on every use.
    public static class DiscordCommandDefinitions
    {
        public static readonly IReadOnlyList<string> AdminOnly = new[] { "admin" };

        public static IReadOnlyList<ApplicationCommandProperties> Build(OptionalCommands optional)
        {
            var request = new SlashCommandBuilder()
                .WithName("request")
                .WithDescription(DiscordText.Commands.RequestOne)
                .WithContextTypes(InteractionContextType.Guild)
                .AddOption(new SlashCommandOptionBuilder().WithName("type").WithDescription(DiscordText.Commands.OptionRequestType)
                    .WithType(ApplicationCommandOptionType.String).WithRequired(true).WithAutocomplete(true))
                .AddOption(new SlashCommandOptionBuilder().WithName("query").WithDescription(DiscordText.Commands.OptionRequestQuery)
                    .WithType(ApplicationCommandOptionType.String).WithRequired(true).WithMaxLength(100));

            var history = new SlashCommandBuilder()
                .WithName("history")
                .WithDescription(DiscordText.Commands.History)
                .WithContextTypes(InteractionContextType.Guild);

            // Title only: the rest is picked on a card (ReplaceCards, UpgradeCards).
            var replace = new SlashCommandBuilder()
                .WithName(BadEpisodes.ReplaceRoutes.Command)
                .WithDescription(DiscordText.Commands.Replace)
                .WithContextTypes(InteractionContextType.Guild)
                .AddOption(Autocompleted(Handlers.LibraryTitleOption.Name, DiscordText.Commands.OptionReplaceTitle));

            var upgrade = new SlashCommandBuilder()
                .WithName(Upgrades.UpgradeRoutes.Command)
                .WithDescription(Upgrades.UpgradeText.Command)
                .WithContextTypes(InteractionContextType.Guild)
                .AddOption(Autocompleted(Handlers.LibraryTitleOption.Name, Upgrades.UpgradeText.OptionTitle));

            var repair = new SlashCommandBuilder()
                .WithName(MediaServers.RepairRoutes.Command)
                .WithDescription(MediaServers.RepairText.Command)
                .WithContextTypes(InteractionContextType.Guild)
                .AddOption(Autocompleted(Handlers.LibraryTitleOption.Name, MediaServers.RepairText.OptionTitle));

            var getSubtitles = new SlashCommandBuilder()
                .WithName(Subtitles.SubtitleRoutes.Command)
                .WithDescription(Subtitles.SubtitleText.Command)
                .WithContextTypes(InteractionContextType.Guild)
                .AddOption(Autocompleted(Handlers.LibraryTitleOption.Name, Subtitles.SubtitleText.OptionTitle));

            var help = new SlashCommandBuilder()
                .WithName("help")
                .WithDescription(DiscordText.Commands.Help)
                .WithContextTypes(InteractionContextType.Guild);

            // Four admin commands; everything else is a button, menu or form on the cards they open
            // and on the admin panel, feed and approval cards.
            var admin = new SlashCommandBuilder()
                .WithName("admin")
                .WithDescription(DiscordText.Commands.Admin)
                .WithContextTypes(InteractionContextType.Guild)
                .WithDefaultMemberPermissions(GuildPermission.ManageGuild)
                .AddOption(Sub("user", DiscordText.Commands.AdminUser).AddOption(Member()))
                .AddOption(Sub("requests", DiscordText.Commands.AdminRequests))
                .AddOption(Sub("history", DiscordText.Commands.AdminHistory).AddOption(Member().WithRequired(false).WithDescription(DiscordText.Commands.OptionHistoryMember)))
                .AddOption(Sub("help", DiscordText.Commands.AdminHelp));

            var commands = new[] { request, history, replace, upgrade, repair, getSubtitles, help, admin };

            return commands.Where(c => (optional.Repair || c != repair) && (optional.Subtitles || c != getSubtitles)).Select(c => (ApplicationCommandProperties)c.Build()).ToList();
        }

        public record CommandLeaf(string Path, string Description, IReadOnlyList<(string Name, bool Required)> Options)
        {
            // "/admin user quota member type limit [days]"
            public string Usage => "/" + Path + string.Concat(Options.Select(o => o.Required ? $" {o.Name}" : $" [{o.Name}]"));
        }

        // Every command and subcommand a user can run (the optional ones whether or not they're registered now), as "request", "admin user add", ...
        public static IReadOnlyList<CommandLeaf> Leaves()
        {
            var leaves = new List<CommandLeaf>();

            foreach (var command in Build(OptionalCommands.All).OfType<SlashCommandProperties>())
            {
                Walk(command.Name.Value, command.Description.Value, command.Options.IsSpecified ? command.Options.Value : null, leaves);
            }

            return leaves;
        }

        private static void Walk(string path, string description, IEnumerable<ApplicationCommandOptionProperties> options, List<CommandLeaf> leaves)
        {
            var list = options?.ToList() ?? new List<ApplicationCommandOptionProperties>();
            var nested = list.Where(o => o.Type == ApplicationCommandOptionType.SubCommand || o.Type == ApplicationCommandOptionType.SubCommandGroup).ToList();

            if (!nested.Any())
            {
                leaves.Add(new CommandLeaf(path, description, list.Select(o => (o.Name, o.IsRequired ?? false)).ToList()));
                return;
            }

            foreach (var option in nested)
            {
                Walk($"{path} {option.Name}", option.Description, option.Options, leaves);
            }
        }

        private static SlashCommandOptionBuilder Sub(string name, string description) =>
            new SlashCommandOptionBuilder().WithName(name).WithDescription(description).WithType(ApplicationCommandOptionType.SubCommand);

        private static SlashCommandOptionBuilder Autocompleted(string name, string description) =>
            new SlashCommandOptionBuilder().WithName(name).WithDescription(description).WithType(ApplicationCommandOptionType.String).WithRequired(true).WithAutocomplete(true);

        private static SlashCommandOptionBuilder Member() =>
            new SlashCommandOptionBuilder().WithName("member").WithDescription(DiscordText.Commands.OptionMember).WithType(ApplicationCommandOptionType.User).WithRequired(true);
    }
}
