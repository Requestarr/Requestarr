using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Discord.Interactions;
using Requestarr.Core.MediaServers;

namespace Requestarr.Core.Discord.Handlers
{
    // "Show them" on the media server check's message in the admin channel: the private list of what's wrong, a page at a
    // time, with Fix on each it can help. What needs an answer first asks it in the list's place. After a press the list
    // shows how it went.
    public class MediaServerProblemHandler : IInteractionHandler
    {
        private const int PerPage = 5;
        private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(3);

        private readonly ICallerResolver _callers;
        private readonly IMediaServerProblems _problems;
        private readonly IMediaServerFixes _fixes;

        public MediaServerProblemHandler(ICallerResolver callers, IMediaServerProblems problems, IMediaServerFixes fixes)
        {
            _callers = callers;
            _problems = problems;
            _fixes = fixes;
        }

        public Func<TimeSpan, Task> Pause { get; set; } = Task.Delay;

        public IEnumerable<(InteractionKind Kind, string Route)> Routes => new[]
        {
            (InteractionKind.Button, MediaServerProblemRoutes.Show),
            (InteractionKind.Button, MediaServerProblemRoutes.Page),
            (InteractionKind.Button, MediaServerProblemRoutes.Fix),
            (InteractionKind.Button, MediaServerProblemRoutes.FixAll),
            (InteractionKind.Button, MediaServerProblemRoutes.Ask),
            (InteractionKind.Button, MediaServerProblemRoutes.AskAll)
        };

        public async Task HandleAsync(DiscordInteraction interaction, IInteractionResponder responder)
        {
            var caller = _callers.Resolve(interaction);

            if (caller.AdminDenial != null)
            {
                await responder.Ephemeral(caller.AdminDenial);
                return;
            }

            var page = NumberAt(interaction, 0);

            switch (interaction.Route)
            {
                case MediaServerProblemRoutes.Show:
                    await responder.RespondAsync(List(0));
                    return;

                case MediaServerProblemRoutes.Page:
                    await responder.UpdateMessageAsync(List(page));
                    return;

                case MediaServerProblemRoutes.Ask:
                    await responder.UpdateMessageAsync(Question(page, _problems.Find(NumberAt(interaction, 1))));
                    return;

                case MediaServerProblemRoutes.AskAll:
                    await responder.UpdateMessageAsync(_problems.FixAllQuestion() is { } question
                        ? Confirm(question, $"{MediaServerProblemRoutes.FixAll}:{page}", MediaServerProblemText.FixAllLabel, page)
                        : List(page));
                    return;

                case MediaServerProblemRoutes.Fix:
                    var problemId = NumberAt(interaction, 1);
                    _problems.Fix(problemId, HandlerSupport.ActorFor(interaction, caller));
                    await ShowOutcomeAsync(responder, page, p => p.Id == problemId);
                    return;

                case MediaServerProblemRoutes.FixAll:
                    _problems.FixAll(HandlerSupport.ActorFor(interaction, caller));
                    await ShowOutcomeAsync(responder, page, _ => true);
                    return;
            }
        }

        private static int NumberAt(DiscordInteraction interaction, int index) => int.TryParse(interaction.CustomIdArgs.ElementAtOrDefault(index), out var number) ? number : 0;

        // Until it's done or the server turns out slow. Whatever is still going on then shows as such.
        private async Task ShowOutcomeAsync(IInteractionResponder responder, int page, Func<MediaServerProblem, bool> isAsked)
        {
            await responder.UpdateMessageAsync(List(page));

            for (var waited = TimeSpan.Zero; waited < MediaServerFixes.SlowAfter && _problems.All().Any(p => isAsked(p) && p.IsWaiting); waited += LookEvery)
            {
                await Pause(LookEvery);
            }

            await responder.EditAsync(List(page));
        }

        private InteractionReply List(int page)
        {
            var problems = _problems.All();

            if (problems.Count == 0)
            {
                return new InteractionReply { Cards = new List<InteractionCard> { new() { Text = MediaServerProblemText.NothingWrong(_fixes.ServerName), Color = Requests.RequestCards.SentColor } }, Ephemeral = true };
            }

            var shown = Math.Clamp(page, 0, (problems.Count - 1) / PerPage);
            var cards = problems.Skip(shown * PerPage).Take(PerPage).Select(p => CardFor(p, shown)).ToList();

            if (problems.Count > 1)
            {
                cards.Add(Footer(shown, problems));
            }

            return new InteractionReply { Cards = cards, Ephemeral = true };
        }

        // The list again when it's gone meanwhile, or somebody else pressed first.
        private InteractionReply Question(int page, MediaServerProblem problem) =>
            problem is { State: MediaServerProblemState.Open } && MediaServerProblemText.QuestionOf(problem) is { } question
                ? Confirm($"**{problem.Title}**\n{question}", $"{MediaServerProblemRoutes.Fix}:{page}:{problem.Id}", MediaServerProblemText.ButtonOf(problem, _fixes.ServerName), page)
                : List(page);

        private static InteractionReply Confirm(string question, string customId, string label, int page) => new()
        {
            Cards = new List<InteractionCard>
            {
                new()
                {
                    Text = question,
                    Color = Requests.RequestCards.PendingColor,
                    Buttons = new List<InteractionButton>
                    {
                        new() { CustomId = customId, Label = label, Style = ButtonStyle.Danger },
                        new() { CustomId = $"{MediaServerProblemRoutes.Page}:{page}", Label = DiscordText.BackLabel }
                    }
                }
            },
            Ephemeral = true
        };

        private InteractionCard CardFor(MediaServerProblem problem, int page)
        {
            var card = new InteractionCard { Text = MediaServerProblemText.Line(problem), Color = Requests.RequestCards.PendingColor };

            if (MediaServerProblemText.ButtonOf(problem, _fixes.ServerName) is { } label)
            {
                var route = MediaServerProblemText.QuestionOf(problem) == null ? MediaServerProblemRoutes.Fix : MediaServerProblemRoutes.Ask;
                card.Buttons.Add(new InteractionButton
                {
                    CustomId = $"{route}:{page}:{problem.Id}",
                    Label = problem.IsWaiting ? MediaServerProblemText.FixingNow : label,
                    Style = ButtonStyle.Primary,
                    Disabled = problem.IsWaiting
                });
            }

            return card;
        }

        private static InteractionCard Footer(int page, IReadOnlyList<MediaServerProblem> problems)
        {
            var last = Math.Min((page + 1) * PerPage, problems.Count);
            var card = new InteractionCard { Text = MediaServerProblemText.Range((page * PerPage) + 1, last, problems.Count) };
            card.Buttons.Add(new InteractionButton { CustomId = $"{MediaServerProblemRoutes.AskAll}:{page}", Label = MediaServerProblemText.FixAllLabel, Disabled = MediaServerProblemText.FixAllQuestion(problems) == null });

            if (page > 0)
            {
                card.Buttons.Add(new InteractionButton { CustomId = $"{MediaServerProblemRoutes.Page}:{page - 1}", Label = DiscordText.BackLabel });
            }

            if (last < problems.Count)
            {
                card.Buttons.Add(new InteractionButton { CustomId = $"{MediaServerProblemRoutes.Page}:{page + 1}", Label = MediaServerProblemText.NextLabel });
            }

            return card;
        }
    }
}
