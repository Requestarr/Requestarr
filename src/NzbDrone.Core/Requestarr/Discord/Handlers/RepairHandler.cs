using System.Collections.Generic;
using System.Threading.Tasks;
using Requestarr.Core.Backends;
using Requestarr.Core.BadEpisodes;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Library;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Requests;
using Requestarr.Core.Upgrades;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Handlers
{
    // /repair {title}: a member in their own channel has a title put right on the media server. Title is autocompleted from
    // what's downloaded of every kind they can use; the rest is on a card only they see (RepairCards). What was done is a
    // message in their channel (Repairs). There only while a media server is connected.
    public class RepairHandler : IInteractionHandler
    {
        private readonly ICallerResolver _callers;
        private readonly IRepairs _repairs;
        private readonly IMediaServerFixes _fixes;
        private readonly IEpisodeFlagService _flags;
        private readonly IBackendService _backends;
        private readonly LibraryTitleOption _title;

        public RepairHandler(ICallerResolver callers, IRepairs repairs, IMediaServerFixes fixes, IEpisodeFlagService flags, ILibraryPicker picker, IBackendService backends)
        {
            _callers = callers;
            _repairs = repairs;
            _fixes = fixes;
            _flags = flags;
            _backends = backends;
            _title = new LibraryTitleOption(picker) { WhichRoute = RepairRoutes.Title, CancelRoute = RepairRoutes.Cancel, WithFiles = true };
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.SlashCommand, RepairRoutes.Command),
            (InteractionKind.Autocomplete, RepairRoutes.Command),
            (InteractionKind.SelectMenu, RepairRoutes.Title),
            (InteractionKind.SelectMenu, RepairRoutes.Season),
            (InteractionKind.SelectMenu, RepairRoutes.Episode),
            (InteractionKind.SelectMenu, RepairRoutes.Reason),
            (InteractionKind.Button, RepairRoutes.Go),
            (InteractionKind.Button, RepairRoutes.Cancel)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var caller = _callers.Resolve(interaction);
            var denial = caller.UserDenial ?? (_fixes.ServerName == null ? MediaServerFixText.NotConnected : null);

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
                case RepairRoutes.Cancel:
                    await responder.DeferAsync();
                    await responder.DeleteOriginalAsync();
                    return;
                case RepairRoutes.Command:
                case RepairRoutes.Title:
                    await _title.OpenAsync(interaction, responder, caller, key => CardAsync(key, RepairState.Start(key)));
                    return;
                default:
                    await CardStepAsync(interaction, responder, caller);
                    return;
            }
        }

        private async Task CardStepAsync(DiscordInteraction interaction, IInteractionResponder responder, CallerContext caller)
        {
            var state = RepairState.Parse(interaction.CustomIdArgs);

            if (await _title.UsableAsync(state == null ? null : $"{state.BackendId}:{state.ItemId}", responder, caller) is not { } key)
            {
                return;
            }

            if (interaction.Route != RepairRoutes.Go)
            {
                await responder.DeferAsync();
                await responder.EditAsync(await CardAsync(key, Picked(state, interaction.Route, interaction.Values.Count > 0 ? interaction.Values[0] : null)));
                return;
            }

            if (state.Reason is not { } reason)
            {
                await responder.Ephemeral(DiscordText.ReplacePickFirst);
                return;
            }

            await responder.UpdateMessageAsync(Said(UpgradeText.Working));
            var asked = await _repairs.AskAsync(caller.User, HandlerSupport.ActorFor(interaction, caller), new RepairPick(key, reason, state.Season, state.Episode));
            await responder.EditAsync(Said(asked.Message));
        }

        // The card with one more pick: another season starts on all of its episodes.
        private static RepairState Picked(RepairState state, string route, string value)
        {
            var page = PagedOptions.PageOf(value);
            int? number = int.TryParse(value, out var parsed) ? parsed : null;

            return route switch
            {
                RepairRoutes.Season when page != null => state with { SeasonPage = page.Value },
                RepairRoutes.Season => state with { Season = number, Episode = null, EpisodePage = 0 },
                RepairRoutes.Episode when page != null => state with { EpisodePage = page.Value },
                RepairRoutes.Episode => state with { Episode = number },
                _ => state with { Reason = RepairState.ReasonOf(value) }
            };
        }

        private async Task<InteractionReply> CardAsync(LibraryKey key, RepairState state)
        {
            if (_backends.Find(key.BackendId) is not { } instance)
            {
                return Said(DiscordText.FlagShowNotFound);
            }

            try
            {
                if (await _backends.ApiFor(instance).GetItemAsync(instance.Config, key.ItemId) is not { } item)
                {
                    return Said(DiscordText.FlagShowNotFound);
                }

                var episodes = key.Type == ContentType.Tv ? await _flags.EpisodesWithFilesAsync(key.BackendId, key.ItemId) : new List<EpisodeInfo>();

                return RepairCards.Card(DiscordText.TitleAndKind(Titles.WithYear(item.Title, item.Year), key.Type), key.Type, episodes, state, _fixes.ServerName);
            }
            catch (BackendException)
            {
                return Said(UpgradeText.AppUnavailable(instance.Name));
            }
        }

        private static InteractionReply Said(string text) => new() { Content = text, Ephemeral = true };
    }
}
