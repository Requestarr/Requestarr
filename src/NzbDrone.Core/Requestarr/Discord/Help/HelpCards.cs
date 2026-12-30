using System;
using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Discord.Interactions;

namespace Requestarr.Core.Discord.Help
{
    // Help's cards: one private message, changed in place. Every card has the menu of topics; Back goes up one level.
    public static class HelpCards
    {
        // "help-open:{tree}:{path}:{which button}": the last part only keeps two buttons to one page apart.
        public const string RouteOpen = "help-open";

        // "help-topic:{tree}:{the page it's on}": Discord keeps showing the last pick of a menu whose ID stays the same.
        public const string RouteTopic = "help-topic";

        public const string FirstPage = "first";
        public const string AllGuides = "all";

        private const string BackButton = "back";
        private const string PathSeparator = "/";
        private const string Between = " › ";

        // The page at a path. One the reader can't use any more opens as far as the path still goes.
        public static InteractionReply Show(HelpBook book, string path)
        {
            if (path == AllGuides)
            {
                return IndexCard(book, Array.Empty<HelpPage>(), DiscordText.HelpAllGuides, book.Topics);
            }

            var trail = Trail(book, path);

            return trail.LastOrDefault() switch
            {
                HelpIndex index => IndexCard(book, trail, index.Name, index.Pages),
                HelpLink link => First(link.Book),
                HelpGuide guide => Card(book, trail, Heading(trail, guide.Title) + "\n\n" + Body(guide), new List<InteractionCardRow>()),
                _ => First(book)
            };
        }

        public static InteractionReply First(HelpBook book)
        {
            var rows = book.Entries.Select((e, at) => Row(e.Name, e.Hint, book.Tree, e.Path, at)).ToList();

            return Reply(new InteractionCard
            {
                Color = DiscordText.HelpColor,
                Text = $"### {book.Title}\n{book.Intro}",
                Rows = rows,
                Menu = Menu(book, FirstPage, null),
                Buttons = HelpLines.Of(
                    Button(DiscordText.HelpAllGuides, book.Tree, AllGuides, AllGuides),
                    book.OpenedFrom is { } from ? Button(DiscordText.BackLabel, from, AllGuides, BackButton) : null).ToList(),
                Credit = book.CreditsTmdb ? new InteractionCredit(DiscordText.TmdbNotice, DiscordText.TmdbLogoUrl) : null
            });
        }

        private static InteractionReply IndexCard(HelpBook book, IReadOnlyList<HelpPage> trail, string title, IReadOnlyList<HelpPage> pages)
        {
            var rows = pages.Select((p, at) => Row(p.Name, p.Hint, book.Tree, PathOf(trail.Append(p)), at)).ToList();

            return Card(book, trail, Heading(trail, title), rows);
        }

        // Any card but the first: the menu, and Back.
        private static InteractionReply Card(HelpBook book, IReadOnlyList<HelpPage> trail, string text, List<InteractionCardRow> rows)
        {
            var path = trail.Count == 0 ? AllGuides : PathOf(trail);

            return Reply(new InteractionCard
            {
                Color = DiscordText.HelpColor,
                Text = text,
                Rows = rows,
                Menu = Menu(book, path, trail.ElementAtOrDefault(0)),
                Buttons = new List<InteractionButton> { Button(DiscordText.BackLabel, book.Tree, Above(trail), BackButton) }
            });
        }

        private static InteractionReply Reply(InteractionCard card) => new() { Ephemeral = true, Cards = { card } };

        // From the topic down to the page. An index with one page in it opens that page.
        private static List<HelpPage> Trail(HelpBook book, string path)
        {
            var trail = new List<HelpPage>();
            var pages = book.Topics;

            foreach (var key in (path ?? string.Empty).Split(PathSeparator))
            {
                if (pages.FirstOrDefault(p => p.Key == key) is not { } page)
                {
                    break;
                }

                trail.Add(page);
                pages = (page as HelpIndex)?.Pages ?? Array.Empty<HelpPage>();
            }

            while (trail.LastOrDefault() is HelpIndex { Pages.Count: 1 } index)
            {
                trail.Add(index.Pages[0]);
            }

            return trail;
        }

        // Where Back goes: the nearest index above with something to choose, then All guides, then the first page.
        private static string Above(IReadOnlyList<HelpPage> trail)
        {
            if (trail.Count == 0)
            {
                return FirstPage;
            }

            var above = trail.SkipLast(1).ToList();

            while (above.LastOrDefault() is HelpIndex { Pages.Count: 1 })
            {
                above.RemoveAt(above.Count - 1);
            }

            return above.Count == 0 ? AllGuides : PathOf(above);
        }

        private static string PathOf(IEnumerable<HelpPage> trail) => string.Join(PathSeparator, trail.Select(p => p.Key));

        // The title, under where the page sits ("Fix something › Replace a bad copy").
        private static string Heading(IReadOnlyList<HelpPage> trail, string title) =>
            (trail.Count > 1 ? $"-# {string.Join(Between, trail.SkipLast(1).Select(p => p.Name))}\n" : string.Empty) + $"### {title}";

        private static string Body(HelpGuide guide)
        {
            var parts = HelpLines.Of(
                Part("Steps", guide.Steps.Select((s, at) => $"{at + 1}. {s}")),
                Part("What happens next", guide.Next.Select(Bullet)),
                guide.Meanings.Count == 0 ? null : string.Join("\n\n", guide.Meanings.Select(m => $"**{m.Name}**\n{m.Text}")),
                Part("Good to know", guide.GoodToKnow.Select(Bullet)));

            return string.Join("\n\n", parts);
        }

        private static string Part(string name, IEnumerable<string> lines) => lines.Any() ? $"**{name}**\n{string.Join("\n", lines)}" : null;

        private static string Bullet(string line) => $"- {line}";

        private static InteractionCardRow Row(string name, string hint, HelpTree tree, string path, int at) =>
            new($"**{name}**\n{hint}", Button(DiscordText.HelpOpen, tree, path, at.ToString()));

        private static InteractionButton Button(string label, HelpTree tree, string path, string which) =>
            new() { CustomId = $"{RouteOpen}:{HelpTrees.Key(tree)}:{path}:{which}", Label = label, Style = ButtonStyle.Secondary };

        private static InteractionSelectMenu Menu(HelpBook book, string page, HelpPage current) => new()
        {
            CustomId = $"{RouteTopic}:{HelpTrees.Key(book.Tree)}:{page}",
            Placeholder = DiscordText.HelpMoreAbout,
            Options = book.Topics.Select(t => new InteractionSelectOption(t.Name, t.Key, t.Hint, t.Key == current?.Key)).ToList()
        };
    }
}
