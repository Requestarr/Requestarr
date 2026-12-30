using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Access;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Handlers
{
    // The welcome channel's Request access button, for anyone in the server, and the private form it opens. Whether a
    // press may do anything is decided by the access request service (one open request, cooldowns, the spam guard).
    public class WelcomeHandler : IInteractionHandler
    {
        private readonly ICallerResolver _callers;
        private readonly IAccessRequestService _access;

        public WelcomeHandler(ICallerResolver callers, IAccessRequestService access)
        {
            _callers = callers;
            _access = access;
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.Button, WelcomeRoutes.Request),
            (InteractionKind.SelectMenu, WelcomeRoutes.Types),
            (InteractionKind.Button, WelcomeRoutes.Send),
            (InteractionKind.Button, WelcomeRoutes.Note),
            (InteractionKind.ModalSubmit, WelcomeRoutes.Form),
            (InteractionKind.Button, WelcomeRoutes.Change),
            (InteractionKind.Button, WelcomeRoutes.EarlierMedia),
            (InteractionKind.ModalSubmit, WelcomeRoutes.EarlierMediaForm)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var caller = _callers.Resolve(interaction);

            if (!caller.RightServer)
            {
                await responder.Ephemeral(DiscordText.WrongServer);
                return;
            }

            await (interaction.Route switch
            {
                WelcomeRoutes.Request => RequestAccessAsync(interaction, responder),
                WelcomeRoutes.Types => PickAsync(interaction, responder),
                WelcomeRoutes.Send => SendAsync(interaction, responder, note: null, caller.IsAdmin),
                WelcomeRoutes.Note or WelcomeRoutes.Form when IsEarlierForm(interaction.CustomIdArgs) => responder.Ephemeral(DiscordText.WelcomeFormChanged),
                WelcomeRoutes.Note => NoteAsync(interaction, responder),
                WelcomeRoutes.Form => SendAsync(interaction, responder, interaction.Fields.GetValueOrDefault(WelcomeRoutes.NoteField) ?? string.Empty, caller.IsAdmin),
                WelcomeRoutes.Change => ChangeAsync(interaction, responder),
                WelcomeRoutes.EarlierMedia or WelcomeRoutes.EarlierMediaForm => responder.Ephemeral(DiscordText.MediaAccessAfterApproval),
                _ => Task.CompletedTask
            });
        }

        private async Task RequestAccessAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var answer = await _access.ClickAsync(interaction.UserId);

            await responder.RespondAsync(answer.OpenForm ? FormMessage(_access.OfferedTypes(), null) : Reply(answer));
        }

        private async Task PickAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var picked = interaction.Values.Select(HandlerSupport.ParseType).OfType<ContentType>().ToList();

            await responder.UpdateMessageAsync(FormMessage(picked, Waiting(interaction, interaction.CustomIdArgs.ElementAtOrDefault(0))));
        }

        private async Task NoteAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var picked = interaction.CustomIdArgs.ElementAtOrDefault(0);
            var change = interaction.CustomIdArgs.ElementAtOrDefault(2);

            await responder.ShowModalAsync(new InteractionModal
            {
                CustomId = $"{WelcomeRoutes.Form}:{picked}::{change}",
                Title = DiscordText.AccessFormTitle,
                Fields = new List<InteractionTextField> { new(WelcomeRoutes.NoteField, DiscordText.AccessNoteLabel, Required: false, Value: Waiting(interaction, change)?.Note) }
            });
        }

        // The form becomes the answer. note: null when they sent it without opening the note.
        private async Task SendAsync(DiscordInteraction interaction, IInteractionResponder responder, string note, bool isAdmin)
        {
            var args = interaction.CustomIdArgs;
            var types = (args.ElementAtOrDefault(0) ?? string.Empty).Split(',').Select(HandlerSupport.ParseType).OfType<ContentType>().ToList();

            await responder.DeferAsync(ephemeral: true);
            var answer = AskId(args.ElementAtOrDefault(2)) is { } change
                ? await _access.ChangeAsync(change, interaction.UserId, types, note)
                : await _access.SubmitAsync(interaction.UserId, interaction.Username, interaction.DisplayName, types, note, isAdmin);

            await responder.EditAsync(Reply(answer));
        }

        // Change what I asked for: the form again, with what they asked for.
        private async Task ChangeAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var answer = _access.Answer(AskId(interaction.CustomIdArgs.ElementAtOrDefault(0)) ?? 0, interaction.UserId);

            // Answered meanwhile: they're told the answer instead.
            await responder.UpdateMessageAsync(answer.Waiting is { } asked ? FormMessage(asked.ContentTypes, asked) : Reply(answer));
        }

        // The private form: what they'll be able to ask for (a menu only when there's a choice), Send, and a note if they
        // like. changing: the ask they sent, when that's what the form is for.
        private InteractionReply FormMessage(IReadOnlyCollection<ContentType> picked, AccessRequest changing)
        {
            var offered = _access.OfferedTypes();
            var shown = offered.Where(t => picked.Contains(t)).ToList();

            // Everything is picked to begin with, but never for someone who asked for none of it (only a media server, before
            // December 2026) and has a menu to pick from.
            if (shown.Count == 0 && (changing == null || offered.Count < 2))
            {
                shown = offered.ToList();
            }

            var form = $"{string.Join(",", shown.Select(Key))}::{changing?.Id}";

            return new InteractionReply
            {
                Content = DiscordText.AccessForm(offered, shown, changing?.Note),
                Ephemeral = true,
                SelectMenu = offered.Count < 2
                    ? null
                    : new InteractionSelectMenu
                    {
                        CustomId = $"{WelcomeRoutes.Types}:{changing?.Id}",
                        MinValues = 1,
                        MaxValues = offered.Count,
                        Options = offered.Select(t => new InteractionSelectOption(DiscordText.Label(t), Key(t), null, shown.Contains(t))).ToList()
                    },
                Buttons = new List<InteractionButton>
                {
                    new() { CustomId = $"{WelcomeRoutes.Send}:{form}", Label = DiscordText.SendAskLabel, Style = ButtonStyle.Primary },
                    new() { CustomId = $"{WelcomeRoutes.Note}:{form}", Label = DiscordText.AccessNoteButton(changing?.Note), Style = ButtonStyle.Secondary }
                }
            };
        }

        private static InteractionReply Reply(WelcomeAnswer answer)
        {
            var reply = new InteractionReply { Content = answer.Message, Ephemeral = true };

            if (answer.Waiting is { } asked)
            {
                reply.Buttons.Add(new InteractionButton { CustomId = $"{WelcomeRoutes.Change}:{asked.Id}", Label = DiscordText.ChangeAskLabel, Style = ButtonStyle.Secondary });
            }

            return reply;
        }

        // Their own ask while it still waits for an admin, or null.
        private AccessRequest Waiting(DiscordInteraction interaction, string askId) =>
            AskId(askId) is { } id && _access.PendingFor(interaction.UserId) is { } asked && asked.Id == id ? asked : null;

        private static int? AskId(string value) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

        // A form opened before asking for a media server left it (December 2026), with one picked, or opened without a
        // message of its own.
        private static bool IsEarlierForm(IReadOnlyList<string> args) => !string.IsNullOrEmpty(args.ElementAtOrDefault(1)) || args.ElementAtOrDefault(2) == "d";

        private static string Key(ContentType type) => type switch
        {
            ContentType.Tv => "tv",
            ContentType.Music => "music",
            _ => "movie"
        };
    }
}
