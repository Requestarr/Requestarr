using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Library;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Requests;
using Requestarr.Core.Upgrades;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Handlers
{
    // /replace {title}: a member in their own channel replaces a bad copy of anything downloaded: an episode, a movie, or
    // an album or one of its tracks. Title is autocompleted from every kind the member can use; the rest is picked on a
    // card only they see (ReplaceCards). Replace starts the replacement at once and posts its message in the channel,
    // which later news replaces. Unfollow on that message undoes the follow the replacement made.
    public class ReplaceHandler : IInteractionHandler
    {
        public const int NoteLength = 200;

        // The reason menu's choices: their values, and what each means.
        public static readonly IReadOnlyList<(string Value, string Label, FlagReason Reason)> Reasons = new[]
        {
            ("version", DiscordText.ReasonWrongVersionChoice, FlagReason.WrongVersion),
            ("picture", DiscordText.ReasonPictureChoice, FlagReason.Picture),
            ("audio", DiscordText.ReasonAudioChoice, FlagReason.Audio),
            ("other", DiscordText.ReasonOtherChoice, FlagReason.Other)
        };

        // The one reason that never touches the file: the media server is put right instead.
        private const string ServerReason = "server";

        private readonly ICallerResolver _callers;
        private readonly IEpisodeFlagService _flags;
        private readonly ILibraryPicker _picker;
        private readonly IBackendService _backends;
        private readonly IDiscordGuildGateway _gateway;
        private readonly IMediaServerFixes _mediaServerFixes;
        private readonly LibraryTitleOption _title;

        public ReplaceHandler(ICallerResolver callers, IEpisodeFlagService flags, ILibraryPicker picker, IBackendService backends, IDiscordGuildGateway gateway, IMediaServerFixes mediaServerFixes)
        {
            _callers = callers;
            _flags = flags;
            _picker = picker;
            _backends = backends;
            _gateway = gateway;
            _mediaServerFixes = mediaServerFixes;
            _title = new LibraryTitleOption(picker) { WhichRoute = ReplaceRoutes.Title, CancelRoute = ReplaceRoutes.Cancel, WithFiles = true };
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.SlashCommand, ReplaceRoutes.Command),
            (InteractionKind.Autocomplete, ReplaceRoutes.Command),
            (InteractionKind.Button, ReplaceRoutes.Unfollow),
            (InteractionKind.SelectMenu, ReplaceRoutes.Title),
            (InteractionKind.SelectMenu, ReplaceRoutes.Part),
            (InteractionKind.SelectMenu, ReplaceRoutes.Piece),
            (InteractionKind.SelectMenu, ReplaceRoutes.Reason),
            (InteractionKind.Button, ReplaceRoutes.Go),
            (InteractionKind.Button, ReplaceRoutes.Cancel),
            (InteractionKind.ModalSubmit, ReplaceRoutes.Note)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var caller = _callers.Resolve(interaction);

            if (interaction.Kind == InteractionKind.Autocomplete)
            {
                await _title.SuggestAsync(interaction, responder, caller, caller.UserDenial);
                return;
            }

            if (caller.UserDenial is { } denial)
            {
                await responder.Ephemeral(denial);
                return;
            }

            switch (interaction.Route)
            {
                case ReplaceRoutes.Unfollow:
                    await UnfollowAsync(interaction, responder, caller);
                    return;
                case ReplaceRoutes.Cancel:
                    await responder.DeferAsync();
                    await responder.DeleteOriginalAsync();
                    return;
                case ReplaceRoutes.Command:
                case ReplaceRoutes.Title:
                    await _title.OpenAsync(interaction, responder, caller, key => CardAsync(key, ReplaceState.Start(key.BackendId, key.ItemId)));
                    return;
                default:
                    await CardStepAsync(interaction, responder, caller);
                    return;
            }
        }

        // A pick on the card, Replace, or the form that says what's wrong.
        private async Task CardStepAsync(DiscordInteraction interaction, IInteractionResponder responder, CallerContext caller)
        {
            var state = ReplaceState.Parse(interaction.CustomIdArgs);

            if (await UsableAsync(state == null ? null : _picker.TitleOf($"{state.BackendId}:{state.ItemId}"), responder, caller) is not { } key)
            {
                return;
            }

            if (interaction.Route is ReplaceRoutes.Go or ReplaceRoutes.Note)
            {
                await ReplaceAsync(interaction, responder, caller, key, state);
                return;
            }

            await responder.DeferAsync();
            await responder.EditAsync(await CardAsync(key, Picked(state, interaction.Route, interaction.Values.Count > 0 ? interaction.Values[0] : null)));
        }

        // The title, when the caller can use its kind; otherwise they're told why not, and it's null.
        private async Task<LibraryKey> UsableAsync(LibraryKey key, IInteractionResponder responder, CallerContext caller)
        {
            if (key == null)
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

        // The card with one more pick: a new season or album starts its episode or track over.
        private static ReplaceState Picked(ReplaceState state, string route, string value)
        {
            var page = PagedOptions.PageOf(value);
            int? number = int.TryParse(value, out var parsed) ? parsed : null;

            return route switch
            {
                ReplaceRoutes.Part when page != null => state with { PartPage = page.Value },
                ReplaceRoutes.Part => state with { Part = number, Piece = null, PiecePage = 0 },
                ReplaceRoutes.Piece when page != null => state with { PiecePage = page.Value },
                ReplaceRoutes.Piece => state with { Piece = number },
                _ => state with { Reason = value == ServerReason || Reasons.Any(r => r.Value == value) ? value : null }
            };
        }

        private async Task ReplaceAsync(DiscordInteraction interaction, IInteractionResponder responder, CallerContext caller, LibraryKey key, ReplaceState state)
        {
            if (!ReplaceCards.Complete(state, key.Type))
            {
                await responder.Ephemeral(DiscordText.ReplacePickFirst);
                return;
            }

            if (state.Reason == ServerReason)
            {
                await responder.UpdateMessageAsync(new InteractionReply { Content = UpgradeText.Working, Ephemeral = true });
                var asked = await _mediaServerFixes.AskAsync(caller.User, HandlerSupport.ActorFor(interaction, caller), PickOf(key, state));
                await responder.EditAsync(new InteractionReply { Content = asked.Message, Ephemeral = true });
                return;
            }

            // A reason that isn't one of the menu's is a card from before a change, or made up.
            var (picked, _, reason) = Reasons.FirstOrDefault(r => r.Value == state.Reason);
            interaction.Fields.TryGetValue(ReplaceRoutes.NoteField, out var note);

            if (picked == null)
            {
                await responder.Ephemeral(DiscordText.ReplacePickFirst);
                return;
            }

            // Discord can't answer a form with another form: a blank one says so instead.
            if (reason == FlagReason.Other && interaction.Route == ReplaceRoutes.Note && string.IsNullOrWhiteSpace(note))
            {
                await responder.Ephemeral(DiscordText.ReplaceNoteNeeded);
                return;
            }

            // Other needs a few words on what's wrong: a form asks, and sending it replaces.
            if (reason == FlagReason.Other && string.IsNullOrWhiteSpace(note))
            {
                await responder.ShowModalAsync(new InteractionModal
                {
                    CustomId = $"{ReplaceRoutes.Note}:{state.Id}",
                    Title = DiscordText.ReplaceNoteTitle,
                    Fields = new List<InteractionTextField> { new(ReplaceRoutes.NoteField, DiscordText.ReplaceNoteLabel, MaxLength: NoteLength, Paragraph: false) }
                });
                return;
            }

            // The card says it's on its way while the app is asked; the outcome is a message in the member's channel, and
            // the card goes.
            await responder.UpdateMessageAsync(new InteractionReply { Content = DiscordText.Replacing, Ephemeral = true });
            var result = await _flags.FlagAsync(caller.User, HandlerSupport.ActorFor(interaction, caller), PickOf(key, state), reason, note?.Trim());

            if (!result.Success)
            {
                await responder.EditAsync(new InteractionReply { Content = result.Message, Ephemeral = true });
                return;
            }

            var messageId = await _gateway.SendMessageAsync(interaction.ChannelId, result.Reply);
            _flags.AttachMessage(result.Flag.Id, interaction.ChannelId, messageId);
            await responder.DeleteOriginalAsync();
        }

        // Complete: a TV or music pick has both its parts.
        private static ReplacePick PickOf(LibraryKey key, ReplaceState state) => key.Type switch
        {
            ContentType.Tv => new ReplacePick(key.Type, key.BackendId, key.ItemId, Season: state.Part.Value, Episode: state.Piece.Value),
            ContentType.Music => new ReplacePick(key.Type, key.BackendId, key.ItemId, AlbumId: state.Part.Value, TrackId: state.Piece.Value),
            _ => new ReplacePick(key.Type, key.BackendId, key.ItemId)
        };

        // The card for the picks so far, with what the app has files for to pick from.
        private async Task<InteractionReply> CardAsync(LibraryKey key, ReplaceState state)
        {
            var instance = _backends.Find(key.BackendId);
            MediaLookupResult item;

            try
            {
                item = instance == null ? null : await _backends.ApiFor(instance).GetItemAsync(instance.Config, key.ItemId);
            }
            catch (BackendException)
            {
                return new InteractionReply { Content = UpgradeText.AppUnavailable(instance.Name), Ephemeral = true };
            }

            if (item == null)
            {
                return new InteractionReply { Content = DiscordText.FlagShowNotFound, Ephemeral = true };
            }

            var (parts, pieces) = key.Type switch
            {
                ContentType.Tv => await EpisodeChoicesAsync(key, state),
                ContentType.Music => await MusicChoicesAsync(key, state),
                _ => (new List<InteractionSelectOption>(), new List<InteractionSelectOption>())
            };

            if (key.Type != ContentType.Movie && parts.Count == 0)
            {
                return new InteractionReply { Content = key.Type == ContentType.Tv ? DiscordText.FlagEpisodeNotFound : DiscordText.FlagMusicNotFound, Ephemeral = true };
            }

            return ReplaceCards.Card(new ReplaceView(DiscordText.TitleAndKind(Titles.WithYear(item.Title, item.Year), key.Type), key.Type, parts, pieces), state, ReasonChoices(), GoButton(state));
        }

        private List<(string Value, string Label)> ReasonChoices()
        {
            var choices = Reasons.Select(r => (r.Value, r.Label)).ToList();

            if (_mediaServerFixes.ServerName is { } server)
            {
                choices.Add((ServerReason, Label(MediaServerFixText.Reason(server))));
            }

            return choices;
        }

        private InteractionButton GoButton(ReplaceState state)
        {
            var isFix = state.Reason == ServerReason && _mediaServerFixes.ServerName != null;

            return new InteractionButton
            {
                CustomId = $"{ReplaceRoutes.Go}:{state.Id}",
                Label = isFix ? DiscordLimits.Truncate(MediaServerFixText.Button(_mediaServerFixes.ServerName), DiscordLimits.ButtonLabelLength) : DiscordText.ReplaceLabel,
                Style = isFix ? ButtonStyle.Primary : ButtonStyle.Danger
            };
        }

        private async Task<(List<InteractionSelectOption> Parts, List<InteractionSelectOption> Pieces)> EpisodeChoicesAsync(LibraryKey show, ReplaceState state)
        {
            var episodes = await _flags.EpisodesWithFilesAsync(show.BackendId, show.ItemId);

            return (EpisodeOptions.Seasons(episodes), EpisodeOptions.Episodes(episodes, state.Part));
        }

        // An album's tracks start with the whole album.
        private async Task<(List<InteractionSelectOption> Parts, List<InteractionSelectOption> Pieces)> MusicChoicesAsync(LibraryKey artist, ReplaceState state)
        {
            var albums = (await _flags.AlbumsWithFilesAsync(artist.BackendId, artist.ItemId)).Select(a => new InteractionSelectOption(Label(a.Label), a.Id.ToString())).ToList();

            if (state.Part is not { } album)
            {
                return (albums, new List<InteractionSelectOption>());
            }

            var tracks = (await _flags.TracksWithFilesAsync(artist.BackendId, album))
                .Select(t => new InteractionSelectOption(Label(DiscordText.TrackChoice(t.Number, t.Title)), t.Id.ToString()))
                .Prepend(new InteractionSelectOption(DiscordText.WholeAlbumChoice, "0")).ToList();

            return (albums, tracks);
        }

        private static string Label(string text) => DiscordLimits.Truncate(text, DiscordLimits.OptionLabelLength);

        private async Task UnfollowAsync(DiscordInteraction interaction, IInteractionResponder responder, CallerContext caller)
        {
            var args = interaction.CustomIdArgs;
            var result = args.Count > 0 && int.TryParse(args[0], out var flagId)
                ? await _flags.UnfollowAsync(flagId, caller.User, HandlerSupport.ActorFor(interaction, caller))
                : FlagResult.Fail(DiscordText.FlagNotYours);

            if (!result.Success)
            {
                await responder.Ephemeral(result.Message);
                return;
            }

            await responder.UpdateMessageAsync(result.Reply);
            await responder.Ephemeral(result.Message);
        }
    }
}
