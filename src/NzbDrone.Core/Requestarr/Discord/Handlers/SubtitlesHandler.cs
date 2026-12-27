using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Library;
using Requestarr.Core.Subtitles;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Handlers
{
    // /subtitles {title}: a member in their own channel gets subtitles for something downloaded, in any language. Title is
    // autocompleted from the movies and shows they can use; the rest is on a card only they see (SubtitleCards), which
    // starts on the server's language and type and, for a show, on its newest season. There only while a subtitle app is
    // connected.
    public class SubtitlesHandler : IInteractionHandler
    {
        private const int LanguageLength = 50;

        private static readonly ContentType[] Subtitled = { ContentType.Movie, ContentType.Tv };

        private readonly ICallerResolver _callers;
        private readonly ISubtitleService _subtitles;
        private readonly ISubtitleConnection _connection;
        private readonly ILibraryPicker _picker;
        private readonly LibraryTitleOption _title;

        public SubtitlesHandler(ICallerResolver callers, ISubtitleService subtitles, ISubtitleConnection connection, ILibraryPicker picker)
        {
            _callers = callers;
            _subtitles = subtitles;
            _connection = connection;
            _picker = picker;
            _title = new LibraryTitleOption(picker) { WhichRoute = SubtitleRoutes.Title, CancelRoute = SubtitleRoutes.Cancel, WithFiles = true, Of = Subtitled };
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.SlashCommand, SubtitleRoutes.Command),
            (InteractionKind.Autocomplete, SubtitleRoutes.Command),
            (InteractionKind.SelectMenu, SubtitleRoutes.Title),
            (InteractionKind.SelectMenu, SubtitleRoutes.Season),
            (InteractionKind.SelectMenu, SubtitleRoutes.Episode),
            (InteractionKind.SelectMenu, SubtitleRoutes.Language),
            (InteractionKind.SelectMenu, SubtitleRoutes.Type),
            (InteractionKind.ModalSubmit, SubtitleRoutes.OtherLanguage),
            (InteractionKind.Button, SubtitleRoutes.Go),
            (InteractionKind.Button, SubtitleRoutes.Cancel),
            (InteractionKind.Button, SubtitleRoutes.Info)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var caller = _callers.Resolve(interaction);
            var denial = caller.UserDenial ?? (_connection.IsConnected ? null : SubtitleText.TurnedOff);

            if (interaction.Kind == InteractionKind.Autocomplete)
            {
                await _title.SuggestAsync(interaction, responder, caller, denial);
                return;
            }

            if (denial != null)
            {
                await responder.Ephemeral(denial);
                return;
            }

            switch (interaction.Route)
            {
                case SubtitleRoutes.Info:
                    await responder.Ephemeral(SubtitleText.KindsExplained);
                    return;
                case SubtitleRoutes.Cancel:
                    await responder.DeferAsync();
                    await responder.DeleteOriginalAsync();
                    return;
                case SubtitleRoutes.Command:
                case SubtitleRoutes.Title:
                    await _title.OpenAsync(interaction, responder, caller, OpenCardAsync);
                    return;
                default:
                    await CardStepAsync(interaction, responder, caller);
                    return;
            }
        }

        private async Task<InteractionReply> OpenCardAsync(LibraryKey key)
        {
            var view = await _subtitles.ViewAsync(key, null);
            return view.Message == null ? SubtitleCards.Card(view, Start(key, view.Episodes)) : Said(view.Message);
        }

        // A show starts on all of its newest downloaded season (not the specials, unless it has nothing else).
        private static SubtitlePick Start(LibraryKey key, IReadOnlyList<EpisodeInfo> episodes)
        {
            var seasons = episodes.Select(e => e.SeasonNumber).Distinct().OrderBy(s => s).ToList();
            var page = PagedOptions.PageWith(seasons.Count - 1, seasons.Count);

            return new SubtitlePick(key.BackendId, key.ItemId, seasons.Count == 0 ? null : seasons[^1], null, null, null, page, 0);
        }

        private async Task CardStepAsync(DiscordInteraction interaction, IInteractionResponder responder, CallerContext caller)
        {
            var pick = SubtitlePick.Parse(interaction.CustomIdArgs);

            if (await UsableAsync(pick == null ? null : _picker.TitleOf($"{pick.BackendId}:{pick.ItemId}"), responder, caller) is not { } key)
            {
                return;
            }

            var value = interaction.Values.Count > 0 ? interaction.Values[0] : null;

            switch (interaction.Route)
            {
                case SubtitleRoutes.Go:
                    await responder.UpdateMessageAsync(Said(SubtitleText.Working));
                    await responder.EditAsync(Said(await _subtitles.AskAsync(caller.User, HandlerSupport.ActorFor(interaction, caller), key, pick)));
                    return;
                case SubtitleRoutes.Language when value == SubtitleCards.OtherValue:
                    await responder.ShowModalAsync(new InteractionModal
                    {
                        CustomId = $"{SubtitleRoutes.OtherLanguage}:{pick.Id}",
                        Title = SubtitleText.LanguageTitle,
                        Fields = new List<InteractionTextField> { new(SubtitleRoutes.LanguageField, SubtitleText.LanguageLabel, MaxLength: LanguageLength, Paragraph: false) }
                    });
                    return;
                case SubtitleRoutes.OtherLanguage:
                    interaction.Fields.TryGetValue(SubtitleRoutes.LanguageField, out var typed);
                    await TypedLanguageAsync(responder, key, pick, typed);
                    return;
                default:
                    await responder.DeferAsync();
                    await ShowAsync(responder, key, Picked(pick, interaction.Route, value));
                    return;
            }
        }

        // The card with one more pick: another season starts on all of its episodes.
        private static SubtitlePick Picked(SubtitlePick pick, string route, string value)
        {
            var page = PagedOptions.PageOf(value);
            int? number = int.TryParse(value, out var parsed) ? parsed : null;
            var choice = value == SubtitleCards.DefaultValue ? null : value;

            return route switch
            {
                SubtitleRoutes.Season when page != null => pick with { SeasonPage = page.Value },
                SubtitleRoutes.Season => pick with { Season = number, Episode = null, EpisodePage = 0 },
                SubtitleRoutes.Episode when page != null => pick with { EpisodePage = page.Value },
                SubtitleRoutes.Episode => pick with { Episode = number },
                SubtitleRoutes.Language => pick with { Language = choice },
                _ => pick with { Type = SubtitleTypes.IsKnown(choice) ? choice : null }
            };
        }

        // The language typed in the form goes onto the card; one nobody knows, or that could be several, says so there.
        private async Task TypedLanguageAsync(IInteractionResponder responder, LibraryKey key, SubtitlePick pick, string typed)
        {
            await responder.DeferAsync();

            try
            {
                var found = await _subtitles.FindLanguagesAsync(typed);

                await (found.Count switch
                {
                    0 => ShowAsync(responder, key, pick, SubtitleText.UnknownLanguage(typed)),
                    1 => ShowAsync(responder, key, pick with { Language = found[0].Code }),
                    _ => ShowAsync(responder, key, pick, SubtitleText.SeveralLanguages(typed, found.Select(l => l.Name).ToList()))
                });
            }
            catch (SubtitleException)
            {
                await ShowAsync(responder, key, pick, SubtitleText.TurnedOff);
            }
        }

        private async Task ShowAsync(IInteractionResponder responder, LibraryKey key, SubtitlePick pick, string note = null)
        {
            var view = await _subtitles.ViewAsync(key, pick.Language);
            await responder.EditAsync(view.Message == null ? SubtitleCards.Card(view, pick, note) : Said(view.Message));
        }

        // The title, when it's a movie or a show the caller can use; otherwise they're told why not, and it's null.
        private async Task<LibraryKey> UsableAsync(LibraryKey key, IInteractionResponder responder, CallerContext caller)
        {
            if (key == null || !Subtitled.Contains(key.Type))
            {
                await responder.Ephemeral(SubtitleText.TitleNotFound);
                return null;
            }

            if (!_picker.CanUse(caller.User, caller.IsAdmin, key.Type))
            {
                await responder.Ephemeral(DiscordText.AccessOff(key.Type));
                return null;
            }

            return key;
        }

        private static InteractionReply Said(string text) => new() { Content = text, Ephemeral = true };
    }
}
