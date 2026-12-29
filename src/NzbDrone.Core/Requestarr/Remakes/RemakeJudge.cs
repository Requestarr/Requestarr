using System;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Backends;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Users;

namespace Requestarr.Core.Remakes
{
    // IsUnread: too little could be read of either title now to say anything.
    public record LookBackAnswer(LibraryProblem Problem, bool IsUnread);

    // A media server shows a title as another one. Which of the two is wrong is asked of the files, and that decides what's
    // done: the server is changed, the files are replaced, the admin adds the other title, or the admin says.
    public interface IRemakeJudge
    {
        // The problem with what the files say; null when nothing's wrong after all. Found: one with another title shown (Shown).
        // Requested: someone asked for the app's title.
        Task<LibraryProblem> JudgeAsync(BackendInstance instance, string server, LibraryProblem found, bool isRequested);

        // A title the server was changed to earlier, next to one of nearly the same name: the problem when the files are the
        // other's, none when they aren't.
        Task<LookBackAnswer> LookBackAsync(BackendInstance instance, string server, KnownTitle title, MediaServerTitle other, bool isRequested);
    }

    public class RemakeJudge : IRemakeJudge
    {
        private readonly IRemakeCheck _check;

        public RemakeJudge(IRemakeCheck check)
        {
            _check = check;
        }

        public async Task<LibraryProblem> JudgeAsync(BackendInstance instance, string server, LibraryProblem found, bool isRequested)
        {
            if (await _check.CheckAsync(instance, found.Type, found.ItemId, found.Shown, found.Files) is not { IsOneTitle: false } answer)
            {
                return null;
            }

            var text = new LibraryProblemText(server, found.Type);
            var says = text.BothSay(instance.Name, RemakeText.Called(answer, true), RemakeText.Called(answer, false));

            return Decide(found with { Says = says, Sides = RemakeText.Sides(answer) }, answer, new Asked(instance.Name, text, isRequested));
        }

        public async Task<LookBackAnswer> LookBackAsync(BackendInstance instance, string server, KnownTitle title, MediaServerTitle other, bool isRequested)
        {
            var answer = await _check.CheckAsync(instance, title.Title.Type, title.ItemId, other, Array.Empty<string>());

            if (answer is not { IsOneTitle: false, Answer: FilesAnswer.Server or FilesAnswer.Mixed })
            {
                return new LookBackAnswer(null, answer != null && (answer.App.IsUnread || answer.Server.IsUnread));
            }

            var text = new LibraryProblemText(server, title.Title.Type);
            var found = new LibraryProblem(title.Title.Type, title.Name, text.WronglyChanged)
            {
                BackendId = title.BackendId,
                ItemId = title.ItemId,
                Folder = title.Folder,
                Shown = other,
                Sides = RemakeText.Sides(answer)
            };

            return new LookBackAnswer(Decide(found, answer, new Asked(instance.Name, text, isRequested)), false);
        }

        private static LibraryProblem Decide(LibraryProblem found, RemakeAnswer answer, Asked asked)
        {
            found = found with { Answer = answer.Answer, IsCertain = found.IsCertain && answer.Answer == FilesAnswer.App };

            return answer.Answer switch
            {
                FilesAnswer.App => found with { Why = RemakeText.TheyAre(answer, true) },
                FilesAnswer.Unsure => found with { Why = RemakeText.NotSure(answer.FileCount), Fix = ProblemFix.ChangeAnyway },
                _ => FilesAreWrong(found, answer, asked)
            };
        }

        private static LibraryProblem FilesAreWrong(LibraryProblem found, RemakeAnswer answer, Asked asked)
        {
            var other = RemakeText.Called(answer, false);
            var isAll = answer.Answer == FilesAnswer.Server;
            found = found with { Why = isAll ? RemakeText.TheyAre(answer, false) : RemakeText.FromAnother(found.Type, answer.Files.Servers.Count, other) };

            // Nobody asked for the app's title, or an album says it: it's the app that has the wrong one.
            var isAppsMistake = found.Type == ContentType.Music || (isAll && found.Files.Count == 0 && !asked.IsRequested);

            if (isAppsMistake)
            {
                var plan = isAll ? asked.Text.SwapIn(asked.App, other, RemakeText.Called(answer, true)) : asked.Text.MoveAlbums(asked.App, other);

                return found with { Fix = ProblemFix.None, Plan = plan };
            }

            return found with
            {
                Fix = ProblemFix.Replace,
                Plan = asked.Text.SearchAgain(answer.Files.Servers.Count, answer.App.Name),
                Wrong = answer.Files.Servers.Select(f => f.Id).ToList()
            };
        }

        private sealed record Asked(string App, LibraryProblemText Text, bool IsRequested);
    }
}
