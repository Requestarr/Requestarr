using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Requestarr.Core.Backends;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Remakes;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Discord.Harness
{
    // What's known of titles outside the apps: the name and year alone, unless a scenario says more.
    public class FakeTitleSource : ITitleSource
    {
        public List<TitleFacts> Known { get; } = new();

        public Task<TitleFacts> FactsAsync(BackendInstance instance, ContentType type, MediaServerTitle title) =>
            Task.FromResult(Known.Find(k => k.Ids.Intersect(title.Ids).Any()) ?? new TitleFacts(title.Title, title.Year) { Ids = title.Ids });
    }
}
