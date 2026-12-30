using System;
using System.Collections.Generic;
using Requestarr.Core.Discord.Help;

namespace Requestarr.Core.MediaServers
{
    // The connected media server, as members' help needs it. Own: what's said of its own menus and accounts.
    public record MediaServerHelp(string Name, bool OffersDownloads, MediaServerOwnHelp Own);

    // What only one media server can say: guides through its apps, a line on making an account, and one on what downloads
    // need. Nothing for a server that says nothing.
    public record MediaServerOwnHelp(IReadOnlyList<HelpGuide> Guides, string Account = null, string Downloads = null)
    {
        public static readonly MediaServerOwnHelp None = new(Array.Empty<HelpGuide>());
    }
}
