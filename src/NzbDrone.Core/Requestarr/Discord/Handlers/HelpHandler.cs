using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Discord.Gateway;
using Requestarr.Core.Discord.Help;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Metadata;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Handlers
{
    // User help (/help, the user panel's Help) and admin help (/admin help, the admin panel's Help),
    // kept apart: user help never shows admin topics, even to an admin. Visible only to the asker.
    public class HelpHandler : IInteractionHandler
    {
        private readonly ICallerResolver _callers;
        private readonly IUserMediaAccessRepository _access;
        private readonly IMediaServerAccountRepository _accounts;
        private readonly IMetadataService _metadata;
        private readonly Backends.IBackendService _backends;
        private readonly IMediaServerConnections _mediaServers;
        private readonly IRequestRepository _requests;
        private readonly IOptionalCommandCheck _optionalCommands;

        public HelpHandler(ICallerResolver callers, IUserMediaAccessRepository access, IMediaServerAccountRepository accounts, IMetadataService metadata, Backends.IBackendService backends, IMediaServerConnections mediaServers, IRequestRepository requests, IOptionalCommandCheck optionalCommands)
        {
            _optionalCommands = optionalCommands;
            _requests = requests;
            _mediaServers = mediaServers;
            _callers = callers;
            _access = access;
            _accounts = accounts;
            _metadata = metadata;
            _backends = backends;
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.SlashCommand, "help"),
            (InteractionKind.SlashCommand, "admin help"),
            (InteractionKind.Button, PanelRoutes.Help),
            (InteractionKind.Button, PanelRoutes.AdminHelp),
            (InteractionKind.SelectMenu, HelpCatalog.RouteTopic),
            (InteractionKind.Button, HelpCatalog.RouteHome)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var caller = _callers.Resolve(interaction);
            var entry = (interaction.Kind, interaction.Route) switch
            {
                (InteractionKind.SlashCommand, "help") or (InteractionKind.Button, PanelRoutes.Help) => HelpTree.User,
                (InteractionKind.SlashCommand, "admin help") or (InteractionKind.Button, PanelRoutes.AdminHelp) => HelpTree.Admin,
                _ => (HelpTree?)null
            };

            var args = interaction.CustomIdArgs;
            var picked = interaction.Values.Count > 0 ? interaction.Values[0] : null;
            var tree = entry ?? HelpCatalog.ParseKey(args.Count > 0 ? args[0] : null) ?? HelpTree.User;

            if (tree != HelpTree.User && caller.AdminDenial != null)
            {
                await responder.Ephemeral(caller.AdminDenial);
                return;
            }

            var viewer = (tree == HelpTree.User ? Viewer(caller) : Everything)?.WithTmdb(_metadata.CastEnabled);

            if (viewer == null)
            {
                await responder.Ephemeral(caller.RightServer ? DiscordText.NotAUser : DiscordText.WrongServer);
                return;
            }

            if (entry != null)
            {
                await responder.RespondAsync(HelpCatalog.Home(tree, viewer));
                return;
            }

            if (interaction.Route == HelpCatalog.RouteHome)
            {
                await responder.UpdateMessageAsync(HelpCatalog.Home(tree, viewer));
                return;
            }

            await responder.UpdateMessageAsync(Topic(tree, viewer, picked));
        }

        // The admin tree's users branch opens as a tree of its own.
        private InteractionReply Topic(HelpTree tree, HelpViewer viewer, string picked) =>
            tree == HelpTree.Admin && picked == HelpCatalog.UsersBranchKey
                ? HelpCatalog.Home(HelpTree.AdminUser, Everything.WithTmdb(_metadata.CastEnabled))
                : HelpCatalog.Topic(tree, viewer, picked);

        private string MediaServer => _mediaServers.ToLinkOn()?.ToString();

        // What every user could see, linking included: each type whose app has connected.
        private HelpViewer Everything => new HelpViewer(ContentTypes.Requestable.Where(_backends.EverConnected).ToList(), false, MediaServer: MediaServer ?? DiscordText.AnyMediaServer, Setup: _mediaServers.Setup()).With(_optionalCommands.Now());

        // An active user sees topics for their own access; an admin who isn't a user sees everything.
        private HelpViewer Viewer(CallerContext caller)
        {
            if (!caller.RightServer)
            {
                return null;
            }

            var user = caller.User;

            if (user != null && user.Status == UserStatus.Active && user.PrivateChannelId != null)
            {
                var access = _access.GetForUser(user.Id);
                var types = ContentTypes.Offered.Where(t => _backends.EverConnected(t) && (access.FirstOrDefault(a => a.ContentType == t)?.State ?? _backends.DefaultAccess(t)) != AccessState.Off).ToList();
                var imported = _requests.All().Any(r => r.Imported && r.OwnerUserId == user.Id);

                var linked = _accounts.GetForUser(user.Id).Any();

                return new HelpViewer(types, linked, MediaServer: MediaServer, Imported: imported, Setup: linked ? _mediaServers.Setup() : null).With(_optionalCommands.Now());
            }

            return caller.IsAdmin ? Everything : null;
        }
    }
}
