using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Music;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Handlers
{
    // An artist's request card after /request music: its quality menu, All albums, and the album picker (MusicCards). As
    // with a show's seasons, every step looks the artist up again, so a card left open shows what's true now.
    public class MusicRequestHandler : IInteractionHandler
    {
        private readonly ICallerResolver _callers;
        private readonly IRequestService _requests;
        private readonly IUserManagementService _users;
        private readonly IMusicKeyService _musicKeys;
        private readonly IQualitySwitchService _switches;

        public MusicRequestHandler(ICallerResolver callers, IRequestService requests, IUserManagementService users, IMusicKeyService musicKeys, IQualitySwitchService switches)
        {
            _callers = callers;
            _requests = requests;
            _users = users;
            _musicKeys = musicKeys;
            _switches = switches;
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes =>
            MusicRoutes.Buttons.Select(r => (InteractionKind.Button, r)).Concat(MusicRoutes.Menus.Select(r => (InteractionKind.SelectMenu, r)));

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var context = _callers.Resolve(interaction);
            var asAdmin = context.RightServer && context.IsAdmin && context.InAdminChannel;

            if (!asAdmin && context.UserDenial != null)
            {
                await responder.Ephemeral(context.UserDenial);
                return;
            }

            var args = interaction.CustomIdArgs;

            if (args.Count == 0 || !int.TryParse(args[0], out var artist))
            {
                await responder.Ephemeral(DiscordText.TitleNotFound);
                return;
            }

            var user = asAdmin ? _users.EnsureAdminUser(interaction.UserId, interaction.Username, interaction.DisplayName) : context.User;
            var caller = new RequestCaller(user, asAdmin, HandlerSupport.ActorFor(interaction, context) with { UserId = user.Id }, user.DisplayName);

            await responder.DeferAsync();
            var detail = await _requests.DetailAsync(caller, ContentType.Music, artist);

            if (detail.Error != null)
            {
                await responder.EditAsync(RequestCards.Stopped(ContentType.Music, detail.Error));
                return;
            }

            await StepAsync(interaction, responder, caller, detail.Value);
        }

        private async Task StepAsync(DiscordInteraction interaction, IInteractionResponder responder, RequestCaller caller, TitleState state)
        {
            var picks = PicksOf(interaction, state);

            if (interaction.Route == MusicRoutes.Switch && picks != null)
            {
                await SwitchAsync(responder, caller, state, picks.Quality);
                return;
            }

            // Requested since the card was shown, the card's way back, or another quality: the artist as it is now.
            if (state.Active != null || picks == null || interaction.Route is MusicRoutes.Back or MusicRoutes.Quality)
            {
                state.Quality = picks?.Quality ?? state.Quality;
                await responder.EditAsync(RequestCards.Detail(ContentType.Music, state));
                return;
            }

            state.Quality = picks.Quality;

            // Picks made in an album list that has changed since: picked again from the list as it is now.
            if (picks.Stamp != MusicCatalog.Stamp(state.Albums))
            {
                await responder.EditAsync(MusicCards.Picker(state, new AlbumPicks(picks.Artist, picks.Quality, 0, 0, MusicCatalog.Stamp(state.Albums), new List<int>()), MusicText.ListChanged));
                return;
            }

            switch (interaction.Route)
            {
                case MusicRoutes.All:
                    await RequestAsync(interaction, responder, caller, state, SeasonChoice.Everything with { Quality = picks.Quality });
                    break;

                case MusicRoutes.Confirm:
                    var keys = MusicCards.Picked(state, picks).Select(a => _musicKeys.KeyFor(a.ForeignId)).ToList();
                    await RequestAsync(interaction, responder, caller, state, new SeasonChoice(false, keys, false) { Quality = picks.Quality });
                    break;

                case MusicRoutes.Review:
                    await responder.EditAsync(picks.Picked.Any() ? MusicCards.Confirm(state, picks) : MusicCards.Picker(state, picks));
                    break;

                case MusicRoutes.Pick:
                    var (picked, tooMany) = MusicCards.WithPagePicks(state, picks, interaction.Values);
                    await responder.EditAsync(MusicCards.Picker(state, picked, tooMany ? MusicText.TooMany : null));
                    break;

                case MusicRoutes.Kind:
                    var kind = int.TryParse(FirstValue(interaction), out var k) ? k : 0;
                    await responder.EditAsync(MusicCards.Picker(state, picks with { Kind = kind, Page = 0 }));
                    break;

                default:
                    await responder.EditAsync(MusicCards.Picker(state, picks));
                    break;
            }
        }

        // Where the card is, from its custom ID: {artist}:{quality} on the card, then the kind and page, the album list's
        // stamp and the picks, as each step carries them. The quality menu's choice is its value. Null when unreadable.
        private static AlbumPicks PicksOf(DiscordInteraction interaction, TitleState state)
        {
            var args = interaction.CustomIdArgs.Select(a => int.TryParse(a, out var n) ? n : (int?)null).ToList();
            var artist = args[0].Value;
            var stamp = MusicCatalog.Stamp(state.Albums);
            var none = new List<int>();

            switch (interaction.Route)
            {
                case MusicRoutes.Quality:
                    return int.TryParse(FirstValue(interaction), out var chosen) ? new AlbumPicks(artist, chosen, 0, 0, stamp, none) : null;
                case MusicRoutes.All or MusicRoutes.Choose or MusicRoutes.Back or MusicRoutes.Switch when args.Count >= 2 && args[1].HasValue:
                    return new AlbumPicks(artist, args[1].Value, 0, 0, stamp, none);
                case MusicRoutes.Kind or MusicRoutes.Review or MusicRoutes.Confirm when args.Count >= 4 && args[1].HasValue && args[2].HasValue:
                    return new AlbumPicks(artist, args[1].Value, 0, 0, args[2].Value, AlbumPicks.Decode(interaction.CustomIdArgs[3]));
                case MusicRoutes.Pick or MusicRoutes.Page when args.Count >= 6 && args.Skip(1).Take(4).All(a => a.HasValue):
                    return new AlbumPicks(artist, args[1].Value, args[2].Value, args[3].Value, args[4].Value, AlbumPicks.Decode(interaction.CustomIdArgs[5]));
                default:
                    return null;
            }
        }

        private static string FirstValue(DiscordInteraction interaction) => interaction.Values.Count > 0 ? interaction.Values[0] : null;

        // An artist Lidarr has goes in at its own quality; another one picked is then switched to (higher) or asked for (lower).
        private async Task RequestAsync(DiscordInteraction interaction, IInteractionResponder responder, RequestCaller caller, TitleState state, SeasonChoice choice)
        {
            var result = await _requests.RequestAsync(caller, ContentType.Music, state.Item.ArtistKey.Value, choice);
            await RequestHandler.FinishAsync(_requests, interaction, responder, ContentType.Music, result, null, caller);

            if (result.Request != null && MusicCards.ChosenChange(state) != QualityChange.Same)
            {
                var switched = await _switches.SwitchAsync(caller, state.Item.ArtistKey.Value, choice.Quality.Value);
                await responder.Ephemeral(switched.Message);
            }
        }

        // The quality switch or ask: the card shows the artist as it is now, and what happened comes privately.
        private async Task SwitchAsync(IInteractionResponder responder, RequestCaller caller, TitleState state, int quality)
        {
            var key = state.Item.ArtistKey.Value;
            var result = await _switches.SwitchAsync(caller, key, quality);
            var now = await _requests.DetailAsync(caller, ContentType.Music, key);

            await responder.EditAsync(RequestCards.Detail(ContentType.Music, now.Value ?? state));
            await responder.Ephemeral(result.Message);
        }
    }
}
