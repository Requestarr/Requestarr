using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Discord.Help;
using Requestarr.Core.Discord.Help.Admins;
using Requestarr.Core.Discord.Help.Members;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Handlers
{
    // User help (/help, the user panel's Help) and admin help (/admin help, the admin panel's Help),
    // kept apart: user help never shows admin topics, even to an admin. Visible only to the asker.
    public class HelpHandler : IInteractionHandler
    {
        // The menu and Back of help from before it had cards.
        private const string OldMenu = "help";
        private const string OldBack = "help-home";

        private readonly ICallerResolver _callers;
        private readonly IHelpViewers _viewers;

        public HelpHandler(ICallerResolver callers, IHelpViewers viewers)
        {
            _callers = callers;
            _viewers = viewers;
        }

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.SlashCommand, "help"),
            (InteractionKind.SlashCommand, "admin help"),
            (InteractionKind.Button, PanelRoutes.Help),
            (InteractionKind.Button, PanelRoutes.AdminHelp),
            (InteractionKind.Button, HelpCards.RouteOpen),
            (InteractionKind.SelectMenu, HelpCards.RouteTopic),
            (InteractionKind.SelectMenu, OldMenu),
            (InteractionKind.Button, OldBack)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var caller = _callers.Resolve(interaction);
            var tree = TreeOf(interaction);

            if (tree != HelpTree.User && caller.AdminDenial != null)
            {
                await responder.Ephemeral(caller.AdminDenial);
                return;
            }

            if (BookOf(tree, caller) is not { } book)
            {
                await responder.Ephemeral(caller.RightServer ? DiscordText.NotAUser : DiscordText.WrongServer);
                return;
            }

            await (interaction.Route switch
            {
                HelpCards.RouteOpen => responder.UpdateMessageAsync(HelpCards.Show(book, interaction.CustomIdArgs.ElementAtOrDefault(1))),
                HelpCards.RouteTopic => responder.UpdateMessageAsync(HelpCards.Show(book, interaction.Values.ElementAtOrDefault(0))),

                // Opened anew, also from the old menu or Back: a plain message can't become a card.
                _ => responder.RespondAsync(HelpCards.First(book))
            });
        }

        // Which help was opened, or the one the pressed button or menu belongs to.
        private static HelpTree TreeOf(DiscordInteraction interaction) => interaction.Route switch
        {
            "help" when interaction.Kind == InteractionKind.SlashCommand => HelpTree.User,
            "admin help" or PanelRoutes.AdminHelp => HelpTree.Admin,
            PanelRoutes.Help => HelpTree.User,
            _ => HelpTrees.Parse(interaction.CustomIdArgs.ElementAtOrDefault(0))
        };

        // Null when there's none for them.
        private HelpBook BookOf(HelpTree tree, CallerContext caller) => tree switch
        {
            HelpTree.Admin => AdminHelp.Book(_viewers.ForAdmins()),
            HelpTree.AdminUser => AdminHelp.MembersBook(_viewers.ForAdmins()),
            _ => Viewer(caller) is { } viewer ? MemberHelp.Book(viewer) : null
        };

        // An active member reads about what they have; an admin who isn't a member about everything.
        private HelpViewer Viewer(CallerContext caller)
        {
            if (!caller.RightServer)
            {
                return null;
            }

            if (caller.User is { Status: UserStatus.Active, PrivateChannelId: not null } member)
            {
                return _viewers.For(member);
            }

            return caller.IsAdmin ? _viewers.Everything() : null;
        }
    }
}
