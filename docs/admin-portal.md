# The admin portal's checklist

The web app is the admin's full view of Requestarr: everything an admin can see or do in Discord's admin channels, plus views Discord can't give (lists across every member, filters, full histories). This is the list of everything an admin has in Discord, each mapped to where the portal has it and the task that built it:

- **5a:** the requests, members and queue pages: reading.
- **5b:** settings in the web app, with beta and production running without a provisioning file.
- **5c:** the actions on these pages, plus access requests, outages, the audit log and the header search.

Every entry is covered. Discord stays the place members act; the portal never replaces a Discord message. It shows the same things and does the same actions through the same services, with the same rules, so Discord's messages change exactly as if the button had been pressed there. Discord names an admin acting in the web app as "name (web app)".

## The admin channel

| In Discord | What it is | In the portal | Task |
|---|---|---|---|
| The admin panel's **Pending queue** (with its count) | Everything waiting on an admin, oldest first | Queue: each item opens the page that acts on it | 5a, 5c |
| `/admin requests` (**Skip**, **Start over**) | The same walk, one private card at a time | Queue, with every item at once | 5a, 5c |
| Approval card (**Approve**, **Deny**, **Already available**) | A request that needs approval | The request's page: Approve, Deny (with a reason), Already available | 5c |
| Access request card (**Approve…**, **Deny**) | Someone in the welcome channel asking to join | Access requests: Approve (choosing each type's access), Deny (with a reason) | 5c |
| Paused access requests notice (**Unblock**) | Someone who clicked too often; they aren't a member yet | Access requests, Paused: Unblock | 5c |
| Media server link request (**Approve Plex link**, **Deny Plex link**) | A member asking to link their media server account | Queue: Approve and Deny on the item; the member's page shows the account once linked | 5c |
| Language switch card (**Approve**, **Deny**) | A member asking to switch an anime show to Dub or Sub | Queue: Approve and Deny on the item; the request's page: Approve language switch, Deny language switch | 5c |
| Download in trouble (**Search again**, **Try adding again**, **Cancel request**) | A sent request that failed, stalled or couldn't be added | The request's page: Search again, Try adding again, Cancel request | 5c |
| Instance down (**Check now**; the alert's **Announce to users**) | A Sonarr or Radarr that can't be reached | System, Outages, Can't be reached now: Check now, Announce to users | 5c |
| Removal waiting on the admin (**Force removal**, **Drop removal**) | A requester's No, a vote kept by Keep it, a failed deletion, a removal waiting on its requester | The request's page: Force removal, Drop removal; a title nobody requested: on its Queue item | 5c |
| The admin panel's **Members** (member picker) and `/admin user` | One member's card | The member's page | 5a |
| Member card: **Add member** | Onboard someone new | Members: Onboard, a list of everyone in the Discord server who isn't onboarded (bots left out), to pick one or many and onboard together | 5c |
| Member card: access per content type (off, needs approval, auto-approve) | What they can request | The member's page: Change access | 5c |
| Member card: **More** menu (limits) | Requests per rolling window | The member's page: Change access | 5c |
| Member card: **Suspend**, **Unsuspend**, **Remove** | Their status | The member's page: Suspend or Unsuspend, Remove member | 5c |
| Member card: **Link Plex…**, or **Plex…** once linked | Link their media server account, change it or unlink it | The member's page: Link Plex, or Plex once linked; the media server's users page: Change, Unlink | 5c |
| The admin panel's **Users** | Every member, with their card | Members | 5a |
| Member card: **Their requests** | What one member asked for | The member's page, Requests | 5a |
| The admin panel's **Remove a title** (**Start removal**, **Start the vote**, **Force: delete now**) | Start a removal of any title in any library | The title's own page, opened from the header search (In your library, not requested): Start removal, Force removal; a requested title's row and page have them too | 5c |
| Version card in `#requestarr-admin-updates` (**Read changes**) | What changed in this version | System, Updates | 5c |
| The admin panel's **Help** and `/admin help` | How Requestarr works | Each page's own wording; the setup guide | stays in Discord |
| Account events (member added, access changed, suspended, Plex linked) | A post per change | The member's page, History; Activity, History | 5a, 5c |

## Request cards

| In Discord | What it is | In the portal | Task |
|---|---|---|---|
| A request's card (from `/admin requests` or a member's card; posted by itself when it gets stuck or fails): who asked, which instance, the state, the seasons | Every request's current state | Requests (a row per request) and the request's page | 5a |
| Its buttons (**Approve**, **Deny**, **Already available**, **Cancel**, **Add seasons**, **Switch to Dub** or **Switch to Sub**, **Delete**) | The actions valid for the request's state | The request's page, and its row in every Requests view (a menu and a trash button): the same actions, for the same states (Delete is Start removal). A show's Dub or Sub is in its page's **Edit** window, beside its series fix, like Sonarr's Edit Series | 5c |
| Download progress (grabbed, downloading, stalled, imported, available, failed) | Where the download is | Requests (status) and the request's page, Timeline | 5a |
| Removal cards in `#requestarr-admin` (asked, voting, kept, forced, deleted) | A removal's state | The request's page, Removal (with who pressed Keep it) and Timeline | 5a, 5c |

## Everywhere else an admin looks

| In Discord | What it is | In the portal | Task |
|---|---|---|---|
| Each member's private channel: their request messages and panel | What they asked for and its state | The member's page, Requests | 5a |
| A follower's own request message | A member who asked for a title someone already requested | Requests (Followers) and the request's page | 5a |
| Removal votes (**Keep it**) in each member's channel | Who wants to keep a title | The request's page, Removal: Keep it | 5c |
| The **Library repair** message in `#requestarr-admin` (**Show them**, then **Fix** or **Fix all**) | What the media server shows wrong, once a day | Requests, Library repair (shown while a media server is connected): Check now, Fix all, and Fix and Ignore on each row; a row opens its details | Library repair |
| `#requestarr-admin-feed`: a card for each `/repair`, `/replace` and `/upgrade`, and a message for each media server invite sent | Who asked, why, and how it ended; who was invited | Activity, History: who, which title (a link to its page), why and the result; a repair left for an admin is a row on Library repair, with who asked | Repair and admin feed |
| The announcements channel: outage notices, recovery, upgrade cards | What members were told | System, Outages (each outage, and who announced it); System, Updates | 5c |
| The QA checklist and bug reports (QA and dev servers) | Testing a build | Not in the portal: testing stays in Discord | none |
| Provisioning settings (cooldowns, vote and answer windows, spam thresholds, instances, connections) | How Requestarr behaves | Settings: Connections, Requests; Activity, History: the Settings changes filter | 5b |
| Requestrr's old request channels (on a server moving from Requestrr) | Who asked for what before Requestarr | Settings, Import from Requestrr: a preview, then the import, recorded in the audit log ([Import from Requestrr](optional-setup.md#import-from-requestrr)) | Requestrr import |
| The audit log (every action, who and when) | Requestarr's own record, kept for 1 year by default (Settings, Requests: Keep the audit log for) | Each page's Timeline or History; Activity, History, searchable by member, title, action and day | 5a, 5c |

Finding a request or a member quickly: the search in the header (press `/`) finds requests by title and members by name, Discord username, Discord ID or a name they had before, and titles in a connected app's library that nobody requested here. Each result opens its page. The search asks again whenever it's opened, and when requests, members or a library change while it's open. It never looks up or requests a new title.

A library title nobody requested has a page like a request's: which connection it's **In**, what's **Downloaded** (quality and size, and a show's seasons and episodes or an artist's albums and tracks), how it is on the media server while one is connected (right, missing, or shown as another title), and **Requested by: Nobody in Requestarr**. The toolbar has **Fix in Plex** (once something is downloaded), **Start removal**, **Force removal** and **Open in** its app. Once someone requests the title, the page's address goes to the request. All of them are listed under **Requests**, then **Not requested**: title, type, which connection it's in, how much is downloaded and when it was added, a page at a time, sorted by any column and filtered by type like Sonarr's Wanted. A title leaves the list once it's requested or imported. Titles without a request on the Library repair page and in Activity link to their page too.

## Long lists

Lists that grow with use show a page at a time with Sonarr's pager (first, previous, page X of Y, next, last) and a choice of 25, 50, 100 or 250 a page, remembered in the browser: a member's requests, follows, removals and history (each section on its own, its heading saying how many: "Their requests (101)"), a request's timeline and followers, History, past outages and the access requests waiting or paused. Those are read from Requestarr a page at a time, sorted there.

The Requests views and the Members list page the same way, but read the whole list once, as Sonarr's own index does, so the filters, sorting, the count ("Showing 101 of 464 requests") and picking cover every page: the header's box picks the page, and **Select all N matching** picks every match across the pages.

A member's own requests have no Requester column (every row would name them). Requests imported without a year (older Requestrr replies without a card) show the year their title first came out, from its release dates.

## Adding members

**Onboard** on the Members page lists everyone in the Discord server who isn't onboarded yet, without bots: their picture, name and @handle, when they joined the server, their roles there, and "Imported: 101 requests" for anyone with imported history (listed first). The box at the top narrows the list as you type; any column sorts it, and the toolbar's Options and Filter choose its columns and who's listed. Pick one or many (a box on every row, one in the header for everyone shown), then **Onboard** in the toolbar: a window sets what they get, once for everyone: each type's access (off, needs approval, auto-approve) and limit, starting from its media manager's **Default access for new members** (set in its edit window under Settings, Connections). When any of them has imported requests, **Post in their channel** (starting from the server's **Post when onboarding** setting, off at first) posts those in their new channel. **Onboard** in the window starts it.

Each person then gets the member card's onboarding, as `/admin user` gives it: their private channel, which names them directly, with their panel, and the welcome. People are onboarded one after another, a couple of seconds apart, to stay within Discord's limits on creating channels, and the window shows each one as it goes. One failure doesn't stop the rest: the end says who was added and who failed and why, with **Retry** for those who failed. Someone imported who's in the server, or removed, has **Onboard** on their page and in the Members list, which opens the same window for them. Near Discord's limit of 500 channels (every member has one), a warning above the Onboard list shows the server's channels in use, such as "Channels: 483 / 500".

Pressing anywhere on a row opens its page, as in Sonarr's Events log: Members, Requests (Table view), a member's requests, a request's followers, the Queue, and the two member lists on the Plex users page. Links, buttons and boxes in the row keep their own press, and in select mode the press ticks the row instead.

The Members list has the same picking as Requests: a box on every row, the bar with **Suspend**, **Unsuspend** and **Change access** for everyone picked (only those everyone picked can have), and each row's own actions beside its status: Onboard, Change access, Suspend or Unsuspend, and Remove, through the same services as the member card.

### The media server's users

While a media server is connected, **Members** in the sidebar opens into two pages, as Sonarr's Settings does: **Members**, the list above, and one named after the server (**Plex users**). One line at the top says what it's for: these people can already use the server, and once matched to a Discord member Requestarr manages their libraries. Below it are three lists; every member is in one of them.

**To match** is the account that owns the server and everyone it's already shared with, as long as they aren't a member's account yet, laid out like Sonarr's Library Import: a box, the account (name and email) and a member picker, with a tag saying how sure the suggestion is: **Same name**, **Close name, check it** or **No match**. Requestarr suggests a member by comparing the account's name and the part of its email before the @ with each member's name and Discord name, ignoring case, accents and punctuation, and gives each member to one account at most. Any member who's active or suspended and has no account on that server can be picked, an admin included. Only **Same name** rows start ticked: a close name is a guess, so the admin ticks it. An account Plex gives no name or email for says what's known of it ("Invite not accepted yet", its name in a Plex Home, or "No name from Plex"), and can't be linked. Picking a member ticks the row, and picking one already on another row clears it there. The toolbar's button counts what's ticked (**Link 2 accounts**), links them one after another and says how many were linked, that no invites were sent, and why any weren't; **Refresh from Plex** reads the server's list again. Linking keeps the share the account already has, every library on it and its download setting; Requestarr adds the libraries the member's access gives that it lacks, and later removes only those.

**The server's owner** is always on the page, tagged **Owns this server**: first in the list to match, or in Linked with their member. Requestarr assumes nothing about who that is, so their row never starts ticked. If Plex doesn't say who owns the server, the page says so. Linking the owner changes nothing in Plex, then or later: they are never invited or shared with, and changing the member's access, suspending, removing or unlinking them leaves the account alone. Which account that is comes from Plex's account service when the account signed in owns the server, otherwise from the server itself. The owner is remembered by their account number, so a new name in Plex doesn't lead to an invite.

**Downloads** is a column in both lists of accounts, with a switch for everyone the server is shared with, an invite still waiting included; the owner's row says **Owner**. It shows what Plex says each time the page is read, a change made in Plex included, and a press changes Plex at once. If Plex refuses, the switch goes back and the page says why. **Turn off for everyone** in the toolbar asks first, saying how many people it's for, then says how many were changed and names any that weren't. Someone suspended gets their access back later with downloads as they were, or off if they were turned off for everyone meanwhile. Plex keeps one setting for each person, for every server the owner shares with them, and most people also need their own Plex Pass to download, which the page says. **Allow downloads** in the media server's window (off unless turned on) is only for people newly given access: linking, unlinking, an update or a change to someone's libraries never changes the setting they have. The audit log has every change: who made it, for whom, and on or off. A media server without such a setting has no column.

**Discord members with no Plex account** is every member who isn't linked or picked for an account above, each with **Link Plex**, which opens the window their own page has. With nobody left, the list isn't shown.

**Linked** is everyone linked, each with **Change** and **Unlink**. Change gives the account to another member who has none: its share stays, nobody is invited again, and its libraries follow the new member's access. Unlink asks first, saying what happens to their libraries. Someone who had libraries before linking keeps exactly those and is back in the list to match; someone Requestarr invited loses their share.

The member's page has the same as a window: **Link Plex** in the toolbar, or **Plex** once linked, with the accounts to pick from, **Invite someone new…** for one the server isn't shared with yet, and **Unlink**. The account linked shows at the top of their page, first in its details, with its **Downloads** switch, and in the Members list's **Plex account** column. If the server can't be reached, unlinking still works: the libraries are put right when it answers. Every change and unlink is in the audit log. With no media server connected, the users page isn't in the sidebar and its address says so.

Every other way of linking (the member's own **Link Plex** once approved, the member card) also finds an account the server already shares and keeps its share instead of inviting it again. An account linked to one member can't be linked to another: change or unlink it first.

## Acting on requests where they're listed

As in Sonarr and Radarr, every row in the Requests page's Overview, Posters and Table views has its actions beside its title and status: the most likely one as its own button (**Approve** while it waits, **Start removal** once it's there or for history), and a menu with exactly what the request's own page offers for its state (the same rules, so they never disagree). While a media server is connected, a downloaded request's own page also has **Fix in Plex** (named after the server): it has the server scan, match and refresh the title, turns while that goes on, and gives the same answers as `/replace` in Discord. A list has no links to Sonarr or Radarr: **Open in Sonarr** (named from the request's media manager) is in the toolbar of the request's own page, where it's disabled with the reason when there's nothing to open (not added yet, removed, no address a browser can open). Links there has only the outside sites.

The **Filter** menu has the states a request moves through: waiting for approval, denied, approved, not available yet (approved and not all there, or it couldn't be added), downloading, stuck (stalled or failed, what its card calls stuck), available, removed and not in library; then movies and TV. Custom filters can use them too (**State**). A member's page filters their requests and what they follow the same way; the server filters those, so there are no custom filters there. As in Sonarr and Radarr, the menu shows no counts.

Picking works as in an email list: every row has a box, always. A row at the top of the list, stuck there while it scrolls, says how many are shown; as soon as one is ticked, the same row (so nothing below it moves) shows the count, the actions every picked request allows now (**Approve**, **Deny**, **Start removal**: one not every pick allows isn't shown) and **Clear selection**. The header's box (in Overview and Posters, the box at the start of that row) picks the page shown, and **Select all N matching** then picks every match across the pages. Each action confirms with the list of titles; one refused doesn't stop the rest, and the outcome names each one refused and why.

History (Not in library, usually imported) has no delete of its own: **Start removal** runs the same removal as any title. Its requester is asked first, everyone votes, **Keep it**, **Force removal** and **Drop removal** work as usual. When it passes, the request and its follows leave Requestarr's lists, and the audit log keeps that it went. Nothing is sent to Sonarr or Radarr, and it's always the whole request, never seasons. Turning deleting files off doesn't turn it into one to delete by hand, because there's nothing to delete. Where deleting files is turned off (Settings, Requests), every removal's confirmation says that nothing is deleted until an admin does it by hand.

## Followers

A request's **requester** is the member who asked first; everyone else who asked for the same title is a **follower**. The Requests views, the queue and the header search keep each title to one line however many follow it: the requester's small picture and name (the @handle on hover), then up to five follower pictures and a count ("+37 following"), the first ten names on hover. Pressing it opens the request's page at its Followers section, which lists every follower with their @handle and when they followed, earliest first or sorted by name, scrolling when the list is long. The Requests page's Member filter finds a title by its requester or any follower. Members who played a title on the media server ("watched") come with the media server work in Phase 3 (Plex first, Jellyfin and others behind the same provider).
