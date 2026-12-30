using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Discord.Help;
using Requestarr.Core.Discord.Help.Members;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.Users;

namespace Requestarr.Core.Discord.Handlers
{
    // User help (/help, the user panel's Help) and admin help (/admin help, the admin panel's Help),
    // kept apart: user help never shows admin topics, even to an admin. Visible only to the asker.
    public class HelpHandler : IInteractionHandler
    {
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
            (InteractionKind.SelectMenu, HelpCatalog.RouteTopic),
            (InteractionKind.Button, HelpCatalog.RouteHome)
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

            var viewer = tree == HelpTree.User ? Viewer(caller) : _viewers.Everything();

            if (viewer == null)
            {
                await responder.Ephemeral(caller.RightServer ? DiscordText.NotAUser : DiscordText.WrongServer);
                return;
            }

            if (tree == HelpTree.Admin)
            {
                await AdminHelpAsync(interaction, responder, viewer);
                return;
            }

            await MemberHelpAsync(interaction, responder, MemberHelp.Book(viewer, tree));
        }

        // Which help was opened, or the one the pressed button or menu belongs to.
        private static HelpTree TreeOf(DiscordInteraction interaction) => interaction.Route switch
        {
            "help" when interaction.Kind == InteractionKind.SlashCommand => HelpTree.User,
            "admin help" or PanelRoutes.AdminHelp => HelpTree.Admin,
            PanelRoutes.Help => HelpTree.User,
            _ => HelpTrees.Parse(interaction.CustomIdArgs.ElementAtOrDefault(0))
        };

        private static async Task MemberHelpAsync(DiscordInteraction interaction, IInteractionResponder responder, HelpBook book)
        {
            switch (interaction.Route)
            {
                case HelpCards.RouteOpen:
                    await responder.UpdateMessageAsync(HelpCards.Show(book, interaction.CustomIdArgs.ElementAtOrDefault(1)));
                    break;

                case HelpCards.RouteTopic:
                    await responder.UpdateMessageAsync(HelpCards.Show(book, interaction.Values.ElementAtOrDefault(0)));
                    break;

                // Opened anew, also from a menu or Back of help from before it had cards: a plain message can't become one.
                default:
                    await responder.RespondAsync(HelpCards.First(book));
                    break;
            }
        }

        private static async Task AdminHelpAsync(DiscordInteraction interaction, IInteractionResponder responder, HelpViewer viewer)
        {
            var picked = interaction.Values.ElementAtOrDefault(0);

            if (picked == HelpCatalog.UsersBranchKey)
            {
                await responder.RespondAsync(HelpCards.First(MemberHelp.Book(viewer, HelpTree.AdminUser)));
                return;
            }

            await (interaction.Route switch
            {
                HelpCatalog.RouteTopic => responder.UpdateMessageAsync(HelpCatalog.Topic(viewer, picked)),
                HelpCatalog.RouteHome => responder.UpdateMessageAsync(HelpCatalog.Home(viewer)),
                _ => responder.RespondAsync(HelpCatalog.Home(viewer))
            });
        }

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
