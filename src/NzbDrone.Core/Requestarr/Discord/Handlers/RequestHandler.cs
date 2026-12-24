using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Anime;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Editions;
using Requestarr.Core.Metadata;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Handlers
{
    // /request {type} {query}: users in their own channel, or the admin in the admin channel.
    // A request is one message that changes in place: results, details, then the final status. For TV,
    // "All seasons" sends at once; "Choose seasons" adds a menu and a plain-words confirmation. Buttons on cards from earlier versions keep working.
    public class RequestHandler : IInteractionHandler
    {
        public const int MaxListLines = 20;

        private readonly ICallerResolver _callers;
        private readonly IRequestService _requests;
        private readonly IUserManagementService _users;
        private readonly IUserMediaAccessRepository _access;
        private readonly IBackendService _backends;
        private readonly IMetadataService _metadata;
        private readonly ILanguageSwitchService _switches;

        // The cards whose versions are still being looked for, by the message each is in.
        private readonly ConcurrentDictionary<ulong, TitleState> _waiting = new();

        public RequestHandler(ICallerResolver callers,
                              IRequestService requests,
                              IUserManagementService users,
                              IUserMediaAccessRepository access,
                              IBackendService backends,
                              IMetadataService metadata,
                              ILanguageSwitchService switches)
        {
            _callers = callers;
            _requests = requests;
            _users = users;
            _access = access;
            _backends = backends;
            _metadata = metadata;
            _switches = switches;
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.SlashCommand, "request"),
            (InteractionKind.Autocomplete, "request"),
            (InteractionKind.SelectMenu, RequestRoutes.Pick),
            (InteractionKind.SelectMenu, RequestRoutes.TvPick),
            (InteractionKind.SelectMenu, RequestRoutes.Seasons),
            (InteractionKind.SelectMenu, RequestRoutes.Version),
            (InteractionKind.Button, RequestRoutes.Results),
            (InteractionKind.Button, RequestRoutes.Make),
            (InteractionKind.Button, RequestRoutes.Follow),
            (InteractionKind.Button, RequestRoutes.TvAll),
            (InteractionKind.Button, RequestRoutes.TvChoose),
            (InteractionKind.Button, RequestRoutes.TvPage),
            (InteractionKind.Button, RequestRoutes.TvReview),
            (InteractionKind.Button, RequestRoutes.TvConfirm),
            (InteractionKind.Button, RequestRoutes.TvBack),
            (InteractionKind.Button, RequestRoutes.TvLanguage),
            (InteractionKind.Button, RequestRoutes.Cancel)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var context = _callers.Resolve(interaction);
            var asAdmin = context.RightServer && context.IsAdmin && context.InAdminChannel;

            if (interaction.Kind == InteractionKind.Autocomplete)
            {
                // Why there's nothing to pick, rather than an empty list.
                var denied = asAdmin ? DiscordText.RequestInOwnChannel : context.UserDenial;
                await responder.SuggestAsync(denied != null ? HandlerSupport.Denied(denied) : TypeChoices(context, false, interaction.GetOption<string>("type")));
                return;
            }

            // The admin channel is for admin actions: admins request from their own channel, like everyone. (Buttons on
            // request messages already posted here keep working.)
            if (asAdmin && interaction.Kind == InteractionKind.SlashCommand)
            {
                await responder.Ephemeral(DiscordText.AdminRequestsInOwnChannel(OwnChannel(context)));
                return;
            }

            if (!asAdmin && context.UserDenial != null)
            {
                await responder.Ephemeral(context.UserDenial);
                return;
            }

            // Whatever is pressed on a card moves it on: versions still being looked for no longer belong on it.
            if (interaction.MessageId is { } messageId)
            {
                _waiting.TryRemove(messageId, out _);
            }

            var user = asAdmin ? _users.EnsureAdminUser(interaction.UserId, interaction.Username, interaction.DisplayName) : context.User;
            var caller = new RequestCaller(user, asAdmin, HandlerSupport.ActorFor(interaction, context) with { UserId = user.Id }, user.DisplayName);

            await RouteAsync(interaction, responder, caller);
        }

        private static string OwnChannel(CallerContext context) => context.User?.Status == Users.UserStatus.Active ? context.User.PrivateChannelId : null;

        // Each step of the request flow, for a caller allowed to take it.
        private async Task RouteAsync(DiscordInteraction interaction, IInteractionResponder responder, RequestCaller caller)
        {
            var args = interaction.CustomIdArgs;

            switch (interaction.Kind, interaction.Route)
            {
                case (InteractionKind.SlashCommand, _):
                    await HandleRequestCommand(interaction, responder, caller);
                    break;

                case (InteractionKind.SelectMenu, RequestRoutes.Pick):
                    await HandlePick(interaction, responder, caller);
                    break;

                case (InteractionKind.SelectMenu, RequestRoutes.Version):
                    await HandleVersion(interaction, responder, caller);
                    break;

                case (InteractionKind.Button, RequestRoutes.Results):
                    await HandleBackToResults(interaction, responder, caller);
                    break;

                // All seasons sends straight away; the final status says exactly what was requested.
                case (InteractionKind.Button, RequestRoutes.TvAll):
                    await RequestTv(interaction, responder, caller, SeasonChoice.Everything, VersionAt(args, 1));
                    break;

                case (InteractionKind.Button, RequestRoutes.TvConfirm):
                    await RequestTv(interaction, responder, caller, args.Count > 1 ? RequestCards.DecodeSeasons(args[1]) : null, VersionAt(args, 2));
                    break;

                case (InteractionKind.Button, RequestRoutes.TvLanguage):
                    await HandleLanguage(interaction, responder, caller);
                    break;

                // The single season menu on cards from before the two-path flow.
                case (InteractionKind.SelectMenu, RequestRoutes.Seasons):
                    await RequestTv(interaction, responder, caller, RequestCards.ParseSeasons(interaction.Values));
                    break;

                case (InteractionKind.Button, RequestRoutes.TvChoose):
                case (InteractionKind.Button, RequestRoutes.TvBack):
                case (InteractionKind.Button, RequestRoutes.TvPage):
                case (InteractionKind.Button, RequestRoutes.TvReview):
                case (InteractionKind.SelectMenu, RequestRoutes.TvPick):
                    await HandleSeasonStep(interaction, responder, caller);
                    break;

                case (InteractionKind.Button, RequestRoutes.Cancel):
                    await HandleCancel(interaction, responder, caller);
                    break;

                // Follow only ever follows. Old TV cards used req-make for Follow, so it means the same.
                case (InteractionKind.Button, RequestRoutes.Follow):
                case (InteractionKind.Button, RequestRoutes.Make) when RequestCards.ParseTypeKey(First(args)) == ContentType.Tv:
                    await HandleFollow(interaction, responder, caller);
                    break;

                case (InteractionKind.Button, RequestRoutes.Make):
                    await HandleMake(interaction, responder, caller);
                    break;
            }
        }

        // A title picked from the search results: its card.
        private async Task HandlePick(DiscordInteraction interaction, IInteractionResponder responder, RequestCaller caller)
        {
            var args = interaction.CustomIdArgs;
            var type = RequestCards.ParseTypeKey(First(args));

            if (type == null || !int.TryParse(First(interaction.Values), out var id))
            {
                await responder.Ephemeral(DiscordText.TitleNotFound);
                return;
            }

            await responder.DeferAsync();
            await ShowDetail(responder, caller, type.Value, id, args.Count > 1 ? string.Join(":", args.Skip(1)) : null);
        }

        // A version picked on a title's card: the card for that version.
        private async Task HandleVersion(DiscordInteraction interaction, IInteractionResponder responder, RequestCaller caller)
        {
            var args = interaction.CustomIdArgs;
            var type = RequestCards.ParseTypeKey(First(args));

            if (type == null || args.Count < 2 || !int.TryParse(args[1], out var id))
            {
                await responder.Ephemeral(DiscordText.TitleNotFound);
                return;
            }

            await responder.DeferAsync();
            var detail = await _requests.DetailAsync(caller, type.Value, id, VersionAt(interaction.Values, 0));
            var query = args.Count > 2 ? string.Join(":", args.Skip(2)) : null;

            await responder.EditAsync(detail.Error == null
                ? RequestCards.Detail(type.Value, detail.Value, query)
                : RequestCards.Stopped(type.Value, detail.Error));
        }

        // The version a card's button or menu carries at this place; null for the server default. Cards from before
        // versions may carry something else there (a sub/dub choice), which isn't one.
        private static string VersionAt(IReadOnlyList<string> args, int place) => args.Count > place ? EditionList.Find(args[place])?.Key : null;

        // Back to results on an old search just searches again: nothing is changed.
        private async Task HandleBackToResults(DiscordInteraction interaction, IInteractionResponder responder, RequestCaller caller)
        {
            var args = interaction.CustomIdArgs;
            var type = RequestCards.ParseTypeKey(First(args));
            var query = args.Count > 1 ? string.Join(":", args.Skip(1)) : null;

            if (type == null || string.IsNullOrWhiteSpace(query))
            {
                await responder.Ephemeral(DiscordText.TitleNotFound);
                return;
            }

            await responder.DeferAsync();
            await ShowResults(responder, caller, type.Value, query);
        }

        // Request (movies; also Follow on movie cards from earlier versions).
        private async Task HandleMake(DiscordInteraction interaction, IInteractionResponder responder, RequestCaller caller)
        {
            var args = interaction.CustomIdArgs;
            var type = RequestCards.ParseTypeKey(First(args));

            if (type == null || args.Count < 2 || !int.TryParse(args[1], out var id))
            {
                await responder.Ephemeral(DiscordText.TitleNotFound);
                return;
            }

            await responder.DeferAsync();
            var result = await _requests.RequestAsync(caller, type.Value, id, null, VersionAt(args, 2));
            await Finish(interaction, responder, type.Value, result, SeasonText(result), caller);
        }

        // On a show that's in the library or requested, a member's ask to switch its language: the card shows the ask,
        // and what happened comes privately. On a card from before the default language (nothing requested yet), Dub
        // and Sub choose nothing any more: the card shows the title as it is now, and says why.
        private async Task HandleLanguage(DiscordInteraction interaction, IInteractionResponder responder, RequestCaller caller)
        {
            var args = interaction.CustomIdArgs;
            var language = args.Count > 1 ? AnimeDefaults.ParseKey(args[1]) : null;

            if (!int.TryParse(First(args), out var tvdbId) || language == null)
            {
                await responder.Ephemeral(DiscordText.TitleNotFound);
                return;
            }

            await responder.DeferAsync();
            var detail = await _requests.DetailAsync(caller, ContentType.Tv, tvdbId);

            if (detail.Error != null)
            {
                await responder.EditAsync(RequestCards.Stopped(ContentType.Tv, detail.Error));
                return;
            }

            if (!detail.Value.Item.LibraryId.HasValue && detail.Value.Active == null)
            {
                await responder.EditAsync(RequestCards.Detail(ContentType.Tv, detail.Value));
                await responder.Ephemeral(DiscordText.LanguageChoiceGone);
                return;
            }

            var result = await _switches.AskAsync(caller, tvdbId, language.Value);
            var now = await _requests.DetailAsync(caller, ContentType.Tv, tvdbId);
            await responder.EditAsync(RequestCards.Detail(ContentType.Tv, now.Value ?? detail.Value));
            await responder.Ephemeral(result.Message);
        }

        // Sends a TV request, unless the title was requested or added since the card was shown:
        // then nothing changes and the message shows the title as it is now.
        private async Task RequestTv(DiscordInteraction interaction, IInteractionResponder responder, RequestCaller caller, SeasonChoice choice, string version = null)
        {
            if (!int.TryParse(First(interaction.CustomIdArgs), out var tvdbId) || choice == null)
            {
                await responder.Ephemeral(choice == null ? DiscordText.ChooseSeasons : DiscordText.TitleNotFound);
                return;
            }

            await responder.DeferAsync();
            var detail = await _requests.DetailAsync(caller, ContentType.Tv, tvdbId, version);

            if (detail.Error == null && (detail.Value.InLibrary || detail.Value.Active != null))
            {
                await responder.EditAsync(RequestCards.Detail(ContentType.Tv, detail.Value));
                await responder.Ephemeral(RequestCards.InLibraryAndDone(detail.Value) ? DiscordText.AlreadyThereNote : DiscordText.NothingChanged(RequestCards.StateLine(detail.Value)));
                return;
            }

            var result = await _requests.RequestAsync(caller, ContentType.Tv, tvdbId, choice, version);
            await Finish(interaction, responder, ContentType.Tv, result, SeasonText(result), caller);
        }

        private async Task HandleFollow(DiscordInteraction interaction, IInteractionResponder responder, RequestCaller caller)
        {
            var args = interaction.CustomIdArgs;
            var type = RequestCards.ParseTypeKey(First(args));

            if (type == null || args.Count < 2 || !int.TryParse(args[1], out var id))
            {
                await responder.Ephemeral(DiscordText.TitleNotFound);
                return;
            }

            await responder.DeferAsync();
            var version = VersionAt(args, 2);
            var detail = await _requests.DetailAsync(caller, type.Value, id, version);

            if (detail.Error != null)
            {
                await responder.EditAsync(RequestCards.Stopped(type.Value, detail.Error));
                return;
            }

            var state = detail.Value;

            // Nothing active to follow any more (denied, cancelled, added), or already yours.
            if (state.Active == null || state.CallerOwnsActive || state.CallerFollows || RequestCards.InLibraryAndDone(state))
            {
                var why = state switch
                {
                    _ when RequestCards.InLibraryAndDone(state) => DiscordText.AlreadyThereNote,
                    { Active: null } => DiscordText.NothingToFollow,
                    _ => DiscordText.NothingChanged(RequestCards.StateLine(state))
                };

                await responder.EditAsync(RequestCards.Detail(type.Value, state));
                await responder.Ephemeral(why);
                return;
            }

            var result = await _requests.RequestAsync(caller, type.Value, id, null, version);
            await Finish(interaction, responder, type.Value, result, null, caller);
        }

        // Cancel re-checks on the server: only a pending request of the caller's is cancelled.
        // Late clicks change nothing; they get the current state privately and the message is
        // refreshed so its stale button goes away.
        private async Task HandleCancel(DiscordInteraction interaction, IInteractionResponder responder, RequestCaller caller)
        {
            var request = int.TryParse(First(interaction.CustomIdArgs), out var id) ? _requests.Find(id) : null;

            if (request == null)
            {
                await responder.Ephemeral(DiscordText.RequestNotFound);
                return;
            }

            var result = await _requests.CancelAsync(caller, id);
            var current = _requests.Find(id);

            if (!result.Success && current.OwnerUserId != caller.User.Id)
            {
                await responder.Ephemeral(result.Message);
                return;
            }

            await responder.UpdateMessageAsync(await _requests.StatusReplyAsync(current));

            if (!result.Success)
            {
                await responder.Ephemeral(DiscordText.NothingChanged(DiscordText.RequestState(current)));
            }
        }

        // The end of a request: the status, and for a pending request the message it lives in,
        // so it can be edited when an admin decides.
        private Task Finish(DiscordInteraction interaction, IInteractionResponder responder, ContentType type, RequestResult result, string seasonsText, RequestCaller caller) =>
            FinishAsync(_requests, interaction, responder, type, result, seasonsText, caller);

        public static async Task FinishAsync(IRequestService requests, DiscordInteraction interaction, IInteractionResponder responder, ContentType type, RequestResult result, string seasonsText, RequestCaller caller)
        {
            await responder.EditAsync(RequestCards.Final(type, result, seasonsText));

            if (result.Request == null || await responder.MessageIdAsync() is not { } messageId)
            {
                return;
            }

            // The message now about this request: the owner's once pending or sent (a sent anime series
            // can still switch language), a follower's while following.
            if (result.Outcome is RequestOutcome.Pending or RequestOutcome.Sent && result.Request.OwnerUserId == caller.User.Id)
            {
                requests.AttachMessage(result.Request.Id, interaction.ChannelId, messageId);
            }
            else if (result.Outcome == RequestOutcome.Following)
            {
                requests.AttachFollowerMessage(result.Request.Id, caller.User.Id, interaction.ChannelId, messageId);
            }
        }

        private async Task HandleSeasonStep(DiscordInteraction interaction, IInteractionResponder responder, RequestCaller caller)
        {
            var args = interaction.CustomIdArgs;

            if (!int.TryParse(First(args), out var tvdbId))
            {
                await responder.Ephemeral(DiscordText.TitleNotFound);
                return;
            }

            // Pages and menus carry {page}:{picks}; Continue carries just {picks}; the first step and Back neither. The
            // version picked comes after them.
            var picksAt = interaction.Route switch
            {
                RequestRoutes.TvReview => 1,
                RequestRoutes.TvPage or RequestRoutes.TvPick => 2,
                _ => 0
            };

            await responder.DeferAsync();
            var detail = await _requests.DetailAsync(caller, ContentType.Tv, tvdbId, VersionAt(args, picksAt + 1));

            if (detail.Error != null)
            {
                await responder.EditAsync(RequestCards.Stopped(ContentType.Tv, detail.Error));
                return;
            }

            var state = detail.Value;

            // Already requested or in the library since the card was shown: show the current state.
            if (state.InLibrary || state.Active != null || interaction.Route == RequestRoutes.TvBack)
            {
                await responder.EditAsync(RequestCards.Detail(ContentType.Tv, state));
                return;
            }

            var hasPage = interaction.Route is RequestRoutes.TvPage or RequestRoutes.TvPick;
            var page = hasPage && args.Count > 1 && int.TryParse(args[1], out var p) ? p : 0;
            var picks = picksAt > 0 && args.Count > picksAt ? RequestCards.DecodeSeasons(args[picksAt]) : null;

            // A sub/dub choice on custom IDs from before the default language (a last ":d" or ":s") is left unread.
            var reply = interaction.Route switch
            {
                RequestRoutes.TvChoose => RequestCards.SeasonPicker(state, 0, null),
                RequestRoutes.TvPage => RequestCards.SeasonPicker(state, page, picks),
                RequestRoutes.TvReview when picks != null => RequestCards.Confirm(state, picks),
                RequestRoutes.TvReview => RequestCards.SeasonPicker(state, 0, null),

                // The menu on a page: those picks replace that page's, the rest are kept.
                _ when args.Count > 1 => RequestCards.SeasonPicker(state, page, RequestCards.WithPagePicks(picks, RequestCards.PageSeasons(state.Item, page), interaction.Values)),

                // The single-page menu from before pages: straight to the confirmation.
                _ => RequestCards.Confirm(state, RequestCards.FromMenu(interaction.Values))
            };

            await responder.EditAsync(reply);
        }

        private async Task HandleRequestCommand(DiscordInteraction interaction, IInteractionResponder responder, RequestCaller caller)
        {
            var type = ParseRequestType(interaction.GetOption<string>("type"));
            var query = interaction.GetOption<string>("query")?.Trim();

            if (type == null)
            {
                await responder.Ephemeral(DiscordText.ChooseType);
                return;
            }

            if (!caller.AsAdmin && AccessState(caller.User, type.Value) == Users.AccessState.Off)
            {
                await responder.Ephemeral(DiscordText.AccessOff(type.Value));
                return;
            }

            if (string.IsNullOrWhiteSpace(query))
            {
                await responder.Ephemeral(DiscordText.NothingFound);
                return;
            }

            var (idType, id) = ParseIdQuery(query);

            if (idType != null)
            {
                if (idType != type)
                {
                    await responder.Ephemeral(idType == ContentType.Movie ? DiscordText.TmdbIsForMovies : DiscordText.TvdbIsForTv);
                    return;
                }

                await responder.DeferAsync();
                await ShowDetail(responder, caller, type.Value, id, null);
                return;
            }

            await responder.DeferAsync();
            await ShowResults(responder, caller, type.Value, query);
        }

        private async Task ShowResults(IInteractionResponder responder, RequestCaller caller, ContentType type, string query)
        {
            var results = await _requests.SearchAsync(caller, type, query);

            if (results.Error != null)
            {
                await responder.EditAsync(RequestCards.Stopped(type, results.Error));
                return;
            }

            // One match: skip the menu and go straight to its card.
            if (results.Value.Count == 1)
            {
                await ShowDetail(responder, caller, type, results.Value[0].ExternalId(type).Value, null);
                return;
            }

            await responder.EditAsync(RequestCards.SearchResults(type, query, results.Value, _metadata.CastEnabled));
        }

        // Only types the caller can actually request: access not off and an instance that has
        // connected at least once (admins: types with a backend). Comics and books aren't offered yet.
        private IReadOnlyList<InteractionChoice> TypeChoices(CallerContext context, bool asAdmin, string typed)
        {
            var types = ContentTypes.Offered
                .Where(t => asAdmin ? _backends.Default(t) != null : _backends.EverConnected(t) && AccessState(context.User, t) != Users.AccessState.Off);

            return types
                .Select(t => new InteractionChoice(DiscordText.Label(t), RequestCards.TypeKey(t)))
                .Where(c => string.IsNullOrWhiteSpace(typed) || c.Name.Contains(typed.Trim(), StringComparison.OrdinalIgnoreCase) || c.Value.Contains(typed.Trim(), StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        private AccessState AccessState(RequestarrUser user, ContentType type)
        {
            return _access.GetForUser(user.Id).FirstOrDefault(a => a.ContentType == type)?.State ?? _backends.DefaultAccess(type);
        }

        public static ContentType? ParseRequestType(string value) => value?.Trim().ToLowerInvariant() switch
        {
            "movie" or "movies" => ContentType.Movie,
            "tv" or "tv shows" or "show" or "shows" => ContentType.Tv,
            "music" => ContentType.Music,
            _ => null
        };

        public static (ContentType? Type, int Id) ParseIdQuery(string query)
        {
            var parts = query.Split(':', 2);

            if (parts.Length == 2 && int.TryParse(parts[1].Trim(), out var id) && id > 0)
            {
                switch (parts[0].Trim().ToLowerInvariant())
                {
                    case "tmdb":
                        return (ContentType.Movie, id);
                    case "tvdb":
                        return (ContentType.Tv, id);
                }
            }

            return (null, 0);
        }

        private async Task ShowDetail(IInteractionResponder responder, RequestCaller caller, ContentType type, int externalId, string query)
        {
            var detail = await _requests.DetailAsync(caller, type, externalId);

            if (detail.Error != null)
            {
                await responder.EditAsync(RequestCards.Stopped(type, detail.Error));
                return;
            }

            await responder.EditAsync(RequestCards.Detail(type, detail.Value, query));
            await AddVersionsAsync(responder, caller, type, externalId, query, detail.Value);
        }

        // The card is up already; its versions follow once they're found, if it's still the card in that message.
        private async Task AddVersionsAsync(IInteractionResponder responder, RequestCaller caller, ContentType type, int externalId, string query, TitleState shown)
        {
            if (await responder.MessageIdAsync() is not { } messageId)
            {
                return;
            }

            var card = new KeyValuePair<ulong, TitleState>(messageId, shown);
            _waiting[messageId] = shown;

            var isFound = await _requests.LookForVersionsAsync(type, shown);
            var detail = isFound ? await _requests.DetailAsync(caller, type, externalId) : null;

            // Last of all: anything pressed until now has moved the card on.
            if (_waiting.TryRemove(card) && detail is { Error: null })
            {
                await responder.EditAsync(RequestCards.Detail(type, detail.Value, query));
            }
        }

        // What was actually requested, in plain words, for the final status.
        private static string SeasonText(RequestResult result)
        {
            if (result.Request == null || result.Request.ContentType != ContentType.Tv)
            {
                return null;
            }

            return DiscordText.Seasons(result.Request);
        }

        private static string First(IReadOnlyList<string> values) => values.Count > 0 ? values[0] : null;
    }
}
