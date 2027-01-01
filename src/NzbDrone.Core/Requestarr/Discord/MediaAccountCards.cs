using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Discord.Handlers;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;

namespace Requestarr.Core.Discord
{
    // A member's account on the media server, opened from their card: the web app's window as a message, a menu of the
    // accounts the server is shared with, someone new to invite, and Unlink, which asks first.
    public static class MediaAccountCards
    {
        // The menu's values besides the accounts' own share IDs.
        public const string Current = "current";
        public const string Invite = "invite";

        public static InteractionReply Picker(ulong member, string name, MemberLinkChoices choices, int page)
        {
            var lines = new List<string> { $"**{name}**", DiscordText.MediaAccountLine(choices.Server, choices.Link) };

            if (choices.Error != null)
            {
                lines.Add(DiscordText.Literal(choices.Error));
            }

            return new InteractionReply
            {
                Content = DiscordLimits.Truncate(string.Join("\n", lines), DiscordLimits.MessageLength),
                SelectMenu = new InteractionSelectMenu
                {
                    CustomId = $"{AdminRoutes.PlexPick}:{member}",
                    Placeholder = DiscordText.PickAccountPlaceholder,
                    Options = PagedOptions.Page(Options(choices), page, choices.Link == null ? null : Current)
                },
                Buttons = Buttons(member, choices.Link != null)
            };
        }

        public static InteractionReply ConfirmUnlink(ulong member, string server, MediaServerLink link) => new()
        {
            Content = DiscordText.ConfirmUnlink(server, link),
            Buttons = new List<InteractionButton>
            {
                new() { CustomId = $"{AdminRoutes.PlexUnlinkConfirm}:{member}", Label = DiscordText.UnlinkLabel, Style = ButtonStyle.Danger },
                BackButton(member)
            }
        };

        // Discord has no window with a choice of account and a box in one: the box is a form of its own.
        public static InteractionModal InviteForm(ulong member) => new()
        {
            CustomId = $"{AdminRoutes.PlexForm}:{member}",
            Title = DiscordText.InviteAccountTitle,
            Fields = new List<InteractionTextField> { new(AdminRoutes.PlexField, DiscordText.InviteAccountField, Required: true, MaxLength: 100, Paragraph: false) }
        };

        private static List<InteractionSelectOption> Options(MemberLinkChoices choices)
        {
            var options = choices.Accounts.Select(a => new InteractionSelectOption(Label(a.Account), a.Id, Label(Note(a)))).ToList();

            if (choices.Link != null)
            {
                options.Insert(0, new InteractionSelectOption(Label(choices.Link.Account), Current));
            }

            options.Add(new InteractionSelectOption(DiscordText.InviteAccountChoice, Invite, DiscordText.InviteAccountNote(choices.Server)));

            return options;
        }

        // Under an account's name: that it owns the server, and its email.
        private static string Note(MediaServerShare account)
        {
            var notes = new[] { account.OwnsServer ? DiscordText.OwnsServer : null, account.Account == account.Email ? null : account.Email };

            return string.Join(" · ", notes.Where(n => !string.IsNullOrEmpty(n)));
        }

        private static List<InteractionButton> Buttons(ulong member, bool isLinked)
        {
            var buttons = new List<InteractionButton>();

            if (isLinked)
            {
                buttons.Add(new InteractionButton { CustomId = $"{AdminRoutes.PlexUnlink}:{member}", Label = DiscordText.UnlinkLabel, Style = ButtonStyle.Danger });
            }

            buttons.Add(BackButton(member));

            return buttons;
        }

        // Back to their card.
        private static InteractionButton BackButton(ulong member) =>
            new() { CustomId = $"{AdminRoutes.Refresh}:{member}", Label = DiscordText.BackLabel, Style = ButtonStyle.Secondary };

        private static string Label(string text) => string.IsNullOrEmpty(text) ? null : DiscordLimits.Truncate(text, DiscordLimits.OptionLabelLength);
    }
}
