using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Backends;
using Requestarr.Core.Lookalikes;
using Requestarr.Core.Remakes;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // Titles with files that are another title's, though the app and the media server agree about them. Nothing here changes a
    // file: /replace gets the right one.
    public interface IWrongFiles
    {
        // Among these, the ones that have some.
        Task<IReadOnlyList<LibraryProblem>> FindAsync(MediaServerDefinition server, IReadOnlyList<KnownTitle> titles);

        // A title found with some: all its files are asked at every check from now on, until they're its own.
        void Remember(MediaServerFix found);
    }

    public class WrongFiles : IWrongFiles
    {
        // How much there was of a title when its files were last its own: they're only read again once that changes.
        private readonly ConcurrentDictionary<(int BackendId, int ItemId), (int Files, long Size)> _right = new();
        private readonly ILookBackRepository _waiting;
        private readonly IBackendService _backends;
        private readonly IRequestRepository _requests;
        private readonly INamesakeCheck _namesakes;
        private readonly IRemakeJudge _judge;

        public WrongFiles(ILookBackRepository waiting, IBackendService backends, IRequestRepository requests, INamesakeCheck namesakes, IRemakeJudge judge)
        {
            _waiting = waiting;
            _backends = backends;
            _requests = requests;
            _namesakes = namesakes;
            _judge = judge;
        }

        public void Remember(MediaServerFix found)
        {
            var target = LookBack.TargetOf(found.BackendId, found.ItemId);

            if (_waiting.All().All(w => w.Target != target))
            {
                _waiting.Insert(new LookBack { Target = target, Detail = found.Label });
            }
        }

        public async Task<IReadOnlyList<LibraryProblem>> FindAsync(MediaServerDefinition server, IReadOnlyList<KnownTitle> titles)
        {
            var waiting = _waiting.All().ToList();
            var found = new List<LibraryProblem>();
            var settled = new HashSet<LookBack>();
            var unsettled = new HashSet<LookBack>();

            foreach (var title in titles.Where(t => t.FileCount > 0))
            {
                var key = (title.BackendId, title.ItemId);
                var its = waiting.Where(w => w.IsOf(title)).ToList();

                if (its.Count == 0 && _right.TryGetValue(key, out var known) && known == (title.FileCount, title.Size))
                {
                    continue;
                }

                var answer = await LookAtAsync(title, its.Count > 0);
                (answer is { Wrong: null, IsUnread: false } ? settled : unsettled).UnionWith(its);

                if (answer.Wrong is { } wrong)
                {
                    var isWanted = _requests.IsRequested(title.BackendId, title.ItemId) || titles.Any(t => t.Title.Ids.Intersect(wrong.Server.Ids).Any());
                    found.Add(_judge.OfWrongFiles(_backends.Find(title.BackendId), server.Kind, title, wrong, isWanted));
                }
                else if (!answer.IsUnread)
                {
                    _right[key] = (title.FileCount, title.Size);
                }
            }

            _waiting.DeleteMany(settled.Except(unsettled).ToList());

            return found;
        }

        // Every file of one that's waited for; of any other, only those that came in under a name that isn't quite its own.
        private async Task<NamesakeAnswer> LookAtAsync(KnownTitle title, bool isWaitedFor)
        {
            if (isWaitedFor)
            {
                return await AskAsync(title, Array.Empty<string>());
            }

            // Lidarr goes by the tracks themselves, not by what a file is called.
            if (title.Title.Type == ContentType.Music)
            {
                return new NamesakeAnswer();
            }

            if (title.Files() is not { } files)
            {
                return new NamesakeAnswer { IsUnread = true };
            }

            var asked = files.Where(f => f.CameAs != null && MayBeAnothers(title, f.CameAs)).Select(f => f.Path).ToArray();

            return asked.Length == 0 ? new NamesakeAnswer() : await AskAsync(title, asked);
        }

        // One of its other names can be another title's own: Sonarr can know "Harry Potter at Home" as "Harry Potter" too.
        private static bool MayBeAnothers(KnownTitle title, string release) =>
            TitleNames.MayBeAnothers(release, title.Title.Title, title.Title.Year, title.Names) ||
            TitleNames.MayBeAnothers(release, title.Title.Title, title.Title.Year, new[] { title.Title.Title });

        private Task<NamesakeAnswer> AskAsync(KnownTitle title, IReadOnlyCollection<string> paths) =>
            _namesakes.AskAsync(_backends.Find(title.BackendId), title.Title, title.ItemId, paths);
    }
}
