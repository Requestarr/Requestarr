using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using NLog;
using NzbDrone.Common.Messaging;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Backends;

namespace Requestarr.Core.Library
{
    // Now and then: every connection's titles read again, so the first letter typed after a quiet day finds a recent list.
    public class LibraryTitlesRefreshCommand : Command
    {
        public override bool SendUpdatesToClient => false;
    }

    // A connection's titles as last read, for the first list after a start.
    public class SavedLibrary : ModelBase
    {
        public int BackendId { get; set; }

        // As JSON: thousands of titles that are only ever read and written whole.
        public string Titles { get; set; }
    }

    public interface ISavedLibraryRepository : IBasicRepository<SavedLibrary>
    {
    }

    public class SavedLibraryRepository : BasicRepository<SavedLibrary>, ISavedLibraryRepository
    {
        public SavedLibraryRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }
    }

    // An app told Requestarr about something it grabbed or brought in, through its webhook.
    public record AppNewsEvent(BackendInstance Instance) : IEvent;

    // A connection's titles were read and differ from what was known.
    public record LibraryChangedEvent : IEvent;

    // Every connection's titles, kept in memory. An app takes seconds to send a real library, Discord waits three for a
    // list and asks at every letter: so the list is answered from here, and the apps are read behind it, all at once.
    public interface ILibraryTitles
    {
        // What each connection is known to have, right away. Titles read more than FreshFor ago are read again for the
        // next letter; an app that's slow or down keeps what it had. A connection never read before is waited for shortly.
        Task<IReadOnlyList<KnownLibrary>> KnownAsync(IReadOnlyCollection<BackendInstance> instances);

        // The same once any reading that's due has ended, for an answer that can wait a little.
        Task<IReadOnlyList<KnownLibrary>> LatestAsync(IReadOnlyCollection<BackendInstance> instances);
    }

    // IsRead: false while the connection has never been read, so its titles aren't known yet.
    public record KnownLibrary(BackendInstance Instance, IReadOnlyList<LibraryTitle> Titles, bool IsRead = true);

    public class LibraryTitles : ILibraryTitles, IExecute<LibraryTitlesRefreshCommand>, IHandleAsync<ApplicationStartedEvent>, IHandle<AppNewsEvent>
    {
        public static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(1);

        private static readonly JsonSerializerSettings Compact = new() { DefaultValueHandling = DefaultValueHandling.Ignore };

        private readonly ConcurrentDictionary<int, Shelf> _shelves = new();
        private readonly IBackendService _backends;
        private readonly ISavedLibraryRepository _saved;
        private readonly IEventAggregator _events;
        private readonly Logger _logger;

        public LibraryTitles(IBackendService backends, ISavedLibraryRepository saved, IEventAggregator events, Logger logger)
        {
            _backends = backends;
            _saved = saved;
            _events = events;
            _logger = logger;
        }

        public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        // Inside Discord's three seconds, with time left to answer.
        public TimeSpan FirstWait { get; set; } = TimeSpan.FromSeconds(1.5);

        public TimeSpan LatestWait { get; set; } = TimeSpan.FromSeconds(10);

        // An app that brings a season in says so for each episode.
        public TimeSpan SoonAfter { get; set; } = TimeSpan.FromSeconds(15);

        public void HandleAsync(ApplicationStartedEvent message) => ReadAllAsync().GetAwaiter().GetResult();

        public void Execute(LibraryTitlesRefreshCommand message) => ReadAllAsync().GetAwaiter().GetResult();

        public Task<IReadOnlyList<KnownLibrary>> KnownAsync(IReadOnlyCollection<BackendInstance> instances) =>
            AnswerAsync(instances, shelf => shelf.Titles == null, FirstWait);

        public Task<IReadOnlyList<KnownLibrary>> LatestAsync(IReadOnlyCollection<BackendInstance> instances) =>
            AnswerAsync(instances, _ => true, LatestWait);

        // Its titles are read again in a moment, once for everything it says until then.
        public void Handle(AppNewsEvent message)
        {
            var instance = message.Instance;
            var shelf = ShelfOf(instance.Id);

            lock (shelf)
            {
                if (shelf.IsReadSoon)
                {
                    return;
                }

                shelf.IsReadSoon = true;
            }

            _ = Task.Run(async () =>
            {
                await Task.Delay(SoonAfter);

                lock (shelf)
                {
                    shelf.IsReadSoon = false;
                    shelf.Tried = default;
                }

                await ReadIfDue(instance, shelf);
            });
        }

        private async Task<IReadOnlyList<KnownLibrary>> AnswerAsync(IReadOnlyCollection<BackendInstance> instances, Func<Shelf, bool> isWaitedFor, TimeSpan atMost)
        {
            var shelves = instances.Select(instance => (Instance: instance, Shelf: ShelfOf(instance.Id))).ToList();
            var readings = shelves.Select(s => (s.Shelf, Reading: ReadIfDue(s.Instance, s.Shelf))).ToList();

            await Task.WhenAny(Task.WhenAll(readings.Where(r => isWaitedFor(r.Shelf)).Select(r => r.Reading)), Task.Delay(atMost));

            return shelves.Select(s => new KnownLibrary(s.Instance, s.Shelf.Titles ?? Array.Empty<LibraryTitle>(), s.Shelf.Titles != null)).ToList();
        }

        private async Task ReadAllAsync()
        {
            var instances = _backends.All();
            var gone = _saved.All().Where(s => instances.All(i => i.Id != s.BackendId)).ToList();
            _saved.DeleteMany(gone);

            await Task.WhenAll(instances.Where(i => i.Enable).Select(i => ReadIfDue(i, ShelfOf(i.Id))));
        }

        private Shelf ShelfOf(int backendId) => _shelves.GetOrAdd(backendId, id => new Shelf(_saved.All().FirstOrDefault(s => s.BackendId == id)));

        // The reading going on, or a new one when the last is too old: never two of one app at a time.
        private Task ReadIfDue(BackendInstance instance, Shelf shelf)
        {
            lock (shelf)
            {
                if (shelf.Reading.IsCompleted && Clock() - shelf.Tried >= FreshFor)
                {
                    shelf.Tried = Clock();
                    shelf.Reading = Task.Run(() => ReadAsync(instance, shelf));
                }

                return shelf.Reading;
            }
        }

        // Never fails: what's known stays until the app answers.
        private async Task ReadAsync(BackendInstance instance, Shelf shelf)
        {
            try
            {
                if (_backends.ApiFor(instance) is not { } api)
                {
                    return;
                }

                // Nobody picks from a poster here, and they'd be most of what's saved.
                shelf.Titles = (await api.GetLibraryAsync(instance.Config)).Select(t => t with { PosterUrl = null }).ToList();
                Save(instance, shelf);
            }
            catch (BackendException ex)
            {
                _logger.Debug(ex, "Reading {0}'s titles failed; its list stays as it was", instance.Name);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Keeping {0}'s titles failed", instance.Name);
            }
        }

        private void Save(BackendInstance instance, Shelf shelf)
        {
            var titles = JsonConvert.SerializeObject(shelf.Titles, Compact);

            if (titles == shelf.Saved.Titles)
            {
                return;
            }

            shelf.Saved.BackendId = instance.Id;
            shelf.Saved.Titles = titles;
            _saved.Upsert(shelf.Saved);
            _events.PublishEvent(new LibraryChangedEvent());
        }

        // One connection's titles (null: never read), its row, and the reading going on or last done.
        private sealed class Shelf
        {
            public Shelf(SavedLibrary saved)
            {
                Saved = saved ?? new SavedLibrary();
                Titles = saved == null ? null : JsonConvert.DeserializeObject<List<LibraryTitle>>(saved.Titles);
            }

            public SavedLibrary Saved { get; }
            public IReadOnlyList<LibraryTitle> Titles { get; set; }
            public DateTime Tried { get; set; }
            public bool IsReadSoon { get; set; }
            public Task Reading { get; set; } = Task.CompletedTask;
        }
    }
}
