using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Requestarr.Core.Test.Framework
{
    // The guides admins read, for tests that check what they say.
    public static class Guides
    {
        public static readonly IReadOnlyList<string> Pages = new[]
        {
            "docs/setup-guide.md", "docs/optional-setup.md", "docs/admin-guide.md", "docs/reference.md", "docs/troubleshooting.md", "docs/beta.md"
        };

        // Line endings as on Linux, whatever the checkout made them.
        public static string Read(string page) => File.ReadAllText(RepoFiles.Path(page.Split('/'))).Replace("\r", string.Empty);

        public static string All() => string.Join("\n", Pages.Select(Read));
    }
}
