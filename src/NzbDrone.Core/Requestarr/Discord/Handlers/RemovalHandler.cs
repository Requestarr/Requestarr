using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Handlers
{
    // Removals in Discord: the requester's Yes / No and every voter's Keep it (in their own channels),
    // the requester's Remove… on their request message, and the admin's Delete (feed card), Remove a
    // title (admin panel, searching every library), Force and Drop.
    public class RemovalHandler : IInteractionHandler
    {
        private readonly ICallerResolver _callers;
        private readonly IRemovalService _removals;
        private readonly IRequestService _requests;
        private readonly IRemovalSettings _settings;

        public RemovalHandler(ICallerResolver callers, IRemovalService removals, IRequestService requests, IRemovalSettings settings)
        {
            _callers = callers;
            _removals = removals;
            _requests = requests;
            _settings = settings;
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.Button, RemovalRoutes.Answer),
            (InteractionKind.Button, RemovalRoutes.Keep),
            (InteractionKind.Button, RemovalRoutes.Unkeep),
            (InteractionKind.Button, RemovalRoutes.User),
            (InteractionKind.SelectMenu, RemovalRoutes.UserScope),
            (InteractionKind.Button, RemovalRoutes.UserGo),
            (InteractionKind.Button, RemovalRoutes.Feed),
            (InteractionKind.Button, RemovalRoutes.Admin),
            (InteractionKind.SelectMenu, RemovalRoutes.AdminScope),
            (InteractionKind.Button, RemovalRoutes.AdminGo),
            (InteractionKind.Button, RemovalRoutes.AdminForce),
            (InteractionKind.Button, RemovalRoutes.AdminForceYes),
            (InteractionKind.Button, RemovalRoutes.Force),
            (InteractionKind.Button, RemovalRoutes.ForceYes),
            (InteractionKind.Button, RemovalRoutes.Drop),
            (InteractionKind.Button, RemovalRoutes.ByHand),
            (InteractionKind.Button, RemovalRoutes.Search),
            (InteractionKind.ModalSubmit, RemovalRoutes.SearchForm),
            (InteractionKind.SelectMenu, RemovalRoutes.Pick),
            (InteractionKind.Button, RemovalRoutes.History),
            (InteractionKind.Button, RemovalRoutes.HistoryGo),
            (InteractionKind.Button, RemovalRoutes.HistoryForce),
            (InteractionKind.Button, RemovalRoutes.HistoryForceYes)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var caller = _callers.Resolve(interaction);
            var args = interaction.CustomIdArgs;
            var actor = HandlerSupport.ActorFor(interaction, caller);

            switch (interaction.Route)
            {
                // Users, in their own channels.
                case RemovalRoutes.Answer:
                case RemovalRoutes.Keep:
                case RemovalRoutes.Unkeep:
                case RemovalRoutes.User:
                case RemovalRoutes.UserScope:
                case RemovalRoutes.UserGo:
                {
                    if (caller.UserDenial != null)
                    {
                        await responder.Ephemeral(caller.UserDenial);
                        return;
                    }

                    await HandleUser(interaction, responder, caller.User, actor, args);
                    return;
                }

                default:
                {
                    var denial = interaction.Route is RemovalRoutes.Search or RemovalRoutes.SearchForm or RemovalRoutes.Pick ? caller.AdminDenial : caller.AdminButtonDenial;

                    if (denial != null)
                    {
                        await responder.Ephemeral(denial);
                        return;
                    }

                    await HandleAdmin(interaction, responder, caller, actor, args);
                    return;
                }
            }
        }

        private async Task HandleUser(DiscordInteraction interaction, IInteractionResponder responder, RequestarrUser user, Audit.Actor actor, IReadOnlyList<string> args)
        {
            var id = IntAt(args, 0);

            switch (interaction.Route)
            {
                case RemovalRoutes.Answer:
                {
                    await responder.DeferAsync();
                    var result = await _removals.AnswerAsync(id, user, actor, args.Count > 1 && args[1] == "y");

                    if (!result.Success)
                    {
                        await responder.Ephemeral(result.Message);
                    }

                    return;
                }

                case RemovalRoutes.Keep:
                case RemovalRoutes.Unkeep:
                    await SetKeep(interaction, responder, user, actor, id);
                    return;

                case RemovalRoutes.User:
                case RemovalRoutes.UserScope:
                    await ShowUserCard(interaction, responder, user, id);
                    return;

                case RemovalRoutes.UserGo:
                {
                    var result = await _removals.StartByUserAsync(user, actor, id, RemovalRoutes.Decode(args.Count > 1 ? args[1] : null));
                    await responder.UpdateMessageAsync(new InteractionReply { Content = result.Message });
                    return;
                }
            }
        }

        // A voter's Keep it, or taking it back.
        private async Task SetKeep(DiscordInteraction interaction, IInteractionResponder responder, RequestarrUser user, Audit.Actor actor, int id)
        {
            var keep = interaction.Route == RemovalRoutes.Keep;
            var result = await _removals.SetKeepAsync(id, user, actor, keep);
            var proposal = _removals.Find(id);

            if (!result.Success || proposal == null)
            {
                await responder.Ephemeral(result.Message);
                return;
            }

            // The prompt changes in place: their keep is noted (and can be taken back).
            await responder.UpdateMessageAsync(new InteractionReply
            {
                Content = $"<@{interaction.UserId}> {DiscordText.RemovalPrompt(proposal, proposal.WindowClosesAt.Value, keep)}",
                KeepEmbeds = true,
                Buttons = RemovalService.KeepButtons(proposal, keep)
            });
            await responder.Ephemeral(result.Message);
        }

        // Remove… on the requester's own request message opens their card; its season menu updates it.
        private async Task ShowUserCard(DiscordInteraction interaction, IInteractionResponder responder, RequestarrUser user, int requestId)
        {
            var request = _requests.Find(requestId);

            if (request == null || request.OwnerUserId != user.Id)
            {
                await responder.Ephemeral(DiscordText.RemovalOnlyYours);
                return;
            }

            var target = await _removals.TargetForRequestAsync(requestId);

            if (target.Error != null)
            {
                await responder.Ephemeral(target.Error);
                return;
            }

            var scope = interaction.Route == RemovalRoutes.UserScope ? FromMenu(interaction.Values) : new List<int>();
            var card = UserCard(request, target.Value, scope);

            if (interaction.Route == RemovalRoutes.User)
            {
                await responder.RespondAsync(card);
            }
            else
            {
                await responder.UpdateMessageAsync(card);
            }
        }

        private async Task HandleAdmin(DiscordInteraction interaction, IInteractionResponder responder, CallerContext caller, Audit.Actor actor, IReadOnlyList<string> args)
        {
            var adminName = interaction.DisplayName ?? interaction.Username;

            switch (interaction.Route)
            {
                case RemovalRoutes.Search:
                    await responder.ShowModalAsync(new InteractionModal
                    {
                        CustomId = RemovalRoutes.SearchForm,
                        Title = DiscordText.RemoveSearchTitle,
                        Fields = new List<InteractionTextField> { new(RemovalRoutes.SearchField, DiscordText.RemoveSearchField, Required: true, MaxLength: 100, Paragraph: false) }
                    });
                    return;

                case RemovalRoutes.SearchForm:
                    await ShowSearchResults(interaction, responder);
                    return;

                case RemovalRoutes.Pick:
                case RemovalRoutes.Feed:
                case RemovalRoutes.Admin:
                case RemovalRoutes.AdminScope:
                    await ShowAdminCard(interaction, responder, args);
                    return;

                case RemovalRoutes.AdminForce:
                    await ConfirmAdminForce(responder, args);
                    return;

                case RemovalRoutes.AdminGo:
                case RemovalRoutes.AdminForceYes:
                {
                    await responder.DeferAsync();
                    var result = await _removals.StartByAdminAsync(actor, adminName, caller.User?.Id, IntAt(args, 0), IntAt(args, 1), RemovalRoutes.Decode(args.Count > 2 ? args[2] : null), interaction.Route == RemovalRoutes.AdminForceYes);
                    await responder.EditAsync(new InteractionReply { Content = result.Message });
                    return;
                }

                case RemovalRoutes.History:
                case RemovalRoutes.HistoryForce:
                case RemovalRoutes.HistoryGo:
                case RemovalRoutes.HistoryForceYes:
                    await HandleHistory(interaction.Route, responder, actor, adminName, caller.User?.Id, IntAt(args, 0));
                    return;

                case RemovalRoutes.Force:
                    await ConfirmForce(responder, IntAt(args, 0));
                    return;

                case RemovalRoutes.ForceYes:
                {
                    await responder.DeferAsync();
                    var result = await _removals.ForceAsync(IntAt(args, 0), actor, adminName, caller.User?.Id);
                    await responder.EditAsync(new InteractionReply { Content = result.Message });
                    return;
                }

                case RemovalRoutes.Drop:
                    await responder.Reply(await _removals.DropAsync(IntAt(args, 0), actor, adminName, caller.User?.Id));
                    return;

                case RemovalRoutes.ByHand:
                    await responder.Reply(await _removals.DeletedByHandAsync(IntAt(args, 0), actor, adminName, caller.User?.Id));
                    return;
            }
        }

        // Remove a title: the titles in every library matching the search, as a menu.
        private async Task ShowSearchResults(DiscordInteraction interaction, IInteractionResponder responder)
        {
            interaction.Fields.TryGetValue(RemovalRoutes.SearchField, out var term);

            // History matches keep up to half the menu, so a search with many library matches still shows them.
            var history = _removals.SearchHistory(term).Take(DiscordLimits.ChoicesPerMenu / 2).ToList();
            var options = (await _removals.SearchLibraryAsync(term))
                .Take(DiscordLimits.ChoicesPerMenu - history.Count)
                .Select(t => new InteractionSelectOption(DiscordText.RemovalChoice(t), $"{t.Instance.Id}:{t.Title.Id}"))
                .Concat(history.Select(r => new InteractionSelectOption(DiscordText.RemovalHistoryChoice(r), $"{RemovalRoutes.HistoryChoice}:{r.Id}")))
                .ToList();

            if (options.Count == 0)
            {
                await responder.Ephemeral(DiscordText.RemovalNothingFound);
                return;
            }

            await responder.RespondAsync(new InteractionReply
            {
                Content = DiscordText.RemovalSearchResults(term, options.Count),
                Ephemeral = true,
                SelectMenu = new InteractionSelectMenu
                {
                    CustomId = RemovalRoutes.Pick,
                    Placeholder = DiscordText.RemovalPickPlaceholder,
                    Options = options
                }
            });
        }

        // The admin's removal card for a title: a new private one from a feed card's Delete; anywhere
        // else (the search menu, the card's season menu, Back) the message is updated in place.
        private async Task ShowAdminCard(DiscordInteraction interaction, IInteractionResponder responder, IReadOnlyList<string> args)
        {
            if (HistoryRequest(interaction, args) is { } history)
            {
                await ShowHistoryCard(interaction, responder, history);
                return;
            }

            var target = interaction.Route switch
            {
                RemovalRoutes.Pick => await Target(interaction.Values.Count > 0 ? interaction.Values[0] : null),
                RemovalRoutes.Feed => await _removals.TargetForRequestAsync(IntAt(args, 0)),
                _ => await _removals.TargetAsync(IntAt(args, 0), IntAt(args, 1))
            };

            if (target.Error != null)
            {
                await responder.Ephemeral(target.Error);
                return;
            }

            var card = AdminCard(target.Value, interaction.Route == RemovalRoutes.AdminScope ? FromMenu(interaction.Values) : new List<int>());

            if (interaction.Route is RemovalRoutes.Feed)
            {
                await responder.RespondAsync(card);
            }
            else
            {
                await responder.UpdateMessageAsync(card);
            }
        }

        // Force on the admin's removal card for a library title: what goes, then Yes or Back.
        private async Task ConfirmAdminForce(IInteractionResponder responder, IReadOnlyList<string> args)
        {
            var target = await _removals.TargetAsync(IntAt(args, 0), IntAt(args, 1));
            var seasons = RemovalRoutes.Decode(args.Count > 2 ? args[2] : null);

            await responder.UpdateMessageAsync(new InteractionReply
            {
                Content = DiscordText.RemovalConfirmForce(target.Value == null ? "it" : DiscordText.RemovalScope(target.Value, seasons), _settings.DeleteFiles),
                Buttons = new List<InteractionButton>
                {
                    new() { CustomId = $"{RemovalRoutes.AdminForceYes}:{IntAt(args, 0)}:{IntAt(args, 1)}:{RemovalRoutes.Encode(seasons)}", Label = DiscordText.ConfirmDeleteLabel, Style = ButtonStyle.Danger },
                    new() { CustomId = $"{RemovalRoutes.Admin}:{IntAt(args, 0)}:{IntAt(args, 1)}", Label = DiscordText.BackLabel, Style = ButtonStyle.Secondary }
                }
            });
        }

        // A Not in library request's removal card, its Force confirmation, and starting it, as the web app's history removal.
        private async Task HandleHistory(string route, IInteractionResponder responder, Audit.Actor actor, string adminName, int? adminUserId, int requestId)
        {
            switch (route)
            {
                case RemovalRoutes.History:
                    await responder.UpdateMessageAsync(HistoryCard(_requests.Find(requestId)));
                    return;

                case RemovalRoutes.HistoryForce:
                    await responder.UpdateMessageAsync(HistoryForceConfirm(_requests.Find(requestId)));
                    return;

                default:
                    await responder.DeferAsync();
                    var result = await _removals.StartRecordByAdminAsync(actor, adminName, adminUserId, requestId, new List<int>(), route == RemovalRoutes.HistoryForceYes);
                    await responder.EditAsync(new InteractionReply { Content = result.Message });
                    return;
            }
        }

        // A Not in library request picked in Remove a title, or the Delete on its feed card; null for a library title.
        private Request HistoryRequest(DiscordInteraction interaction, IReadOnlyList<string> args)
        {
            var id = interaction.Route switch
            {
                RemovalRoutes.Pick => HistoryChoiceId(interaction.Values),
                RemovalRoutes.Feed => IntAt(args, 0),
                _ => 0
            };

            return id > 0 && _requests.Find(id) is { } request && RemovalService.IsRecordOnly(request) ? request : null;
        }

        // The request of a search result picked for a Not in library title (h:{request}); 0 for a library title.
        private static int HistoryChoiceId(IReadOnlyList<string> values) =>
            values.Count > 0 && values[0].StartsWith($"{RemovalRoutes.HistoryChoice}:", StringComparison.Ordinal) ? IntAt(values[0].Split(':'), 1) : 0;

        private static async Task ShowHistoryCard(DiscordInteraction interaction, IInteractionResponder responder, Request request)
        {
            if (interaction.Route is RemovalRoutes.Feed)
            {
                await responder.RespondAsync(HistoryCard(request));
            }
            else
            {
                await responder.UpdateMessageAsync(HistoryCard(request));
            }
        }

        // The admin's removal card for a title Sonarr and Radarr don't have: no seasons to choose, Start or Force.
        private static InteractionReply HistoryCard(Request request) => request == null
            ? new InteractionReply { Content = DiscordText.RequestNotFound, Ephemeral = true }
            : new InteractionReply
            {
                Content = DiscordText.RemovalHistoryCard(request),
                Ephemeral = true,
                Buttons = new List<InteractionButton>
                {
                    new() { CustomId = $"{RemovalRoutes.HistoryGo}:{request.Id}", Label = DiscordText.StartRemovalLabel, Style = ButtonStyle.Primary },
                    new() { CustomId = $"{RemovalRoutes.HistoryForce}:{request.Id}", Label = DiscordText.ForceRemovalLabel, Style = ButtonStyle.Danger }
                }
            };

        private static InteractionReply HistoryForceConfirm(Request request) => request == null
            ? new InteractionReply { Content = DiscordText.RequestNotFound, Ephemeral = true }
            : new InteractionReply
            {
                Content = DiscordText.RemovalHistoryConfirmForce(request),
                Ephemeral = true,
                Buttons = new List<InteractionButton>
                {
                    new() { CustomId = $"{RemovalRoutes.HistoryForceYes}:{request.Id}", Label = DiscordText.ForceRemovalLabel, Style = ButtonStyle.Danger },
                    new() { CustomId = $"{RemovalRoutes.History}:{request.Id}", Label = DiscordText.BackLabel, Style = ButtonStyle.Secondary }
                }
            };

        // Force on an open removal: a private confirmation first.
        private async Task ConfirmForce(IInteractionResponder responder, int proposalId)
        {
            var proposal = _removals.Find(proposalId);

            if (proposal == null || !proposal.IsOpen)
            {
                await responder.Ephemeral(proposal == null ? DiscordText.RemovalNotFound : DiscordText.RemovalAlreadyMoved(proposal));
                return;
            }

            await responder.RespondAsync(new InteractionReply
            {
                Content = DiscordText.RemovalConfirmForce(proposal, _settings.DeleteFiles),
                Ephemeral = true,
                Buttons = new List<InteractionButton> { new() { CustomId = $"{RemovalRoutes.ForceYes}:{proposal.Id}", Label = DiscordText.ConfirmDeleteLabel, Style = ButtonStyle.Danger } }
            });
        }

        private static int IntAt(IReadOnlyList<string> args, int index) => args.Count > index && int.TryParse(args[index], out var value) ? value : 0;

        private Task<LookupOutcome<RemovalTarget>> Target(string value)
        {
            var parts = (value ?? string.Empty).Split(':');
            return parts.Length == 2 && int.TryParse(parts[0], out var backend) && int.TryParse(parts[1], out var item)
                ? _removals.TargetAsync(backend, item)
                : Task.FromResult(LookupOutcome<RemovalTarget>.Fail(DiscordText.RemovalNotInLibrary));
        }

        // The admin's removal card: who's asked, what's removed (TV: the whole show or chosen seasons), Start or Force.
        private InteractionReply AdminCard(RemovalTarget target, List<int> seasons)
        {
            var at = $"{target.Instance.Id}:{target.Title.Id}";
            var scope = RemovalRoutes.Encode(seasons);
            var reply = new InteractionReply
            {
                Content = DiscordText.RemovalStartCard(target, seasons) + DeletingOff(),
                Ephemeral = true,
                SelectMenu = ScopeMenu($"{RemovalRoutes.AdminScope}:{at}", $"{RemovalRoutes.AdminForceYes}:{at}:", target, seasons),
                Buttons = new List<InteractionButton>
                {
                    new() { CustomId = $"{RemovalRoutes.AdminGo}:{at}:{scope}", Label = DiscordText.StartRemovalLabel, Style = ButtonStyle.Primary },
                    new() { CustomId = $"{RemovalRoutes.AdminForce}:{at}:{scope}", Label = DiscordText.ForceNowLabel, Style = ButtonStyle.Danger }
                }
            };

            return reply;
        }

        // Said on every card that starts a removal while deleting files is off on this server.
        private string DeletingOff() => _settings.DeleteFiles ? string.Empty : "\n" + DiscordText.DeletingOffNote;

        private InteractionReply UserCard(Request request, RemovalTarget target, List<int> seasons) => new()
        {
            Content = DiscordText.RemovalUserCard(target, seasons) + DeletingOff(),
            Ephemeral = true,
            SelectMenu = ScopeMenu($"{RemovalRoutes.UserScope}:{request.Id}", $"{RemovalRoutes.UserGo}:{request.Id}:", target, seasons),
            Buttons = new List<InteractionButton>
            {
                new() { CustomId = $"{RemovalRoutes.UserGo}:{request.Id}:{RemovalRoutes.Encode(seasons)}", Label = DiscordText.StartVoteLabel, Style = ButtonStyle.Danger }
            }
        };

        // TV: the whole show, or any of the seasons that have files; music: the whole artist, or any of its albums with
        // files, by name. Movies have no menu. As many can be chosen at once as fit behind the longest button the choice goes
        // into (longestButton, before its scope).
        private static InteractionSelectMenu ScopeMenu(string customId, string longestButton, RemovalTarget target, List<int> seasons)
        {
            if (target.Type is not (ContentType.Tv or ContentType.Music))
            {
                return null;
            }

            var music = target.Type == ContentType.Music;
            var options = new List<InteractionSelectOption> { new(music ? DiscordText.WholeArtistOption : DiscordText.WholeShowOption, "all", null, seasons.Count == 0) };
            var parts = target.Title.SeasonsWithFiles.Where(s => s > 0).Take(DiscordLimits.ChoicesPerMenu - 1).ToList();
            options.AddRange(parts.Select(s => new InteractionSelectOption(PartLabel(target, s), s.ToString(), null, seasons.Contains(s))));
            var most = parts.Count == 0 ? 1 : RemovalRoutes.MostThatFit(parts, DiscordLimits.CustomIdLength - longestButton.Length);

            return new InteractionSelectMenu { CustomId = customId, Placeholder = DiscordText.RemovalScopePlaceholder, MinValues = 1, MaxValues = Math.Min(options.Count, most + 1), Options = options };
        }

        private static string PartLabel(RemovalTarget target, int part) =>
            target.Type == ContentType.Music
                ? DiscordLimits.Truncate(target.AlbumsOf(new[] { part }).FirstOrDefault() ?? $"Album {part}", DiscordLimits.OptionLabelLength)
                : DiscordText.SeasonLabel(part);

        private static List<int> FromMenu(IReadOnlyList<string> values) =>
            values.Contains("all") ? new List<int>() : values.Select(v => int.TryParse(v, out var s) ? s : -1).Where(s => s >= 0).Distinct().OrderBy(s => s).ToList();
    }
}
