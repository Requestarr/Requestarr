using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Library;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Handlers
{
    // /replace {type} {title} {reason} [season] [episode] [album] [track] [note]: a member in their own channel replaces a
    // bad copy of anything downloaded: an episode, a movie, or an album or one of its tracks. Type offers only the kinds
    // the member can use; the title and its parts are autocompleted from that kind's connections. The replacement starts
    // at once. Unfollow on the flag's message undoes the follow the flag made.
    public class ReplaceHandler : IInteractionHandler
    {
        public const string TypeOption = "type";
        public const string TitleOption = "title";
        public const string ReasonOption = "reason";
        public const string SeasonOption = "season";
        public const string EpisodeOption = "episode";
        public const string AlbumOption = "album";
        public const string TrackOption = "track";
        public const string NoteOption = "note";
        public const int NoteLength = 200;

        // The reason option's choices: their values, and what each means.
        public static readonly IReadOnlyList<(string Value, string Label, FlagReason Reason)> Reasons = new[]
        {
            ("version", DiscordText.ReasonWrongVersionChoice, FlagReason.WrongVersion),
            ("picture", DiscordText.ReasonPictureChoice, FlagReason.Picture),
            ("audio", DiscordText.ReasonAudioChoice, FlagReason.Audio),
            ("other", DiscordText.ReasonOtherChoice, FlagReason.Other)
        };

        private readonly ICallerResolver _callers;
        private readonly IEpisodeFlagService _flags;
        private readonly ILibraryPicker _picker;

        public ReplaceHandler(ICallerResolver callers, IEpisodeFlagService flags, ILibraryPicker picker)
        {
            _callers = callers;
            _flags = flags;
            _picker = picker;
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.SlashCommand, ReplaceRoutes.Command),
            (InteractionKind.Autocomplete, ReplaceRoutes.Command),
            (InteractionKind.Button, ReplaceRoutes.Unfollow)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var caller = _callers.Resolve(interaction);

            if (interaction.Kind == InteractionKind.Autocomplete)
            {
                await responder.SuggestAsync(caller.UserDenial == null ? await ChoicesAsync(interaction, caller.User) : Array.Empty<InteractionChoice>());
                return;
            }

            if (caller.UserDenial is { } denial)
            {
                await responder.Ephemeral(denial);
                return;
            }

            if (interaction.Kind == InteractionKind.Button)
            {
                await UnfollowAsync(interaction, responder, caller);
                return;
            }

            await FlagAsync(interaction, responder, caller);
        }

        private async Task FlagAsync(DiscordInteraction interaction, IInteractionResponder responder, CallerContext caller)
        {
            var type = TypeOf(interaction);

            if (type is { } chosenType && !_picker.CanUse(caller.User, chosenType))
            {
                await responder.Ephemeral(DiscordText.AccessOff(chosenType));
                return;
            }

            var chosen = interaction.GetOption<string>(ReasonOption);
            var reason = Reasons.Where(r => r.Value == chosen).Select(r => r.Reason).DefaultIfEmpty(FlagReason.Other).First();
            var note = interaction.GetOption<string>(NoteOption)?.Trim();

            if (PickOf(interaction, type) is not { } pick)
            {
                await responder.Ephemeral(Missing(interaction, type));
                return;
            }

            if (reason == FlagReason.Other && string.IsNullOrWhiteSpace(note))
            {
                await responder.Ephemeral(DiscordText.FlagNoteNeeded);
                return;
            }

            // The app is asked several things in turn, longer than Discord waits for an answer. The member's own channel is
            // private to them, so the outcome is a message there, which later news replaces.
            await responder.DeferAsync();
            var result = await _flags.FlagAsync(caller.User, HandlerSupport.ActorFor(interaction, caller), pick, reason, note);

            await responder.EditAsync(result.Success ? result.Reply : new InteractionReply { Content = result.Message });

            if (result.Success && await responder.MessageIdAsync() is { } messageId)
            {
                _flags.AttachMessage(result.Flag.Id, interaction.ChannelId, messageId);
            }
        }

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

        // The focused option's choices: types the member can use, titles with something downloaded, then that title's
        // parts with files: a show's seasons and episodes, an artist's albums and their tracks. What's typed narrows each.
        private async Task<IReadOnlyList<InteractionChoice>> ChoicesAsync(DiscordInteraction interaction, RequestarrUser user)
        {
            var typed = interaction.GetOption<string>(interaction.FocusedOption)?.Trim() ?? string.Empty;

            if (interaction.FocusedOption == TypeOption)
            {
                return _picker.TypeChoices(user, typed);
            }

            if (TypeOf(interaction) is not { } type || !_picker.CanUse(user, type))
            {
                return Array.Empty<InteractionChoice>();
            }

            if (interaction.FocusedOption == TitleOption)
            {
                return await _picker.TitleChoicesAsync(type, typed, withFiles: true);
            }

            if (TitleKey(interaction, type) is not { } title)
            {
                return Array.Empty<InteractionChoice>();
            }

            var choices = interaction.FocusedOption switch
            {
                SeasonOption or EpisodeOption when type == ContentType.Tv => await EpisodeChoicesAsync(interaction, title),
                AlbumOption or TrackOption when type == ContentType.Music => await MusicChoicesAsync(interaction, title),
                _ => Enumerable.Empty<InteractionChoice>()
            };

            return choices.Where(c => c.Name.Contains(typed, StringComparison.OrdinalIgnoreCase)).Take(DiscordLimits.ChoicesPerMenu).ToList();
        }

        private async Task<IEnumerable<InteractionChoice>> EpisodeChoicesAsync(DiscordInteraction interaction, (int BackendId, int ItemId) show)
        {
            var episodes = await _flags.EpisodesWithFilesAsync(show.BackendId, show.ItemId);

            if (interaction.FocusedOption == SeasonOption)
            {
                return episodes.Select(e => e.SeasonNumber).Distinct()
                    .Select(s => new InteractionChoice(s == 0 ? DiscordText.Specials : DiscordText.SeasonLabel(s), s.ToString()));
            }

            return int.TryParse(interaction.GetOption<string>(SeasonOption), out var season)
                ? episodes.Where(e => e.SeasonNumber == season).Select(e => new InteractionChoice(DiscordText.EpisodeChoice(e.EpisodeNumber, e.Title), e.EpisodeNumber.ToString()))
                : Enumerable.Empty<InteractionChoice>();
        }

        // An album's tracks start with the whole album.
        private async Task<IEnumerable<InteractionChoice>> MusicChoicesAsync(DiscordInteraction interaction, (int BackendId, int ItemId) artist)
        {
            if (interaction.FocusedOption == AlbumOption)
            {
                return (await _flags.AlbumsWithFilesAsync(artist.BackendId, artist.ItemId)).Select(a => new InteractionChoice(a.Label, a.Id.ToString()));
            }

            if (!int.TryParse(interaction.GetOption<string>(AlbumOption), out var album))
            {
                return Enumerable.Empty<InteractionChoice>();
            }

            var tracks = await _flags.TracksWithFilesAsync(artist.BackendId, album);

            return tracks.Select(t => new InteractionChoice(DiscordText.TrackChoice(t.Number, t.Title), t.Id.ToString()))
                .Prepend(new InteractionChoice(DiscordText.WholeAlbumChoice, "0"));
        }

        private static ContentType? TypeOf(DiscordInteraction interaction) =>
            RequestHandler.ParseRequestType(interaction.GetOption<string>(TypeOption)) is { } type && ContentTypes.IsOffered(type) ? type : null;

        private (int BackendId, int ItemId)? TitleKey(DiscordInteraction interaction, ContentType type) =>
            _picker.TitleOf(type, interaction.GetOption<string>(TitleOption));

        private ReplacePick PickOf(DiscordInteraction interaction, ContentType? type)
        {
            if (type is not { } kind || TitleKey(interaction, kind) is not { } title)
            {
                return null;
            }

            return kind switch
            {
                ContentType.Tv when Number(interaction, SeasonOption) is { } season && Number(interaction, EpisodeOption) is { } episode =>
                    new ReplacePick(kind, title.BackendId, title.ItemId, Season: season, Episode: episode),
                ContentType.Music when Number(interaction, AlbumOption) is { } album && TrackOf(interaction) is { } track =>
                    new ReplacePick(kind, title.BackendId, title.ItemId, AlbumId: album, TrackId: track),
                ContentType.Movie => new ReplacePick(kind, title.BackendId, title.ItemId),
                _ => null
            };
        }

        // Why the pick is incomplete: no title from the list, or a TV or music pick without its parts.
        private string Missing(DiscordInteraction interaction, ContentType? type) => type switch
        {
            { } kind when TitleKey(interaction, kind) == null => DiscordText.FlagShowNotFound,
            ContentType.Tv => DiscordText.FlagEpisodeNotFound,
            ContentType.Music => DiscordText.FlagMusicNotFound,
            _ => DiscordText.FlagShowNotFound
        };

        // The track picked, or 0 for the whole album when none is. Anything typed by hand instead of picked is no track,
        // never the whole album: replacing a whole album deletes every one of its files.
        private static int? TrackOf(DiscordInteraction interaction) =>
            string.IsNullOrEmpty(interaction.GetOption<string>(TrackOption)) ? 0 : Number(interaction, TrackOption);

        private static int? Number(DiscordInteraction interaction, string option) =>
            int.TryParse(interaction.GetOption<string>(option), out var value) ? value : null;
    }
}
