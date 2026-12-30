using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Discord;
using Requestarr.Core.Discord.Help;
using Requestarr.Core.Discord.Interactions;

namespace Requestarr.Core.Test.Discord.Harness
{
    // Goes through help the way a reader does: pressing its buttons.
    public static class HelpWalk
    {
        // Every card that can be reached, by its path.
        public static Dictionary<string, InteractionReply> Cards(HelpBook book)
        {
            var cards = new Dictionary<string, InteractionReply> { [HelpCards.FirstPage] = HelpCards.First(book) };
            var toPress = new Queue<InteractionButton>(Buttons(cards[HelpCards.FirstPage].Cards.Single()));

            while (toPress.TryDequeue(out var button))
            {
                if (cards.ContainsKey(PathOf(button)))
                {
                    continue;
                }

                var card = cards[PathOf(button)] = Press(book, button);

                foreach (var next in Buttons(card.Cards.Single()))
                {
                    toPress.Enqueue(next);
                }
            }

            return cards;
        }

        public static InteractionReply Press(HelpBook book, InteractionButton button) => HelpCards.Show(book, PathOf(button));

        // Null on the first page, which has no Back.
        public static InteractionReply Back(HelpBook book, InteractionReply card) =>
            card.Cards.Single().Buttons.FirstOrDefault(b => b.Label == "Back") is { } back ? Press(book, back) : null;

        public static string Title(InteractionReply card) => card.Cards.Single().Text.Split("### ")[1].Split('\n')[0];

        // Everything on it to read.
        public static string Text(InteractionReply reply)
        {
            var card = reply.Cards.Single();

            return string.Join("\n", new[] { card.Text }
                .Concat(card.Rows.Select(r => r.Text))
                .Concat(card.Menu.Options.Select(o => $"{o.Label}\n{o.Description}"))
                .Append(card.Credit?.Text));
        }

        public static IEnumerable<string> Ids(InteractionCard card) =>
            Buttons(card).Select(b => b.CustomId).Append(card.Menu.CustomId);

        // How many parts Discord counts in a message.
        public static int Parts(IEnumerable<IMessageComponent> components) => components.Sum(c => 1 + c switch
        {
            ContainerComponent container => Parts(container.Components),
            ActionRowComponent row => Parts(row.Components),
            SectionComponent section => Parts(section.Components) + 1,
            _ => 0
        });

        public static IEnumerable<string> CommandsNamed(string text) =>
            Regex.Matches(text, "`/([a-z ]+)`").Select(m => m.Groups[1].Value).Distinct();

        // The Open buttons of its rows, then those at the bottom.
        public static IEnumerable<InteractionButton> Buttons(InteractionCard card) => card.Rows.Select(r => r.Button).Concat(card.Buttons);

        private static string PathOf(InteractionButton button) => button.CustomId.Split(':')[2];
    }
}
