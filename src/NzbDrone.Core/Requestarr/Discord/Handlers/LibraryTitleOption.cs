using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Discord.Waiting;
using Requestarr.Core.Library;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Handlers
{
    // The title option of /replace, /upgrade, /repair and /subtitles: the list as it's typed, then the title's card, whether
    // it was picked from the list, sent as typed, or picked from the menu that asks which of several was meant.
    public class LibraryTitleOption
    {
        public const string Name = "title";

        private readonly ILibraryPicker _picker;

        public LibraryTitleOption(ILibraryPicker picker)
        {
            _picker = picker;
        }

        // The menu's route and its Cancel button's.
        public required string WhichRoute { get; init; }
        public required string CancelRoute { get; init; }

        public required bool WithFiles { get; init; }

        // The kinds the command is for; null for every kind.
        public IReadOnlyCollection<ContentType> Of { get; init; }

        public async Task SuggestAsync(DiscordInteraction interaction, IInteractionResponder responder, CallerContext caller, string denial) =>
            await responder.SuggestAsync(denial != null
                ? HandlerSupport.Denied(denial)
                : await _picker.TitleChoicesAsync(caller.User, caller.IsAdmin, interaction.GetOption<string>(Name), WithFiles, Of));

        // What a card is about, when the caller can use its kind; otherwise they're told why not, and it's null.
        public async Task<LibraryKey> UsableAsync(string title, IInteractionResponder responder, CallerContext caller)
        {
            if (title == null || _picker.TitleOf(title) is not { } key)
            {
                await responder.Ephemeral(DiscordText.FlagShowNotFound);
                return null;
            }

            if (!_picker.CanUse(caller.User, caller.IsAdmin, key.Type))
            {
                await responder.Ephemeral(DiscordText.AccessOff(key.Type));
                return null;
            }

            return key;
        }

        public async Task OpenAsync(DiscordInteraction interaction, IInteractionResponder responder, CallerContext caller, Func<LibraryKey, Task<InteractionReply>> card)
        {
            var isFromMenu = interaction.Kind == InteractionKind.SelectMenu;
            var sent = isFromMenu ? interaction.Values[0] : interaction.GetOption<string>(Name);
            var key = _picker.TitleOf(sent) is { } picked && Of?.Contains(picked.Type) != false ? picked : null;

            if (key != null && !_picker.CanUse(caller.User, caller.IsAdmin, key.Type))
            {
                await responder.Ephemeral(DiscordText.AccessOff(key.Type));
                return;
            }

            // The app is asked for the title and what it has, longer than Discord waits for an answer.
            await responder.DeferAsync(ephemeral: !isFromMenu);

            if (key == null)
            {
                var found = await _picker.TitlesSentAsync(caller.User, caller.IsAdmin, sent, WithFiles, Of);

                if (found.Count != 1)
                {
                    await responder.EditAsync(found.Count == 0 ? new InteractionReply { Content = DiscordText.NothingMatches(sent), Ephemeral = true } : Which(found));
                    return;
                }

                key = _picker.TitleOf(found[0].Value);
            }

            await responder.EditAsync(await card(key));
        }

        private InteractionReply Which(IReadOnlyList<InteractionChoice> found) => OpenCardLook.Box(DiscordText.WhichOne, new InteractionReply
        {
            Ephemeral = true,
            SelectMenu = new InteractionSelectMenu
            {
                CustomId = WhichRoute,
                Placeholder = DiscordText.TitlePlaceholder,
                Options = found.Select(f => new InteractionSelectOption(f.Name, f.Value)).ToList()
            },
            Buttons = new List<InteractionButton> { new() { CustomId = CancelRoute, Label = DiscordText.CancelLabel, Style = ButtonStyle.Secondary } }
        });
    }
}
