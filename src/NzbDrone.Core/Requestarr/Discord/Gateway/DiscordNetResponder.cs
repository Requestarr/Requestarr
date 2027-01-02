using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.Net;
using Discord.WebSocket;
using Requestarr.Core.Discord.Interactions;
using ButtonStyle = Requestarr.Core.Discord.Interactions.ButtonStyle;

namespace Requestarr.Core.Discord.Gateway
{
    public class DiscordNetResponder : IInteractionResponder
    {
        private readonly SocketInteraction _interaction;

        // How to remove each private message this interaction posted. A component's deferred response is the
        // pressed message itself, so only a private response or private follow-up is ever listed here.
        private readonly List<Func<Task>> _privateReplies = new();

        // The message that took the place of the one this was pressed on, or of the command's answer.
        private IUserMessage _replacement;

        // Whether a press was answered with a message of its own, which is then what's edited.
        private bool _hasOwnAnswer;

        public DiscordNetResponder(SocketInteraction interaction)
        {
            _interaction = interaction;
        }

        public bool HasResponded => _interaction.HasResponded;

        public Task DeferAsync(bool ephemeral = false) => _interaction.DeferAsync(ephemeral);

        public async Task RespondAsync(InteractionReply reply)
        {
            var files = Files(reply);

            try
            {
                if (files.Count == 0)
                {
                    await _interaction.RespondAsync(Text(reply), embeds: Embeds(reply), ephemeral: reply.Ephemeral, components: Components(reply), allowedMentions: AllowedMentions.None, flags: Flags(reply));
                }
                else
                {
                    await _interaction.RespondWithFilesAsync(files, Text(reply), embeds: Embeds(reply), ephemeral: reply.Ephemeral, components: Components(reply), allowedMentions: AllowedMentions.None, flags: Flags(reply));
                }

                _hasOwnAnswer = true;

                if (reply.Ephemeral)
                {
                    _privateReplies.Add(() => _interaction.DeleteOriginalResponseAsync());
                }
            }
            finally
            {
                files.ForEach(f => f.Dispose());
            }
        }

        public async Task FollowupAsync(InteractionReply reply)
        {
            var files = Files(reply);

            try
            {
                var sent = files.Count == 0
                    ? await _interaction.FollowupAsync(Text(reply), embeds: Embeds(reply), ephemeral: reply.Ephemeral, components: Components(reply), allowedMentions: AllowedMentions.None, flags: Flags(reply))
                    : await _interaction.FollowupWithFilesAsync(files, Text(reply), embeds: Embeds(reply), ephemeral: reply.Ephemeral, components: Components(reply), allowedMentions: AllowedMentions.None, flags: Flags(reply));

                if (reply.Ephemeral && sent != null)
                {
                    _privateReplies.Add(() => sent.DeleteAsync());
                }
            }
            finally
            {
                files.ForEach(f => f.Dispose());
            }
        }

        public bool HasPrivateReplies => _privateReplies.Count > 0;

        public async Task DeletePrivateRepliesAsync()
        {
            foreach (var delete in _privateReplies.ToList())
            {
                await delete();
            }

            _privateReplies.Clear();
        }

        public Task DeleteOriginalAsync() => _replacement?.DeleteAsync() ?? _interaction.DeleteOriginalResponseAsync();

        public async Task ReplaceMessageAsync(InteractionReply reply)
        {
            var channel = await _interaction.GetChannelAsync();
            var files = Files(reply);

            try
            {
                var sent = files.Count == 0
                    ? await channel.SendMessageAsync(Text(reply), embeds: Embeds(reply), components: Components(reply), allowedMentions: AllowedMentions.None, flags: Flags(reply))
                    : await channel.SendFilesAsync(files, Text(reply), embeds: Embeds(reply), components: Components(reply), allowedMentions: AllowedMentions.None, flags: Flags(reply));

                await DeleteOriginalAsync();
                _replacement = sent;
            }
            finally
            {
                files.ForEach(f => f.Dispose());
            }
        }

        // The images the reply's embeds point to (attachment://...), sent with it (DiscordAssets).
        public static List<FileAttachment> Files(InteractionReply reply) =>
            DiscordAssets.For(reply).Select(f => new FileAttachment(new System.IO.MemoryStream(f.Bytes), f.Name)).ToList();

        public async Task UpdateMessageAsync(InteractionReply reply)
        {
            if (_interaction is not SocketMessageComponent && _interaction is not SocketModal)
            {
                await RespondAsync(reply);
                return;
            }

            var files = reply.KeepEmbeds ? new List<FileAttachment>() : Files(reply);

            try
            {
                if (_interaction is SocketMessageComponent component)
                {
                    await component.UpdateAsync(m => Change(m, reply, files));
                }
                else
                {
                    await ((SocketModal)_interaction).UpdateAsync(m => Change(m, reply, files));
                }
            }
            finally
            {
                files.ForEach(f => f.Dispose());
            }
        }

        public async Task EditAsync(InteractionReply reply)
        {
            var files = reply.KeepEmbeds ? new List<FileAttachment>() : Files(reply);

            try
            {
                if (_replacement == null)
                {
                    await _interaction.ModifyOriginalResponseAsync(m => Change(m, reply, files));
                }
                else
                {
                    await _replacement.ModifyAsync(m => Change(m, reply, files));
                }
            }
            catch (HttpException ex) when (ex.DiscordCode == DiscordErrorCode.UnknownMessage)
            {
                // What was pressed took its own message away (a card whose trouble is over): nothing is left to edit.
            }
            finally
            {
                files.ForEach(f => f.Dispose());
            }
        }

        private static void Change(MessageProperties m, InteractionReply reply, List<FileAttachment> files)
        {
            // A box takes the place of a message's text and pictures: Discord refuses it while they're still there.
            m.Content = reply.IsCards ? string.Empty : DiscordLimits.Truncate(reply.Content ?? string.Empty, DiscordLimits.MessageLength);

            if (reply.IsCards)
            {
                m.Flags = Flags(reply);
            }

            if (!reply.KeepEmbeds)
            {
                m.Embeds = Embeds(reply) ?? Array.Empty<Embed>();
                m.Attachments = files;
            }

            m.Components = Components(reply) ?? new ComponentBuilder().Build();
            m.AllowedMentions = AllowedMentions.None;
        }

        public async Task<ulong?> MessageIdAsync()
        {
            if (_replacement != null)
            {
                return _replacement.Id;
            }

            if (_interaction is SocketMessageComponent component && !_hasOwnAnswer)
            {
                return component.Message?.Id;
            }

            try
            {
                return (await _interaction.GetOriginalResponseAsync())?.Id;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public Task SuggestAsync(IReadOnlyList<InteractionChoice> choices)
        {
            var results = choices.Take(DiscordLimits.ChoicesPerMenu).Select(c => new AutocompleteResult(DiscordLimits.Truncate(c.Name, DiscordLimits.OptionLabelLength), c.Value));

            return ((SocketAutocompleteInteraction)_interaction).RespondAsync(results);
        }

        public Task ShowModalAsync(InteractionModal modal)
        {
            var builder = new ModalBuilder().WithTitle(DiscordLimits.Truncate(modal.Title, DiscordLimits.ModalTitleLength)).WithCustomId(modal.CustomId);

            foreach (var field in modal.Fields)
            {
                var style = field.Paragraph ? TextInputStyle.Paragraph : TextInputStyle.Short;
                builder.AddTextInput(DiscordLimits.Truncate(field.Label, 45), field.CustomId, style, required: field.Required, maxLength: field.MaxLength, value: field.Value);
            }

            return _interaction.RespondWithModalAsync(builder.Build());
        }

        // Each menu takes a row of its own (Discord's limit is 5 rows); buttons follow, 5 to a row.
        public static MessageComponent Components(InteractionReply reply)
        {
            if (reply.IsCards)
            {
                return CardComponents(reply);
            }

            var menus = new[] { reply.SelectMenu }.Concat(reply.MoreMenus ?? new List<InteractionSelectMenu>()).Where(m => m != null).ToList();
            var buttons = reply.Buttons ?? new List<InteractionButton>();

            if (!buttons.Any() && !menus.Any())
            {
                return null;
            }

            var builder = new ComponentBuilder();
            var row = 0;

            foreach (var source in menus.Take(5))
            {
                builder.WithSelectMenu(Menu(source), row++);
            }

            var index = 0;

            foreach (var button in buttons.Take((5 - row) * 5))
            {
                var label = DiscordLimits.Truncate(button.Label, 80);
                var place = row + (index++ / 5);

                if (button.Url != null)
                {
                    builder.WithButton(label, style: global::Discord.ButtonStyle.Link, url: button.Url, disabled: button.Disabled, row: place);
                }
                else
                {
                    builder.WithButton(label, button.CustomId, Map(button.Style), disabled: button.Disabled, row: place);
                }
            }

            return builder.Build();
        }

        private static SelectMenuBuilder Menu(InteractionSelectMenu source)
        {
            var menu = new SelectMenuBuilder()
                .WithCustomId(source.CustomId)
                .WithPlaceholder(DiscordLimits.Truncate(source.Placeholder, DiscordLimits.PlaceholderLength))
                .WithMinValues(source.MinValues);

            if (source.Kind == SelectMenuKind.User)
            {
                return menu.WithType(ComponentType.UserSelect).WithMaxValues(source.MaxValues);
            }

            menu.WithMaxValues(Math.Min(source.MaxValues, source.Options.Count));

            foreach (var option in source.Options.Take(DiscordLimits.ChoicesPerMenu))
            {
                var label = DiscordLimits.Truncate(option.Label, DiscordLimits.OptionLabelLength);
                menu.AddOption(label, option.Value, DiscordLimits.Truncate(option.Description, DiscordLimits.OptionLabelLength), isDefault: option.Default);
            }

            return menu;
        }

        // Cards need the newer layout's flag; a message with cards has no text or embeds of its own.
        public static MessageFlags Flags(InteractionReply reply) => reply.IsCards ? MessageFlags.ComponentsV2 : MessageFlags.None;

        public static string Text(InteractionReply reply) => reply.IsCards ? null : reply.Content;

        private static MessageComponent CardComponents(InteractionReply reply)
        {
            var builder = new ComponentBuilderV2();

            foreach (var card in reply.Cards)
            {
                if (!card.HasBox)
                {
                    AddUnboxed(builder, card);
                    continue;
                }

                var container = new ContainerBuilder().WithAccentColor(card.Color.HasValue ? new Color(card.Color.Value) : null);
                container.WithTextDisplay(DiscordLimits.Truncate(card.Text, DiscordLimits.CardTextLength));

                if (card.Images.Any())
                {
                    container.WithMediaGallery(card.Images.Take(DiscordLimits.GalleryItems).Select(name => DiscordAssets.Scheme + name));
                }

                foreach (var row in card.Rows)
                {
                    container.WithSection(new[] { new TextDisplayBuilder(row.Text) }, CardButton(row.Button));
                }

                foreach (var menu in MenusOf(card))
                {
                    container.WithActionRow(new IMessageComponentBuilder[] { Menu(menu) });
                }

                if (card.Buttons.Any())
                {
                    container.WithActionRow(card.Buttons.Take(5).Select(b => (IMessageComponentBuilder)CardButton(b)).ToList());
                }

                if (card.Credit != null)
                {
                    container.WithSection(new[] { new TextDisplayBuilder($"-# {card.Credit.Text}") }, new ThumbnailBuilder(new UnfurledMediaItemProperties(card.Credit.LogoUrl)));
                }

                builder.WithContainer(container);
            }

            return builder.Build();
        }

        private static IEnumerable<InteractionSelectMenu> MenusOf(InteractionCard card) =>
            new[] { card.Menu }.Concat(card.MoreMenus).Where(m => m != null);

        private static void AddUnboxed(ComponentBuilderV2 builder, InteractionCard card)
        {
            builder.WithTextDisplay(DiscordLimits.Truncate(card.Text, DiscordLimits.CardTextLength));

            foreach (var menu in MenusOf(card))
            {
                builder.WithActionRow(new IMessageComponentBuilder[] { Menu(menu) });
            }

            if (card.Buttons.Any())
            {
                builder.WithActionRow(card.Buttons.Take(5).Select(b => (IMessageComponentBuilder)CardButton(b)).ToList());
            }
        }

        private static ButtonBuilder CardButton(InteractionButton button) =>
            new(DiscordLimits.Truncate(button.Label, 80), button.CustomId, Map(button.Style), isDisabled: button.Disabled);

        public static Embed[] Embeds(InteractionReply reply)
        {
            if (reply.IsCards || reply.Embeds == null || !reply.Embeds.Any())
            {
                return null;
            }

            return reply.Embeds.Take(10).Select(e =>
            {
                var builder = new EmbedBuilder().WithTitle(DiscordLimits.Truncate(e.Title, 256)).WithDescription(DiscordLimits.Truncate(e.Description, 4096));

                if (e.Url != null)
                {
                    builder.WithUrl(e.Url);
                }

                if (e.ThumbnailUrl != null)
                {
                    builder.WithThumbnailUrl(e.ThumbnailUrl);
                }

                if (e.ImageUrl != null)
                {
                    builder.WithImageUrl(e.ImageUrl);
                }

                if (e.Color.HasValue)
                {
                    builder.WithColor(new Color(e.Color.Value));
                }

                if (e.Footer != null)
                {
                    builder.WithFooter(DiscordLimits.Truncate(e.Footer, 2048), e.FooterIconUrl);
                }

                foreach (var field in e.Fields.Take(25))
                {
                    builder.AddField(DiscordLimits.Truncate(field.Key, 256), DiscordLimits.Truncate(field.Value, 1024), inline: true);
                }

                return builder.Build();
            }).ToArray();
        }

        private static global::Discord.ButtonStyle Map(ButtonStyle style) => style switch
        {
            ButtonStyle.Primary => global::Discord.ButtonStyle.Primary,
            ButtonStyle.Success => global::Discord.ButtonStyle.Success,
            ButtonStyle.Danger => global::Discord.ButtonStyle.Danger,
            _ => global::Discord.ButtonStyle.Secondary
        };
    }
}
