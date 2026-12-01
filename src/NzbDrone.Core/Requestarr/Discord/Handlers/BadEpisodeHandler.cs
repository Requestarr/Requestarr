using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Handlers
{
    // /bad-episode {show} {season} {episode} {reason} [note]: a member in their own channel flags an episode of any show in
    // the library. Show, season and episode are autocompleted from the TV Sonarrs; the flag replaces it at once.
    // Unfollow on the flag's message undoes the follow the flag made.
    public class BadEpisodeHandler : IInteractionHandler
    {
        public const string ShowOption = "show";
        public const string SeasonOption = "season";
        public const string EpisodeOption = "episode";
        public const string ReasonOption = "reason";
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
        private readonly IUserMediaAccessRepository _access;
        private readonly IBackendService _backends;

        public BadEpisodeHandler(ICallerResolver callers, IEpisodeFlagService flags, IUserMediaAccessRepository access, IBackendService backends)
        {
            _callers = callers;
            _flags = flags;
            _access = access;
            _backends = backends;
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.SlashCommand, BadEpisodeRoutes.Command),
            (InteractionKind.Autocomplete, BadEpisodeRoutes.Command),
            (InteractionKind.Button, BadEpisodeRoutes.Unfollow)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var caller = _callers.Resolve(interaction);

            if (interaction.Kind == InteractionKind.Autocomplete)
            {
                await responder.SuggestAsync(caller.UserDenial == null && CanRequestTv(caller.User) ? await ChoicesAsync(interaction) : Array.Empty<InteractionChoice>());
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

            if (!CanRequestTv(caller.User))
            {
                await responder.Ephemeral(DiscordText.AccessOff(ContentType.Tv));
                return;
            }

            await FlagAsync(interaction, responder, caller);
        }

        private async Task FlagAsync(DiscordInteraction interaction, IInteractionResponder responder, CallerContext caller)
        {
            var pick = PickOf(interaction);
            var chosen = interaction.GetOption<string>(ReasonOption);
            var reason = Reasons.Where(r => r.Value == chosen).Select(r => r.Reason).DefaultIfEmpty(FlagReason.Other).First();
            var note = interaction.GetOption<string>(NoteOption)?.Trim();

            if (pick == null)
            {
                await responder.Ephemeral(ShowKey(interaction.GetOption<string>(ShowOption)) == null ? DiscordText.FlagShowNotFound : DiscordText.FlagEpisodeNotFound);
                return;
            }

            if (reason == FlagReason.Other && string.IsNullOrWhiteSpace(note))
            {
                await responder.Ephemeral(DiscordText.FlagNoteNeeded);
                return;
            }

            // Sonarr is asked several things in turn, longer than Discord waits for an answer. The member's own channel is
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

        // The focused option's choices: shows from the whole library, then that show's seasons with files, then that
        // season's episodes with files. What's typed narrows each list.
        private async Task<IReadOnlyList<InteractionChoice>> ChoicesAsync(DiscordInteraction interaction)
        {
            var typed = interaction.GetOption<string>(interaction.FocusedOption)?.Trim() ?? string.Empty;

            if (interaction.FocusedOption == ShowOption)
            {
                return ShowChoices(await _flags.FindShowsAsync(typed));
            }

            if (ShowKey(interaction.GetOption<string>(ShowOption)) is not { } show)
            {
                return Array.Empty<InteractionChoice>();
            }

            var episodes = await _flags.EpisodesWithFilesAsync(show.BackendId, show.SeriesId);
            var choices = interaction.FocusedOption switch
            {
                SeasonOption => episodes.Select(e => e.SeasonNumber).Distinct()
                    .Select(s => new InteractionChoice(s == 0 ? DiscordText.Specials : DiscordText.SeasonLabel(s), s.ToString())),
                EpisodeOption when int.TryParse(interaction.GetOption<string>(SeasonOption), out var season) => episodes.Where(e => e.SeasonNumber == season)
                    .Select(e => new InteractionChoice(DiscordText.EpisodeChoice(e.EpisodeNumber, e.Title), e.EpisodeNumber.ToString())),
                _ => Enumerable.Empty<InteractionChoice>()
            };

            return choices.Where(c => c.Name.Contains(typed, StringComparison.OrdinalIgnoreCase)).Take(DiscordLimits.ChoicesPerMenu).ToList();
        }

        // The same show can be on two Sonarrs: then each says which.
        private static IReadOnlyList<InteractionChoice> ShowChoices(IReadOnlyList<LibraryShow> shows)
        {
            var several = shows.Select(s => s.Instance.Id).Distinct().Count() > 1;

            return shows.Select(s => new InteractionChoice(several ? $"{s.Label} · {s.Instance.Name}" : s.Label, $"{s.Instance.Id}:{s.Title.Id}")).ToList();
        }

        private static (int BackendId, int SeriesId)? ShowKey(string value)
        {
            var parts = value?.Split(':');

            return parts is { Length: 2 } && int.TryParse(parts[0], out var backendId) && int.TryParse(parts[1], out var seriesId) ? (backendId, seriesId) : null;
        }

        private static EpisodePick PickOf(DiscordInteraction interaction)
        {
            if (ShowKey(interaction.GetOption<string>(ShowOption)) is not { } show ||
                !int.TryParse(interaction.GetOption<string>(SeasonOption), out var season) ||
                !int.TryParse(interaction.GetOption<string>(EpisodeOption), out var episode))
            {
                return null;
            }

            return new EpisodePick(show.BackendId, show.SeriesId, season, episode);
        }

        // Anyone who can request TV can flag an episode.
        private bool CanRequestTv(RequestarrUser user) =>
            (_access.GetForUser(user.Id).FirstOrDefault(a => a.ContentType == ContentType.Tv)?.State ?? _backends.DefaultAccess(ContentType.Tv)) != AccessState.Off;
    }
}
