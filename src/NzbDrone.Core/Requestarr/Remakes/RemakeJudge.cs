using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Backends;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Users;

namespace Requestarr.Core.Remakes
{
    // A media server shows a title as another one. Which of the two is wrong is asked of the files, and that decides what's
    // done: the server is changed, the admin gets other files or adds the other title, or the admin says.
    public interface IRemakeJudge
    {
        // The problem with what the files say; null when nothing's wrong after all. Found: one with another title shown (Shown).
        // Wanted: someone asked for the app's title, or the
        // other one is in an app too.
        Task<LibraryProblem> JudgeAsync(BackendInstance instance, string server, LibraryProblem found, bool isWanted);

        // The problem with a title both show right, some of whose files are another's (its Strays).
        LibraryProblem OfWrongFiles(BackendInstance instance, string server, KnownTitle title, RemakeAnswer answer, bool isWanted);
    }

    public class RemakeJudge : IRemakeJudge
    {
        private readonly IRemakeCheck _check;

        public RemakeJudge(IRemakeCheck check)
        {
            _check = check;
        }

        public async Task<LibraryProblem> JudgeAsync(BackendInstance instance, string server, LibraryProblem found, bool isWanted)
        {
            if (await _check.CheckAsync(instance, found.Type, found.ItemId, found.Shown, found.Files) is not { IsOneTitle: false } answer)
            {
                return null;
            }

            var text = new LibraryProblemText(server, found.Type);
            var says = text.BothSay(instance.Name, RemakeText.Called(answer, true), RemakeText.Called(answer, false));

            return Decide(found with { Says = says, Sides = RemakeText.Sides(answer) }, answer, new Asked(instance.Name, text, !isWanted));
        }

        public LibraryProblem OfWrongFiles(BackendInstance instance, string server, KnownTitle title, RemakeAnswer answer, bool isWanted)
        {
            var type = title.Title.Type;
            var text = new LibraryProblemText(server, type);
            var isAll = answer.Strays.Count == title.FileCount;
            var found = new LibraryProblem(type, title.Name, text.AnothersFiles(answer.Strays.Count))
            {
                BackendId = title.BackendId,
                ItemId = title.ItemId,
                Folder = title.Folder,
                Files = type == ContentType.Music ? Array.Empty<string>() : answer.Strays.Select(f => MediaServerTitles.InLibrary(title.Folder, f.Path)).Where(f => f != null).ToList(),
                Sides = RemakeText.Sides(answer),
                Answer = isAll ? FilesAnswer.Server : FilesAnswer.Mixed,
                IsCertain = false
            };
            var isWrongShow = type == ContentType.Tv && isAll && answer.Strays.Count >= FilesJudge.Several && !isWanted;

            return FilesAreWrong(found, answer, answer.Strays, new Asked(instance.Name, text, type == ContentType.Music || isWrongShow));
        }

        private static LibraryProblem Decide(LibraryProblem found, RemakeAnswer answer, Asked asked)
        {
            found = found with { Answer = answer.Answer, IsCertain = found.IsCertain && answer.Answer == FilesAnswer.App };

            return answer.Answer switch
            {
                FilesAnswer.App => found with { Why = RemakeText.TheyAre(answer, true) },
                FilesAnswer.Unsure => found with { Why = RemakeText.NotSure(answer.FileCount), Fix = ProblemFix.ChangeAnyway },
                _ => FilesAreWrong(found, answer, answer.Files.Servers, asked with { IsAppsMistake = IsAppsMistake(found, answer, asked) })
            };
        }

        // Nobody wants the app's title, or an album says it: it's the app that has the wrong one.
        private static bool IsAppsMistake(LibraryProblem found, RemakeAnswer answer, Asked asked) =>
            found.Type == ContentType.Music || (answer.Answer == FilesAnswer.Server && found.Files.Count == 0 && asked.IsAppsMistake);

        // Whichever files they are, only /replace gets others: nothing of a file is changed from here.
        private static LibraryProblem FilesAreWrong(LibraryProblem found, RemakeAnswer answer, IReadOnlyList<SeenFile> wrong, Asked asked)
        {
            var other = RemakeText.Called(answer, false);
            var isAll = found.Answer == FilesAnswer.Server;
            var plan = asked.Text.UseReplace(wrong.Count);

            if (asked.IsAppsMistake)
            {
                plan = isAll ? asked.Text.SwapIn(asked.App, other, RemakeText.Called(answer, true)) : asked.Text.MoveAlbums(asked.App, other);
            }

            return found with { Why = isAll ? RemakeText.TheyAre(answer, false) : RemakeText.FromAnother(found.Type, wrong, other), Fix = ProblemFix.None, Plan = plan };
        }

        private sealed record Asked(string App, LibraryProblemText Text, bool IsAppsMistake);
    }
}
