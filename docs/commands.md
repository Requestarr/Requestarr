# Requestarr command reference

Requestarr registers six Discord commands, plus `/repair` while a media server is connected and `/subtitles` while a Bazarr is:

- **`/request`** for everyone.
- **`/history`** for everyone.
- **`/replace`** for everyone; it offers the kinds you can request.
- **`/upgrade`** for everyone; it offers the kinds you can request.
- **`/repair`** for everyone, only while a media server (such as Plex) is connected; it offers the kinds you can request.
- **`/subtitles`** for everyone, only while a Bazarr is connected; it offers the kinds you can request.
- **`/help`** for everyone.
- **`/admin`** for admins only: `/admin user`, `/admin requests`, `/admin history` and `/admin help`. It's hidden from members without Manage Server.

Everything else is a button, on a panel or on a card. Each panel is always the newest message in its channel; when Requestarr posts something there, the panel moves below it.

- **Users** work in their own private request channel.
- **Admins** work in `#requestarr-admin`. Admins are the server owner and anyone holding the Requestarr Admin role.

Requestarr checks who you are and where you are on every command and button click. Anything used elsewhere is refused with a short explanation.

## For users

### `/request {type} {query}`

| Option | What to enter |
|---|---|
| `type` | Pick from the list. It only shows types you're allowed to request, for example Movies or TV. |
| `query` | A title to search for, or an ID: `tmdb:603` for a movie, or `tvdb:12345` for a TV show. |

A request is **one message** that changes in place as you go: results, details, seasons, a confirmation, then the final status. Nothing else is posted for it, so separate requests stay separate.

**Results** (up to 10). Each line shows the title with its year, then the year, the network or studio, and either:

- the top three cast, when the admin has set a The Movie Database key, for example `2024 · Apple TV · Joel Edgerton, Jennifer Connelly, Alice Braga`
- the genre, without a key, for example `2024 · Apple TV · Drama`

Pick one to see its card.

**The card:**

- a large poster
- genres, rating, age rating, and runtime
- movies: studio, status, and cinema, digital and physical release dates
- TV: network, status, number of seasons (and whether there are specials), and first and last air dates
- the top cast and the episode count, with a The Movie Database key
- which instance the request goes to
- the overview, and a link to IMDb

The card also says if the title is:

- **Already in the library:** nothing to request.
- **Already requested by someone:** press **Follow request**. You'll be notified with them, and it doesn't use your quota. **Follow** on a title's card in `#requestarr-feed` does the same, also when the title is ready.
- **Previously denied:** shows the reason. You can request it again.
- **Your own pending request:** has a **Cancel request** button.

**Back to results** returns to the list.

**Making the request:**

- **Movies:** press **Request**.
- **TV:** pick one of two paths:
  - **All seasons:** requests every season now, and new seasons as they air, straight away. Specials aren't included.
  - **Choose seasons:** tick seasons in the list, including **Specials** if you want them. Shows with more than 24 seasons have pages: use **◀ / ▶** to move between them, and your ticks are kept. The message shows everything picked so far. **Also new seasons** turns monitoring of future seasons on or off. Press **Continue**, and Requestarr says what you chose in plain words, for example "seasons 1–2 and 36 only; new seasons won't be added". Press **Request** to send it, or **Back** to change your picks.
- **Music:** search for an artist, then pick one of two paths:
  - **All albums (including new releases):** asks for every album the server keeps for that artist, and new releases as they come out.
  - **Choose albums:** the artist's releases are listed one kind at a time (studio albums first, then live albums, EPs and so on; switch kinds with the menu above the list). Picks are kept across kinds. Press **Continue**, then **Request** or **Back**.
  - The card also has a quality menu, with the server's quality preselected (or the artist's own when it's in the library). Quality is set for the whole artist.

**Anime: Dub or Sub.** For anime (Sonarr's genre **Anime**), a new request gets the server's default language, **Dub** (English audio) or **Sub** (original audio with subtitles); there's nothing to pick. Every step shows the language, and so does the final status.

- A series is one language on the server. The card says what an existing series is set to.
- To change it, press **Ask to switch to Dub** (or **Ask to switch to Sub**). An admin approves or denies it, because a switch means a new download, and you're told either way. While an ask waits, the card says so.
- When it's switched, everyone on the request is told. Episodes already downloaded stay as they are; new and missing ones come in the new language.

**The final status** is always one of:

| Status | Meaning |
|---|---|
| ✅ **Request sent** | Added to Sonarr or Radarr; a search has started. |
| ⏳ **Waiting for approval** | Waiting for an admin. Has a **Cancel request** button until it's decided. |
| 📌 **Following** | Someone else asked first; you're notified with them. |
| 🎉 **Already available** | Good news: it's already in the library, ready for you. |
| ⛔ **Not requested** | Refused, with the reason (for example your limit). |

For TV, the status repeats which seasons were requested.

**After it's sent**, the message follows the download: ⬇️ **Downloading**, ⚠️ **Download stuck** (an admin has been told; the app's reason goes only to the admins), ⚠️ **Download failed** (an admin has been told). Both say so only once nothing else has come for 30 minutes; when it's only some episodes or albums, the rest goes on, 🎉 **Partly available** (TV: which seasons are there), and 🎉 **Available** when it's ready to watch. A TV season counts as available when every episode that has aired is there.

**Add seasons** (TV): on the request's message, at any time, also on requests you follow. Pick from the seasons not requested yet (pages for long shows), and optionally **Also new seasons**, then press **Add these seasons**. No approval and no limit. Sonarr starts searching for them straight away; on a request still waiting for approval they go to Sonarr with it. Seasons are never removed here.

**After the admin decides**, your old request message is replaced by a fresh one at the bottom of your channel that mentions you, so you get a ping: ✅ **Approved**, 🎉 **Already available**, ⛔ **Denied** (with the reason), or 🚫 **Cancelled**. It only has the buttons that still apply. The same happens if an anime series is switched to another language, and to the messages of anyone following the request. Nothing else is posted, so the outcome isn't repeated.

- Your own **Cancel request** changes the message in place, without a new message.
- A search or card you still have to answer has a pink edge and is never moved. What Requestarr would post below it waits until you finish or cancel it, or until 5 minutes after you last pressed something on it. Its edge then turns gray, and it still works.
- If the old message can't be deleted, it just loses its buttons.
- If there's no message to replace (it was deleted, or the request is from before this version), you get a separate message instead.

**Buttons clicked late are safe.** Every button re-checks the request first. If it has changed (approved, denied, cancelled, or requested by someone else meanwhile), nothing happens; you're told privately why, and the message is refreshed to show the current state. **Follow request** only ever follows; it never creates a new request.

**One private copy per button.** A button that answers only you (Help, My requests, Read changes, the admin panel's Pending queue and Users, and the rest) replaces your earlier answer from the same button when you press it again, so copies don't stack up. Discord allows this for 15 minutes; an older copy stays until you dismiss it or reload Discord. Typed commands are answered fresh each time.

### Removing and keeping titles

- **Remove…** on your own request message, once something of it is downloaded: asks to remove it (TV: the whole show or chosen seasons). Everyone else who can watch it gets a vote.
- **Still watching?** messages come to your channel when a title you can watch may be removed. **Keep it** keeps it (one keep is enough, nobody is told who pressed it); **Take back my keep** while the vote is open. Nothing changes until it closes.
- **Remove your request?** comes when the admin wants to remove something you requested: **Yes, remove it** or **No, keep it**; no answer by the date shown counts as yes.
- Everyone asked gets the outcome. A removed title can be requested again any time.

### Your welcome

The first message in your channel takes you through a first request in three steps. Below that are the commands that fix something in the library (click one to start it), how to open help, where to see what's being added, and how to ask for media server access while you don't have it. It changes in place when your access, your linked account or the server's media server changes. If the server's old request bot had requests of yours, it says so, with **Bring over my old requests**: press it and each one is posted in your channel as a card, oldest first, once. Then the note and the button go.

### Your panel

One message, always the newest in your channel. It shows what you can request, always matching your access.

| Button | What it does |
|---|---|
| **My requests** | Lists your requests and the ones you follow (only you see the reply). |
| **My limits** | Shows your access level and quota usage per type. |
| **Link Plex** | Opens a form for your Plex username and sends an access request to the admin. It's there only while the admin has a media server connected, is named after it, and disappears once your account is linked. |
| **Help** | Opens help, the same as `/help`. |

### `/history`

Posts your imported requests (what you asked for before Requestarr, when the admin imported it) in your own channel, oldest first, a card for each, without pinging anyone. It happens once; only you see the answer. It works only in your own channel.

### `/replace {title}`

Replaces a copy that's the wrong version (a commentary track, a different cut) or has picture or sound problems: an episode, a movie, a whole album or one track. It works in your own channel, for the kinds you can request, on any title in the library.

Start typing the title: the list has every downloaded title of the kinds you can request, each marked movie, show or music, with exact matches first. You can also send what you typed without picking: one match opens its card, several ask **Which one?** A card only you see then asks the rest:

| Menu | What to pick |
|---|---|
| Season, Episode | TV: the show's seasons with downloaded episodes, then that season's episodes, by number and title. |
| Album, Track | Music: the artist's albums with downloaded tracks, then **The whole album** or one track. |
| What's wrong | Wrong version, picture problem, audio problem, or other. Other asks you to say what. |

A movie asks only what's wrong. While Plex is connected, the card also says where to go when the copy is fine but Plex isn't: `/repair`. **Replace** starts it; **Cancel** closes the card. There's no admin step. The app that has it drops the file (every file of the album for a whole album) and marks the download it came from as failed, which blocks that release so it isn't picked again; then it searches for another version (music searches the album). The app blocks one post of a release, so when it picks the same release from another indexer, Requestarr blocks that one too and the search goes on. When it has no record of which release the file came from, the file still goes and the search still runs, and the message says nothing was blocked.

The answer is a message in your channel. It's replaced at the bottom of your channel, mentioning you, when the new version is downloading and when it's in, or when no other version was found, the search failed, or nothing came in within 7 days (the title then stays missing). `#requestarr-admin-feed` gets a card with who asked, the title, the reason and the outcome, and the audit log records it.

A new copy `/replace` brings in is scanned into Plex without anyone asking. That scan is all it does there: only `/repair` changes what Plex shows.

If someone else requested the title and you don't follow it yet, replacing makes you a follower, as **Follow** does; the message says so and has **Unfollow**. A title nobody requested is recorded with no requester, and you follow it.

### `/repair {title}`

Puts a title right in Plex when it's downloaded but Plex shows it wrong or not at all. It's there only while a media server is connected. It works in your own channel, for the kinds you can request, on any title in the library, picked as for `/replace`. No admin has to approve it, and it never removes or downloads a file. One repair of a title runs at a time.

A card only you see asks **What's wrong in Plex?**: it's missing, it shows as something else, wrong picture or description, or it's there twice. A show also has a season and episode menu, starting at **All episodes**. **Repair** starts it; **Cancel** closes the card.

Requestarr has Plex scan the title's folder, corrects every entry its files are in by its own ID, and refreshes its information. Your channel always says what was done:

- **Repaired:** what was wrong, and that it's right now, such as an episode that was under another show.
- **Another title's files were under it:** they're back under their own title, and this one has only its own. The two stay two titles.
- **The file is another title's:** Plex is right and the file isn't, so it names the title the file is from. Use `/replace` to get the right one; a repair changes no file.
- **Nothing was wrong:** Plex has it by its own name, with every file of it and no other title's, and the files are its own. If the copy itself is bad, use `/replace`.
- **The file looks bad:** Plex can't show it, so use `/replace` to get a new copy.
- **It couldn't be repaired by itself:** the admins have been told, and you hear when one of them settles it. Requestarr also does this when it can't tell from the files which title they are, so it never calls a wrong file right.

`#requestarr-admin-feed` gets a card with who asked, why and how it ended.

### `/upgrade {title}`

Asks for a better-quality copy of a title in the library, for the kinds you can request. Start typing the title, as for `/replace`, or send its name without picking. A card only you see says what you have ("You have: 1080p WEB-DL (streaming copy)") and offers only what's better:

- **Resolution** (TV and movies): **Keep** yours, or a higher one the server allows, such as 4K.
- **Quality:** **Keep** yours, or a better version at the picked resolution, each with what it means, such as "Remux (untouched disc copy, best)". Music has this menu only, with no Keep.

The best one allowed is picked to start with. A choice that needs an admin says "(an admin will need to OK it)". **Upgrade** asks for it; **Cancel** closes the card. Each connection's **Upgrades** setting says what happens at once, what waits for an admin and what's turned off ([Upgrades](reference.md#upgrades)). At once, a search for the better copy starts, and it swaps in when it's found; your channel then says so ("The upgrade is in: **Severance S1E2** is now 1080p Blu-ray."). When nothing better turns up in the days the connection sets (7 to start with), you hear so in your channel and the title stays as it was. Waiting for an admin, the ask goes to the admin queue and you hear back in your channel. At the best quality the server keeps, it says so.

### `/subtitles {title}`

Gets subtitles for a movie or a show in the library, in any language, for the kinds you can request. It's there only while the admin has a Bazarr connected. Start typing the title, as for `/replace` (music isn't listed), or send its name without picking. A card only you see asks the rest, and starts on the server's defaults, so **Get subtitles** alone is enough:

| Menu | What to pick |
|---|---|
| Season, Episode | TV: a season with downloaded episodes, then **All episodes** (picked to start with) or one. |
| Language | **Server default**, the common languages, or **Another language…**, which opens a box to type any other. |
| Type | **Server default**, **Full** (all spoken words), **SDH** (spoken words and sounds), **Forced** (foreign language parts only) or **All** (the three, each looked for on its own). The info button explains them. |

There's no admin step and no limit. The search runs in the background and the answer comes as a message in your channel, mentioning you: they're in, which ones are in and which didn't turn up, or none turned up. If the search itself couldn't be done, you're told the admins know, and the reason goes to the admin channel.

### `/help`

Opens help that only you can see: a guide for each thing you can do, with an index to find it. It's one message that changes in place.

- **The first page** lists the commands you can use, each with an **Open** button to its guides.
- **All guides** is the index: Ask for something, Follow a title, Fix something, Watch on your media server, Remove a title, Limits and approvals, News and problems. Where the steps differ for movies, shows and music, there's a guide for each.
- **A guide** is one task: its steps, what happens next, and what's good to know.
- **More about...**, on every card, goes straight to a topic. **Back** goes up one level.

It only shows what you can use: nothing about a kind you can't request, about a media server or subtitles while none is connected, or about old requests once they're posted. Your media server goes by its own name, and how to get access goes once your account is linked. Channel names are links, and commands can be pressed.

Some detail that isn't in the guides:

- **An artist the server already has:** pick another quality on the artist's card. A higher one switches at once. A lower one asks an admin first, because everyone on the artist gets it and its files are downloaded again.
- **Kinds of release the server doesn't keep by default** (live albums, for example) can need an admin's approval.
- **By ID, for music:** `lidarr:` and the artist's MusicBrainz ID.
- **A title that's already the best the server keeps** says so in `/upgrade`.
- **An outage notice** stays pinned at the top of the announcements while it lasts.

## For admins

There are four admin commands, all under `/admin`, visible only to members with Manage Server, and working only in `#requestarr-admin`. Everything else is a button, menu or short form on the admin panel, on the cards these commands open, and on the cards in that channel. Every click is checked again on the server; what you see is only a hint.

### `/admin user member:@someone`

Opens that member's card, visible only to you, with only what applies to them now. Every change updates the card in place.

| Member | The card offers |
|---|---|
| Not a Requestarr user (or removed) | **Add to Requestarr**: creates their private channel, which names them directly (members have no role of their own), and their panel. Movies and TV start at their media manager's default access for new members, Music off. |
| Active | One access menu per type (**Movies access**, **TV access**, **Music access**: auto-approve, needs approval, off, set to the current level); **Limits, their requests…** (a type's limit: requests per window and days, 0 removes it; **Their requests**); **Link Plex…** (pick one of the accounts already on the server, or **Invite someone new…**), which is **Plex…** once linked, to change it or **Unlink** (asks first); **Suspend**, **Remove** (asks first). Granting a type with nothing connected yet says privately that they won't see it until an instance connects. |
| Suspended | The same, with **Unsuspend** instead of Suspend. Unsuspend opens their channel again, even after they left and rejoined. |
| Waiting for a media server link they asked for | Also **Approve Plex link** and **Deny Plex link**, named after your media server. |

### `/admin requests`

Goes through everything waiting on you, one private card at a time, oldest first, with a counter ("3 of 7"). No options.

| Item | Buttons |
|---|---|
| Request waiting for approval | **Approve**, **Deny** (asks for a reason), **Already available**, **Cancel** (asks for an optional reason) |
| Approved request that failed or is stuck | **Try adding again** (it couldn't be added) or **Search again** (it failed or stalled downloading), **Already available**, **Cancel** |
| Access request from the welcome channel | **Approve…** (choose their access, then **Add with this access**), **Deny** (asks for an optional reason) |
| Media server link request | **Approve Plex link**, **Deny Plex link**, named after your media server |
| Ask to switch an anime show's language | **Approve**, **Deny** |
| Sonarr or Radarr that can't be reached | **Check now** |

Every card has **Skip**, and **Back** after the first. Request cards show the full card, and for the requester and each follower their access for that type, their limit used and how many requests they have waiting. Problem items say in plain words what went wrong and what you can do. Acting moves straight to the next item. Items handled elsewhere meanwhile are skipped. It ends with "Nothing left waiting on you", or with **Start over** if you skipped some. **Cancel** on a request that was already sent unmonitors the title in Sonarr or Radarr, so nothing more is searched for; it's never deleted.

A member's own requests open as request cards from **Their requests** on their card, with the buttons that apply now (below); the card changes in place when you act on it. A request whose title is already in the library by the time you act always ends as **already available**: approving doesn't add it again, and denying or cancelling it says "already available" instead. A late click changes nothing: you're told why, and the card shows the request as it is.

The admin channel is for admin actions, not your own requests: `/request …` there only points you to your own request channel. To get one, press **Request access** in `#requestarr-welcome` like everyone else; as an admin you're added straight away, with the types you pick on automatic approval and the rest off, and your requests are made from your channel like any member's. Request messages already posted in the admin channel keep their buttons.

### `/admin history [member:@someone]`

Posts imported requests, oldest first and silently, each once:

- **With a member:** theirs, in their own channel.
- **Without one:** the whole server's, each member's in their own channel.

Running it again only posts what's new. The web app's member page, the Members page and the server's window have the same as **Post History**.

### `/admin help`

Opens admins' help, in `#requestarr-admin` only. Only you can see it. It works as `/help` does: one message that changes in place, a guide for each task, **More about...** on every card and **Back** to go up one level.

- **The first page** lists what works in this channel, each with an **Open** button to its guides.
- **All guides** is the index: Answer requests, Manage members, your media server's accounts, Remove titles, Solve problems, Channels and admins.
- **What members see,** the last in the index and the menu, opens members' help with everything in it, so you can walk someone through theirs. **Back** on its first page returns to admin help.

It follows your server: your media server goes by its own name, and is left out while none is connected. The days and the check interval are the ones you've set, and channel names are links.

Some detail that isn't in the guides:

- **Before an app connects:** you can already give access to its kind. You're told that the member sees it once the app has connected.
- **The admin channel** also shows one card for each request that gets stuck or fails, and one for each removal. It names the episodes or albums that are the trouble, and goes away once that's over.
- **Pressing Request access too often:** the numbers are under [The welcome channel](#the-welcome-channel).
- **Outages** are also kept in Requestarr's own record: when each started and ended, and who announced it.
- **When the members' group is full,** new channels go to another group, named for a place from fantasy or science fiction.
- **How Requestarr hears about downloads,** and what it sets up in Sonarr for anime: [Requestarr's address for media managers](reference.md#requestarrs-address-for-media-managers) and [What Requestarr adds to your apps](reference.md#what-requestarr-adds-to-your-apps).

`/help` always shows members' help, even to an admin.

### Admin panel

The newest message in `#requestarr-admin`. What it opens is visible only to you.

| Button | What it does |
|---|---|
| **Pending queue (n)** | The same as `/admin requests`; n is how many items wait on you, kept up to date. |
| **Users** | Every user with their status, channel and access; a menu opens their member card. |
| **Add or find a member** | Discord's member picker: pick anyone in the server to open their member card and add them from there. |
| **Remove a title** | Searches every Sonarr and Radarr library (titles nobody requested too); pick one to start its removal. |
| **Help** | Opens admin help, the same as `/admin help`. |

### Cards in the admin channel, and the feed

Requests that need approval post a card in `#requestarr-admin` with **Approve**, **Deny** and **Already available**. When a request is approved, denied or cancelled, the card changes to show it and loses its buttons, and the user's request message is reposted at the bottom of their channel with a mention (see the user section).

Also posted there by themselves:

- a request that gets stuck or fails: one card, naming the episodes or albums and why, removed once that's over
- every removal, at each step
- what an import found stuck or failed, as one silent card
- account events: new members, access changes, suspensions, Plex links, and an invite that couldn't be sent
- a version that's out and that this server doesn't have yet, once it has been out for a day: one silent message with its main change, what to do before upgrading, **Read changes** and **How to update**. A still newer version changes it, and it goes once the server is updated
- a new version that needs a new compose file, with its link

**A request card's buttons** are only those that apply now: **Approve**, **Deny** and **Already available** while it waits; **Cancel request** until something downloads; **Add seasons** and **Switch to Dub** (or Sub) on TV; **Delete** once it's downloaded; **Force removal** and **Drop removal** while a removal is open; and a link to the title in its app. Open any request's card from `/admin requests`, or from **Their requests** on a member's card.

`#requestarr-admin-feed` is for admins, and nobody writes in it: one silent card for each `/repair`, `/replace` and `/upgrade`, with who asked, why, and how it ended, changed where it is as that changes ("Result: searching", then "Result: a new copy is in"). An upgrade that needs approval has its card with the buttons in `#requestarr-admin`, and its line in the feed says who decided. Each media server invite sent is told there too.

`#requestarr-admin-updates` is for admins too, and nobody writes in it: what's new in each version. A server updated from before this channel has its version cards moved here from `#requestarr-admin`, in order.

`#requestarr-feed` is for every member: one card for each title being added, changed where it is, with how far along it is ("TV · Downloading, 4 of 10 episodes") and **Follow**. Following a title brings its news to your channel until it's ready, and after that its new episodes and seasons, a better or replaced copy, and its removal. It starts with requests approved after it was made. It never says who asked or who follows, and a title removed later leaves it.

Media server access requests post a card here with **Approve** and **Deny**; the member's card offers the same.

### Removals

| Where | Button | What it does |
|---|---|---|
| Request card of a downloaded title | **Delete** | Opens its removal card: TV can pick the whole show or seasons; **Start removal** asks the requester first (or goes to the vote if nobody requested it); **Force: delete now** asks, then deletes. |
| Its card in `#requestarr-admin`, or the request's, while a removal is open | **Force removal**, **Drop removal** | Force asks, then deletes now; Drop leaves the title (and tells everyone asked that it was called off). |
| `/admin requests` | **Force removal**, **Drop removal** | On a requester's No, a vote kept by keeps (shows who pressed Keep it), a deletion Sonarr or Radarr refused, and a removal still waiting on its requester (shows the deadline). |

Deleting removes the files and the title from Sonarr or Radarr without excluding it; season removals delete those seasons' files and unmonitor them. Settings: `removal.voteDays` (7), `removal.requesterTimeoutDays` (7) and `removal.reminderDay` (5).

### Announcements

`#requestarr-announcements` is read-only for every member (through the shared **Requestarr Members** role) and admins post in it directly.

- **Announce to users** appears on a Sonarr or Radarr down alert once it has been down for 30 minutes. It posts a plain notice ("TV requests are paused…") and the recovery is then announced automatically. Never pressed: only members who try to ask for something are told that requests are paused.
- While an outage lasts, its alert in `#requestarr-admin` (and the notice, if announced) is pinned; when it's over both are removed and the "back" messages posted.
- On a new version, a one-line card goes to `#requestarr-admin-updates` and one to `#requestarr-announcements`, once per version: the version and its date ("Requestarr 0.4.11 · October 25"), then its main change and how many more ("Softer logo, and 2 more"; the admins' card counts both sections). **Read changes** on either shows the full card, only to whoever pressed it.

### The welcome channel

`#requestarr-welcome` is open to everyone in the server; only Requestarr posts there. Its one message has the three steps to get in: ask, hear back in a private message, open your channel.

| Button | Who | What it does |
|---|---|---|
| **Request access** | anyone | A private form with every connected type picked: **Send** sends it, **Add a note** adds a note first. Sends the admin a card. While it waits, **Change what I asked for** changes the same request and card. One open request per person; after a denial, they can ask again after the cooldown. Members already in are told where their channel is. Admins get their own channel straight away, with what they picked on automatic approval. |

Clicks that can't do anything are answered privately; repeated ones make the person wait (5 within an hour: 1 minute; 10: 24 hours) and 5 more within 24 hours block them: the **Requestarr Blocked** role hides the welcome channel and shows `#requestarr-access-blocked`. **Unblock** on the admin notice or their member card lifts it, as does removing the role.

### Where the old admin commands went

| Before | Now |
|---|---|
| `/admin user add` | **Add or find a member** on the panel, or `/admin user`: **Add to Requestarr**, then the access menus |
| `/admin user access` | Member card: the type's access menu (where requests go follows what is asked for, never the member) |
| `/admin user quota` | Member card: **Limits, their requests…** |
| `/admin user info` | `/admin user` (the card itself), or **Users** on the panel |
| `/admin user suspend` / `unsuspend` | Member card: **Suspend** / **Unsuspend** |
| `/admin user remove` | Member card: **Remove** (asks first) |
| `/admin user mediaserver` | Member card: **Link Plex…**, or **Plex…** once linked |
| `/admin queue [user] [type]` | `/admin requests`, or **Pending queue** on the panel; **Their requests** on a member card for one person |
| `/admin approve` / `deny` / `available` / `cancel` | The buttons in `/admin requests`, on the approval card, or on the request's card |
| `/admin mediaserver approve` / `deny` | The access-request card's buttons, or the member card's **Approve Plex link** / **Deny Plex link** |
| `/admin help` | unchanged |

## Limits

Requestarr keeps within Discord's limits:

- At most 10 search results.
- At most 25 menu options.
- Labels of at most 100 characters.
- Messages of at most 2,000 characters.
- Button and menu IDs of at most 100 characters.

## The Movie Database

Cast and TV episode counts come from The Movie Database ([Use your own Movie Database key](optional-setup.md#use-your-own-movie-database-key)). Wherever cast appears, Requestarr shows a short "Cast from TMDB" credit with TMDB's small logo in the card footer. While a key is set, the first page of `/help` and of `/admin help` ends with TMDB's logo and its notice: Requestarr uses TMDB and the TMDB APIs but is not endorsed, certified, or otherwise approved by TMDB.
