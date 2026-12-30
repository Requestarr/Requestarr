using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.Library;
using Requestarr.Core.Lookalikes;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Users;

namespace Requestarr.Core.Remakes
{
    // Whether a title's files are its own, next to the titles it can be mistaken for. Wrong: what was found of the one that some
    // of them (Strays) plainly are; null when none are another's.
    public record NamesakeAnswer(RemakeAnswer Wrong = null)
    {
        // They could be another's as well: nothing tells.
        public bool IsUnsure { get; init; }

        // Too little could be read now to say.
        public bool IsUnread { get; init; }
    }

    // The files as the witness when the app and the media server agree about a title, and it plays another one all the same.
    public interface INamesakeCheck
    {
        // Paths: as for IRemakeCheck. Never fails: an app that can't be asked leaves it unsure.
        Task<NamesakeAnswer> AskAsync(BackendInstance instance, MediaServerTitle title, int itemId, IReadOnlyCollection<string> paths);
    }

    public class NamesakeCheck : INamesakeCheck
    {
        // Each is a title to be read; the likeliest come first.
        private const int AtMost = 6;

        private readonly IBackendService _backends;
        private readonly ILibraryTitles _library;
        private readonly IRemakeCheck _check;
        private readonly Logger _logger;

        public NamesakeCheck(IBackendService backends, ILibraryTitles library, IRemakeCheck check, Logger logger)
        {
            _backends = backends;
            _library = library;
            _check = check;
            _logger = logger;
        }

        public async Task<NamesakeAnswer> AskAsync(BackendInstance instance, MediaServerTitle title, int itemId, IReadOnlyCollection<string> paths)
        {
            try
            {
                var answers = new List<RemakeAnswer>();

                foreach (var other in await NamesakesAsync(instance, title, itemId))
                {
                    if (await _check.CheckAsync(instance, title.Type, itemId, other, paths) is not { IsOneTitle: false } answer)
                    {
                        continue;
                    }

                    if (answer.Strays.Count > 0)
                    {
                        return new NamesakeAnswer(answer);
                    }

                    answers.Add(answer);
                }

                return new NamesakeAnswer
                {
                    IsUnsure = answers.Exists(a => a.Answer != FilesAnswer.App),
                    IsUnread = answers.Exists(a => a.App.IsUnread || a.Server.IsUnread)
                };
            }
            catch (BackendException ex)
            {
                _logger.Debug(ex, "What the files of '{0}' could be can't be read now", title.Title);
                return new NamesakeAnswer { IsUnsure = true, IsUnread = true };
            }
        }

        // The ones its files are named as first, then the ones that are downloaded too.
        private async Task<IReadOnlyList<MediaServerTitle>> NamesakesAsync(BackendInstance instance, MediaServerTitle title, int itemId)
        {
            var api = _backends.ApiFor(instance);
            var releases = (await api.GetFilesAsync(instance.Config, itemId)).Select(f => f.CameAs).Where(n => n != null).ToList();
            var named = releases.Where(r => TitleNames.MayBeAnothers(r, title.Title, title.Year, new[] { title.Title })).Select(TitleNames.NameIn).Distinct(StringComparer.Ordinal).Take(1);
            var found = new List<MediaServerTitle>();

            foreach (var term in named.Append(TitleNames.WithoutYear(title.Title)))
            {
                found.AddRange((await api.LookupAsync(instance.Config, term)).Select(n => MediaServerTitles.Of(title.Type, n)));
            }

            var here = await _library.KnownAsync(_backends.All().Where(b => b.Enable && DiscordText.TypeOf(b) == title.Type).ToList());

            return here.SelectMany(l => l.Titles).Select(t => MediaServerTitles.Of(title.Type, t)).Concat(found).Where(n => IsNamesake(title, n))
                .DistinctBy(n => n.Ids.DefaultIfEmpty(n.Title).First())
                .OrderByDescending(n => releases.Exists(r => TitleNames.IsNamed(r, new[] { n.Title }, out var year) && (year == null || year == n.Year)))
                .Take(AtMost).ToList();
        }

        // "The Office" and "The Office (US)", and "Harry Potter" and "Harry Potter at Home". Music is told apart by its albums,
        // so an artist whose name only goes on after another's is nobody's namesake.
        private static bool IsNamesake(MediaServerTitle title, MediaServerTitle other) =>
            !title.Ids.Intersect(other.Ids).Any() && (TitleNames.Key(title.Title) == TitleNames.Key(other.Title) || GoesOnAfter(title, other) || GoesOnAfter(other, title));

        private static bool GoesOnAfter(MediaServerTitle title, MediaServerTitle other) =>
            title.Type == ContentType.Music ? TitleNames.IsShortenedTo(title.Title, other.Title) : TitleNames.BeginsWith(title.Title, other.Title);
    }
}
