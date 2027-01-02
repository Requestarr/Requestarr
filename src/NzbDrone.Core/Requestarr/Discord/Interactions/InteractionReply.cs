using System.Collections.Generic;

namespace Requestarr.Core.Discord.Interactions
{
    public enum ButtonStyle
    {
        Primary,
        Secondary,
        Success,
        Danger
    }

    public record InteractionReply
    {
        public string Content { get; init; }
        public bool Ephemeral { get; init; }
        public List<InteractionEmbed> Embeds { get; init; } = new();
        public List<InteractionButton> Buttons { get; init; } = new();
        public InteractionSelectMenu SelectMenu { get; init; }

        // Further menus, each on its own row under SelectMenu (cards with several choices).
        public List<InteractionSelectMenu> MoreMenus { get; init; } = new();

        // Edits only: leave the message's embeds as they are.
        public bool KeepEmbeds { get; init; }

        // With KeepEmbeds: the color their edge gets when they were on an open card (OpenCardLook.Finished).
        public uint? EdgeColor { get; init; }

        // Waits for the member to pick or press something on it. What Requestarr would post below it waits too (OpenCards).
        public bool IsOpen { get; init; }

        // Posts only: part of the channel itself, such as its panel, rather than news. Posted whatever is open.
        public bool NeverWaits { get; init; }

        // Posts only: what this is about, for a message that's news about one thing and has no message of its own to take
        // the place of. While several wait, only the latest is kept.
        public string About { get; init; }

        // Posts only: no mention pings anyone and no notification is sent (a panel moved to the bottom again).
        public bool Quiet { get; init; }

        // Cards instead of Content and Embeds: coloured boxes of normal-size text (headings allowed) with their buttons.
        // Discord shows embed text smaller than a message; cards read like a message, with a colour. At most 4,000
        // characters of text in all of a message's cards.
        public List<InteractionCard> Cards { get; init; } = new();

        // Files sent with the message, which its cards show by name (Images).
        public List<InteractionFile> Files { get; init; } = new();

        // Edits only: the message keeps the files it already has, which its cards' Images name (sent once, not again).
        public bool KeepFiles { get; init; }

        public bool IsCards => Cards != null && Cards.Count > 0;
    }

    public record InteractionFile(string Name, byte[] Bytes);

    public record InteractionCard
    {
        public uint? Color { get; init; }

        // False: the text and its buttons as in a message of their own, with no box around them.
        public bool HasBox { get; init; } = true;
        public string Text { get; init; }
        public List<InteractionButton> Buttons { get; init; } = new();

        // Pictures under the text, by the name of a file the message brings (InteractionReply.Files).
        public List<string> Images { get; init; } = new();

        // Between the text and the buttons: lines with a button at the end of each, then a menu.
        public List<InteractionCardRow> Rows { get; init; } = new();
        public InteractionSelectMenu Menu { get; init; }

        // Further menus, each on its own row under Menu.
        public List<InteractionSelectMenu> MoreMenus { get; init; } = new();

        // At the very bottom, small: whose data this is, with their logo.
        public InteractionCredit Credit { get; init; }
    }

    public record InteractionCardRow(string Text, InteractionButton Button);

    public record InteractionCredit(string Text, string LogoUrl);

    // Text: the menu's own options. User: Discord's member picker (values are user IDs).
    public enum SelectMenuKind
    {
        Text,
        User
    }

    public class InteractionSelectMenu
    {
        public SelectMenuKind Kind { get; init; } = SelectMenuKind.Text;
        public string CustomId { get; init; }
        public string Placeholder { get; init; }
        public int MinValues { get; init; } = 1;
        public int MaxValues { get; init; } = 1;
        public List<InteractionSelectOption> Options { get; init; } = new();
    }

    public record InteractionSelectOption(string Label, string Value, string Description = null, bool Default = false);

    public record InteractionChoice(string Name, string Value);

    public class InteractionModal
    {
        public string CustomId { get; init; }
        public string Title { get; init; }
        public List<InteractionTextField> Fields { get; init; } = new();
    }

    // Value: what's in the field when it opens.
    public record InteractionTextField(string CustomId, string Label, bool Required = true, int MaxLength = 400, bool Paragraph = true, string Value = null);

    public record InteractionEmbed
    {
        public string Title { get; init; }
        public string Description { get; init; }
        public string Url { get; init; }
        public string ThumbnailUrl { get; init; }

        // Large image under the fields (the poster on a request card).
        public string ImageUrl { get; init; }

        // Side colour as 0xRRGGBB, so separate requests stand apart in the channel.
        public uint? Color { get; init; }
        public string Footer { get; init; }
        public string FooterIconUrl { get; init; }
        public List<KeyValuePair<string, string>> Fields { get; init; } = new();
    }

    public class InteractionButton
    {
        public string CustomId { get; init; }
        public string Label { get; init; }
        public ButtonStyle Style { get; init; } = ButtonStyle.Secondary;
        public bool Disabled { get; init; }

        // A link button: opens this address instead of coming back to Requestarr (no CustomId).
        public string Url { get; init; }
    }
}
