# Changelog

What changed, for the people who use Requestarr. Two sections only, **For users** and **For admins**, each grouped
into **New**, **Fixed** and **Changed** as Sonarr's and Radarr's updates are, in plain words; a section or group with
nothing in it is left out, and a version with nothing for either has only its heading. Requestarr posts these in
Discord: both sections in the admins' updates channel, and **For users** in the announcements channel, word for word.
Each version heading carries the day it was made, which its card in Discord shows.

This file is written from the changelog's entries, one small file per change, and is never edited by hand (see
"Changelog" in docs/development.md). Unreleased is what changed since the last build the beta testers got. A change
that reworks something they already have is its own line, saying what changed for them; one that reworks something
they never got shows only in its final form.

Numbering changed with build 0.7.0004. Up to 0.3.4 every change took its own number, and those stay as they are, as
written then; the versions after it, 0.4.0 to 0.6.0, never reached the testers and are folded into 0.7.0010. From
0.7.0004 on, every finished goal's build takes the next number, the beta and the release carry the number of the build
promoted to them, and a beta heading names the goals' builds it includes.

## Unreleased

### For users

#### New
- **Your welcome message is pinned:** open your channel's pinned messages to get back to the first steps and commands, however much was posted since.
- **An open search stays in view:** a search or card you still have to answer has a pink edge. Updates to your channel wait until you finish or cancel it, or for 5 minutes after you last pressed something on it. Then the edge turns gray, and it still works.

#### Changed
- **Libraries without an invite:** if you're already connected to the media server's owner, new libraries show up at once, and your channel no longer asks you to accept an invite that isn't there.
- **Fewer false alarms:** you're told a download is stuck or failed only when nothing else has come for 30 minutes. If it's only some episodes or albums, your message says the rest goes on.

### For admins

#### New
- **Pinned welcome messages:** each member's welcome is pinned in their own channel, for existing members too after this update, without a new message or a ping. The bot needs the Pin Messages permission; the status page warns when it's missing.

#### Fixed
- **Media server invites and refusals:** an invite someone hasn't accepted yet is no longer reported as a failure or sent twice, and their libraries are put right once they accept. When your media server refuses a change, the admin message now gives its reason.
- **Changing a member's media server account:** their libraries stay as they were until your media server accepts the new account. Before, if it refused, they were left with nothing. Anyone who lost their libraries that way gets them back on their own once the account is accepted.

#### Changed
- **Stuck and failed downloads:** the admin channel gets a card only when something is still missing and no other copy has come for 30 minutes. It names the episodes or albums and why, and goes away once the trouble is over. Old cards for finished trouble are cleared out after this update.

## 0.7.0082 (2027-01-01), with 0.7.0068 to 0.7.0082

### For users

#### New
- **Repair has its own command:** use /repair when a title is missing or wrong, instead of /replace. It also takes wrong pictures, titles that are there twice and ones that play another title's episodes. Repair never changes a file, and replace never repairs.
- **Setting up Plex:** after you accept a Plex invite, your channel gets short steps for hiding Plex's extras and pinning the libraries you were given. The same steps are in your help.
- **Follow on every title in the feed:** also when it's ready to watch. You then hear about new episodes and seasons, a better or replaced copy, and its removal, each once.

#### Fixed
- **Shows whose names start the same:** an episode of one could come in for the other and stay. Now it's noticed, taken out, and the right one is searched for.

#### Changed
- **Asking for access is one button:** press Request access, then Send. Everything is picked already, a note is optional, and you can change what you asked for while you wait. Once you're in, you ask for your media server from your own channel.
- **Your channel's first message** takes you through a first request in three steps. It also has the commands that fix something, how to open help, and a link to the feed of what's being added.
- **Help is now a guide:** it opens on the commands you can use, and Open takes you to the steps for that task. All guides is the full index, from asking for something to removing it. You only see what you can use.
- **Report a problem** now says who gets your report: this server's admins or, when the form says reports are public, everyone on GitHub.

### For admins

#### New
- **Your files settle which remake it is:** when your app and your media server say different titles, file names, episodes and running times decide. It is only changed by itself when the files match your app. A row whose file is another title's says so, and to use /replace.
- **A page for titles nobody requested:** press one in the header search to see its app, what's downloaded and whether it's right in your media server. Fix it there or remove it from there; the search list itself no longer has removal links.
- **Who asked for what, and why:** a new admin feed channel, seen only by admins, has a card for every repair, replacement and upgrade: who, why and how it ended. The admin channel keeps only what needs you, so finished replacements and upgrades no longer land there.
- **Repairs that need you:** members can repair a title in your media server without asking. When the files don't settle which title it is, nothing changes. It's listed under Library repair with who asked and why, and they hear when you've settled it.
- **Everything nobody requested:** open Requests, then Not requested, to see the movies, shows and music in your libraries that no request covers, with their size and when they were added. Sort or filter the list, and press a title for its page.
- **Setting up your media server:** someone who accepts its invite gets the setup steps in their own channel within a few minutes, so you don't have to talk them through it. People who already had access aren't messaged.
- **Downloads from your media server:** choose who can download your movies and shows, with a switch for each person under Members and on their own page, or turn it off for everyone. People you newly share with can't download unless you turn on Allow downloads. Everyone else keeps what they have.
- **What's new, in a channel of its own:** each version's card is now in an admin updates channel that only admins see, and the older cards move there by themselves. Your media server's invites are told in the admin feed. The admin channel keeps what needs you, including a build that needs a new compose file.
- **When a new version is out:** the admin channel says so a day later, with anything to do before you upgrade. The Updates page lists what it changes. Nothing is ever installed for you, and a switch in the general settings turns the messages off.

#### Fixed
- **Fine artists aren't listed as wrong:** this affected artists who only made albums with others, names with accents and folders by another name.
- **Missing titles are found again:** one empty library kept them all off the list. Titles in a folder your media server has in no library are now one row that says which folder to add.
- **Search kept old answers:** after an import, a title you'd just searched for still showed as not requested until you typed it again. Search now asks again each time it opens, and when something changes while it's open.
- **Search on a phone:** the box and its results no longer run off the screen, and long titles stay on one line.
- **The first title in a new Plex library:** Fix in Plex and /repair could say its file looked bad when it was fine, because Plex skips single folders in an empty library. Requestarr now has Plex look through the whole library then.
- **Help beside a warning:** the book icon on the status page opened a page that doesn't exist. It now opens the part of the setup guide on that problem. The warning for a bot that isn't set up says where to add it.
- **A new connection reaches members right away:** the first message in each member's channel now offers its type as soon as it connects. It used to wait until Requestarr started again.
- **Your own Movie Database key:** a wrong one was never mentioned, and the cast was just missing. The status page now says it was refused.
- **A wrong address for Requestarr:** when a media manager could not reach it, nothing said so. The status page now names the media manager and why.
- **Testing Requestarr's address:** a working address was reported as failing for every media manager already connected. The test passes now.

#### Changed
- **Library repair replaces the problems list:** it's under Requests now, and each row says what type of title it is, what's wrong, what your app and media server each say, and what Fix will do. Filter by type, press a row for details, or ignore it.
- **Importing from Requestrr:** the page now says how many requests are in as soon as they are, while it goes on checking their downloads.
- **History names the title:** repairs, replacements and upgrades in History now say which title it was, who asked, why and how it ended, and link to the title's page.
- **Fixing a title says why:** when your media server can't show a title, the page you pressed it on now gives the reason. It used to say only that the admins had been told.
- **The welcome channel's message** says how to get in, in three steps, with one button. Someone waiting can change what they asked for, and the card you have changes with it. Members ask for a connected media server from their own channel only.
- **Admin help is now a guide:** it opens on what works in the admin channel, and Open takes you to the steps for that task. It uses your own channels, media server and numbers. What members see shows you their help, and brings you back.
- **One setup guide for everyone:** the beta has its own part in it now, and updating is two commands with Docker Compose. The steps for other Docker apps are gone: update there as you update any container. Your beta keeps working as it is.
- **Bug reports without an access key** now say they're only on your server, and give you a link that opens the report on GitHub, filled in. The reporter's name isn't in it. Reports filed with a key work as before.

## 0.7.0067 (2026-12-29)

### For admins

#### Changed
- **Rows open wherever you press:** pressing anywhere on a member's row now opens them, not just their name. Requests, the Queue and the other lists of members and requests do the same. While you're selecting, a press ticks the row.

## 0.7.0066 (2026-12-28)

### For admins

#### New
- **Link the account that owns your Plex server:** it now shows on the Plex users page and in each member's Plex window, tagged Owns this server. You choose whose it is. Linking, changing or unlinking it never changes anything in Plex.
- **Members with no Plex account:** the Plex users page now lists them, admins included, each with a Link Plex button. Every member is now somewhere on that page.

#### Fixed
- **Blank rows on the Plex users page:** an account Plex gives no name for now says what's known, such as Invite not accepted yet.

## 0.7.0065 (2026-12-27), with 0.7.0061 to 0.7.0065

### For users

#### New
- **Missing or wrong in Plex:** when something downloaded doesn't show in Plex, or shows as something else, pick that reason in /replace and press Fix in Plex. Nothing is deleted or downloaded, and your channel says when it's right.

#### Fixed
- **The title list in /replace, /upgrade and /subtitles:** on a big library it never filled in. It now shows at once, with movies and shows of the same name side by side.

#### Changed
- **Type a name and send it:** /replace, /upgrade and /subtitles no longer need you to pick from the list. One match opens straight away; several ask which one you mean.

### For admins

#### New
- **Change or unlink an account:** a media server account linked to the wrong member can now be moved to another member or unlinked, from the server's users page, the member's page or the member card in Discord. A friend you already shared with gets back exactly the libraries they had.
- **See who's linked:** the Members list has a column with each member's media server account, and it now shows at the top of their page.
- **Fix in Plex from the web app:** a request's page has a button that has Plex look for the title again, correct it, clear wrong entries of it and refresh it. If Plex can't show it, the admin channel gets the reason.
- **Plex problems:** once a day Requestarr compares your library with Plex and repairs requested titles that are missing, there twice or shown as something else, clearing wrong and dead entries. The rest waits under Activity with a Fix button. No file is ever deleted.

#### Fixed
- **Forgot your password:** the link on the sign-in page now opens steps for choosing a new sign-in. Requests, members and settings are kept. Before, it only opened the project's front page.
- **Replaced copies missing from Plex:** after /replace brings in a new copy, Requestarr has Plex scan for it straight away and checks that it shows. You're told in the admin channel if it doesn't.

#### Changed
- **A clearer users page:** the page listing your media server's users now says what it's for, and its button says how many accounts it will link. Only exact name matches start ticked, so a guess is yours to confirm.
- **Pick, don't type:** linking a member's media server account now shows the accounts already on your server to pick from. You only type a username or email to invite someone new.

## 0.7.0060 (2026-12-26), with 0.7.0054 to 0.7.0060

### For users

#### New
- **Subtitles in any language:** type /subtitles and a title to get subtitles for a movie, an episode or a whole season. Pick a language and a type, or just press Get subtitles for the server's defaults. Your channel says when they're in.
- **Pick a version:** when a movie or show comes in more than one version, such as Extended or a Director's Cut, its card has a Version menu. Leave it on Server default if you don't mind which.
- **The feed:** a new channel shows each title being added and how far along it is, without saying who asked. Press Follow on a card to get its updates in your own channel, new episodes included, and press it again to stop.
- **The upgrade is in:** when an upgrade you asked for finishes, your channel tells you, with the quality you have now.

#### Fixed
- **Upgrades that never arrived:** upgrading a show could look only for TV recordings, which are rare, and give up after a week. It now takes streaming and Blu-ray copies too.
- **The same bad copy again:** replacing a bad copy could bring back the same one when it was posted in more than one place. That copy is now thrown out too, until a different one turns up.
- **Titles with nearly the same name:** a movie or show you request is no longer replaced by one whose name differs only by The or A. If the wrong one still arrives, it's removed and the right one is searched for again.

### For admins

#### New
- **Bazarr connection:** connect Bazarr under Settings, Connections, Subtitles, and members can get subtitles themselves. You pick the default language and type. The command shows only while Bazarr is connected, and you're told when a search couldn't be done.
- **Movie and show versions:** turn on Editions in the Plex connection and members can pick a version, such as a Director's Cut. It needs Plex Pass on the account that owns the server. Each connection has a Default version for requests that don't pick one.
- **Special editions connection:** add a second Radarr for Special editions and special cuts go there, so the standard copy stays. Extended episodes of a show can replace the standard ones, or go to a second Sonarr as a show of their own.

#### Fixed
- **Upgrades on Sonarr's standard profiles:** a profile with Upgrades Allowed off now counts as the best copy it allows at its resolution, short of a remux. Before, Sonarr's own 1080p profile counted as HDTV, so better 1080p copies were passed over.
- **Titles that differ only by The or A:** each now goes in a folder that ends in its own ID, and a release profile keeps the other's releases away. When a wrong file still arrives, the admin channel says it was removed, or asks you to check it.
- **Plex showing the wrong title:** after a requested title's file is replaced, or one with a lookalike arrives, Requestarr checks which title Plex shows. Another title's information is corrected by the right title's ID.

#### Changed
- **Older beta builds:** Docker Hub now has only the newest beta. To go back to an older one, download it from GitHub's registry, as the setup guide shows. No login is needed.
- **Updating the beta with Portainer:** the setup guide and the Updates page now lead with Portainer. Recreate the container with Re-pull image on, and it keeps its name, port, folder and variables. The Container Manager steps are still there.
- **A feed for members:** the feed channel is now for everyone, and never says who asked. The old admin-only feed is deleted. Stuck downloads, removals and replaced copies now come to the admin channel; every other request opens from /admin requests or the web app.
- **Three channel groups:** the welcome, announcements, feed and bug reports channels move to a new group, Requestarr Info. Requestarr Users now has only members' own channels. Messages, names and who sees each channel stay as they are.
- **Imported history, members only:** old requests are posted only in members' own channels. The setting for posting them in the admin feed is gone with that feed; the web app lists them all.

## 0.7.0053 (2026-12-21), with 0.7.0051 to 0.7.0053

### For users

#### New
- **No better copy found:** when an upgrade you asked for finds nothing better, your channel now tells you, and what you still have.

### For admins

#### New
- **Give up after (days):** each connection's Upgrades says how long an upgrade waits for a better copy, 7 days to start with. Then the title goes back to its own quality profile, and the member and the admin feed are told.

#### Fixed
- **Updating the beta on a Synology:** Container Manager never offers Update for the beta, only for finished releases. The setup guide now has the steps that work: download the beta image again, then reset the container. Your settings and data stay.

#### Changed
- **Upgrades need no setup in your apps:** each upgrade looks for its better copy on a temporary quality profile Requestarr makes, then moves the title to one that fits and deletes the temporary one. Your profiles are never changed, and Upgrades Allowed can stay off.

## 0.7.0050 (2026-12-21), with 0.7.0046 to 0.7.0050

### For users

#### New
- **A welcome in your channel:** the first message in your request channel now says what you can do there, with commands you can click. If you had requests with the old bot, a button brings them over as cards.
- **/replace for everything:** /bad-episode is now /replace, and works for movies and music as well as episodes. It still removes the bad file, blocks its release and searches again.
- **Better copies:** type /upgrade and a title in your channel. A card shows what you have and only what's better, in plain words, with the best picked. It starts right away, or waits for an admin's OK when the server asks for one.

#### Fixed
- **Empty lists explained:** /request, /replace and /upgrade no longer show an empty list when you can't use them where you are, for example outside your own channel. The list says why.

#### Changed
- **Download problems in plain words:** when a download gets stuck or fails, or a request can't be added, your message now says an admin has been told, instead of showing the app's technical error.

### For admins

#### New
- **Your media server's users:** Members now has a second page listing everyone your media server is shared with who isn't a member's account yet, each with a suggested member. Tick the right ones and link them in one go, with no new invite.
- **Upgrades on each connection:** for each quality tier, choose whether members' /upgrade moves a title up at once, waits for your approval or is turned off, and whether better copies within the tier need you. 4K needs your approval to start with; asks come to the admin queue.
- **Replaced copies in the admin feed:** the feed's card now covers movies and music as well as episodes, and is headed Bad copy replaced.

#### Fixed
- **Beta updates in Container Manager:** Update available never showed for the beta. Its image is now on Docker Hub too, so Update installs each new build. Switch to it once, as the setup guide says.
- **Updates in a container:** Requestarr no longer switches itself to its own updater each time it starts. System, Updates now says updates come from Container Manager, and nothing updates from inside.
- **Version numbers:** the log, backups and System, Status show the build number as Discord does (0.7.0045), not 0.7.45 with a different number after it.
- **Discord warning at start:** the log no longer warns that the bot's startup is holding up its connection to Discord. The bot still sets up its server, names and what's new the same way.
- **Link Plex straight away:** connecting or removing a Plex server now updates every member's panel at once, instead of after the next restart.
- **No second invite:** linking a member your media server already shares with keeps their share and every library they had, adding only what their access gives. Their download setting stays as you set it, and Requestarr only ever removes libraries it added.

#### Changed
- **/replace and /upgrade for admins:** in your own channel you can replace or upgrade any title that has a connection, whatever your own member access says.

## 0.7.0045 (2026-12-06), with 0.7.0028 to 0.7.0045

### For users

#### New
- **Replacing a bad episode:** if an episode is the wrong version or its picture or sound is broken, type /bad-episode in your channel. The bad file goes, its release is blocked, another is searched for, and your channel says how it ends. You follow the show, even one nobody requested.
- **Ask to switch an anime show's language:** its card offers Ask to switch to Dub or Sub. An admin decides, because a switch means a new download, and you're told either way.
- **Music requests:** when the server has music, /request offers Music. Find an artist, then ask for all their albums, new releases included, or choose albums one kind of release at a time. Pick a quality on the card too; it applies to the whole artist.
- **Live albums and other extras:** albums of a kind the server doesn't keep by default, such as live albums or bootlegs, wait for an admin's approval. Once approved, only the albums you asked for are downloaded.
- **Music quality:** on an artist the server already has, pick another quality on its card. A higher one switches at once and everyone on the artist is told; a lower one needs an admin, because the artist's files are downloaded again.
- **Removing music:** an artist you asked for can be put to a vote like a show: the whole artist, or just some of its albums. Everyone who can listen to it gets to keep it.
- **Plex invites:** once an admin approves your Link Plex request, you get a Plex invite to the libraries your access covers, and a message in your channel saying so. Accept it in Plex to see them.

#### Fixed
- **Titles deleted from the library:** asking for a show or movie that was deleted from the library outside Requestarr now makes a new request that gets it again, instead of joining the old one. Its requester and followers are told once that it was removed.
- **Choosing seasons on very long shows:** picking scattered seasons on a show with dozens of seasons could quietly drop some picks. Every season you pick is now kept.

#### Changed
- **Anime language:** new anime requests get the server's default language, Dub or Sub, unless an admin chose one for that show, so there's nothing to pick and no version to keep when two people differ. The request message says which one it got.

### For admins

#### New
- **Bad episodes in the admin feed:** when a member replaces a bad episode, the admin feed shows a card with who flagged it, the episode, the reason and how the replacement ended. It happens at once, with nothing for you to approve, and the audit log records it.
- **Language switches wait for you:** a member's ask to switch a show's language waits in the admin queue and the web app's Queue. Approving changes it in the app that downloads it, even for a show added moments before, and tells everyone on it. One whose request ends first closes by itself.
- **Switch a show's language yourself:** Switch to Dub or Sub is on a request's card in the admin feed. In the web app, a show's page has Edit, where its language follows its Sonarr's default or is set for that show.
- **Shows followed from a flag:** a member who flags an episode of a show nobody requested follows it. The show joins your requests as not requested through Requestarr, and counts against nobody's limits.
- **Channels in use:** near Discord's limit of 500 channels, onboarding in Discord and the web app's Onboard page show how many of them the server uses, such as 483 / 500.
- **Import by role:** Import from Requestrr now lists the old server's roles beside its channels. Ticking a role brings in everyone holding it as imported, not onboarded, even people who never asked for anything, so you can onboard them later.
- **Lidarr for music:** you can connect a Lidarr under Settings, Connections, the same way as the apps you already have. Its metadata profile decides which kinds of release members get without approval. The profile named Standard is chosen for you.
- **Music approvals:** music requests say which kinds of release need your approval, and approving lets in only the albums asked for. Asks to lower an artist's quality wait in the queue with what it costs, and a music request's page can change its quality.
- **Music from Requestrr:** importing Requestrr's history now brings in its artist requests too, as requests for all of the artist's albums, from the Lidarr that has the artist.
- **Music in the web app:** music requests show their albums by name and a music count, and Remove a title covers artists. Music shows up only once a Lidarr has connected.
- **Connecting Plex:** Connections now has Plex under Media servers: sign in with Plex in your browser and pick your server, with no token to copy. Then say which libraries hold movies, TV or music, or keep one out. Test checks Requestarr can reach it.
- **Plex sharing follows access:** approving a Link Plex request shares every library of a type the member can request. Changing their access, suspending, restoring or removing them updates the share. A failed update is retried every 15 minutes, and you're told once.
- **Series Fixes page:** Settings, Series Fixes lists every fix with what it does and which of your requests use it.

#### Fixed
- **Request timelines:** a series fix applied, changed or removed now reads in words instead of a code, and a request sent with several tags no longer lists their numbers.

#### Changed
- **Default anime language:** each Sonarr has a Default language, Dub or Sub, beside Series type, in place of the rule for two people wanting different versions. New connections start on Dub; a saved rule became Sub where sub won, otherwise Dub.
- **Room for more members:** members no longer get a Discord role of their own; their request channel names them instead, so a server fits about 470 members, not about 245. Members you have move over on the next start, and their old roles are removed.
- **Request group names:** when the users group fills up, the next one is named for a place from fantasy or science fiction, such as "Requestarr Users · Rivendell", instead of a number. Groups you have keep their names.
- **Series fixes moved:** fixes now come with Requestarr, each with a name and description, and can't be added or edited. Turn them on or off with Auto Apply on Settings, Series Fixes, for each connection in its window, or for one title in its Edit window. Fixes you added keep working.
- **Menus like Sonarr's:** Queue, Access requests and History (the audit log) are under Activity, and Outages and Updates (once What's new) under System. Settings changes is a filter in History's Filter menu, in place of Settings, then Changes. Old links still open the right page.

## 0.7.0027 (2026-12-01), with 0.7.0009 to 0.7.0027

### For users

#### New
- **Your history comes with you:** requests you made with the old bot can show in your channel, once. Type /history there if they don't.
- **Series fixes shown:** when a show is added with a fix for a known mix-up, its request message says so and why.

#### Fixed
- **Reasons end once:** a message about a stuck or failed download no longer ends its reason with two periods.
- **Years and seasons:** a title that already names its year doesn't show it twice, and one season reads Season 1, not Seasons 1.
- **All seasons:** a request for all seasons now says All seasons, not the seasons the show had that day, and no longer shows an Add seasons button with nothing left to add.

#### Changed
- **Anime versions in plain words:** the bot now says "English dub" or "subtitled version", and when two people want different versions it says which one is kept.
- **Wording that fits your server:** removal votes and help talk about the library, not apps your server may not use.
- **Request messages don't name servers:** your request goes where it belongs by what you asked for, so the bot no longer says which server took it.
- **Request messages:** the status and request number, what is happening, and the seasons each get their own line, so the message is easier to read.

### For admins

#### New
- **Servers as cards:** each server the bot is or was in has a card. Open it to take the bot out, or to add it back where it was removed. The + card adds the bot to another server, for example only to import from Requestrr, and closes once the bot joins.
- **Delete, with history kept:** a media manager can now be deleted. Its requests keep showing where they went, and any still waiting are flagged for a new home.
- **Imported history in Discord:** post a member's old requests in their channel from their page, when you onboard them, or with /admin history, which also does the whole server. The server's window sets whether onboarding starts with it, off at first, and whether an import posts them in the admin feed.
- **Imported history in System, then Tasks:** while history is posted, System, then Tasks lists it with how many are posted so far.
- **Requests go by what's asked for:** each media manager says what it's for: all other shows (or movies), anime or nothing yet, and anime goes to the anime one. This replaces the Default tick box and members' own servers; any you set are dropped, their access and limits kept.
- **Series fixes:** a ready list of fixes for shows Sonarr grabs the wrong releases for, under Media managers. A fix is set up in Sonarr only when its show is requested, and the request says so. It comes with one: Pokémon (1997) never grabs Pokémon Horizons.
- **Filters for what needs attention:** the Requests page's Filter menu has Not available yet, Downloading, Stuck, Not in library and Removed, and custom filters can use them. A member's page has the same filters for their requests.

#### Fixed
- **Quiet imports:** importing old requests no longer raises alerts for what was already so, such as a download stuck before the import. One silent post in the admin feed lists what needs attention, if anything. Requests you imported earlier stop alerting too.
- **Notices in the right channel:** news about someone's request no longer lands in the admin channel when they have no channel of their own. The admin feed and the web app still show it.
- **Missing links and posters:** a request already in a library gets its link and poster from there, even when a search for the title finds nothing.
- **What's new:** each build shows its own day wherever you are, and older lines show bold instead of asterisks.
- **Letter bar on Members and Requests:** pressing a letter when the whole list fits on the screen no longer blanks out the rows above it.

#### Changed
- **Simpler bot setup:** you paste only the bot's token. Requestarr notices when the bot joins your server, makes its admin role, and lets you pick admins in the web app.
- **No Production or Beta to choose:** the beta image says it's beta, so the first-run setup no longer asks.
- **Clearer media manager forms:** they open in their card's window, with plainer wording. New ones start with Standard series, the Any profile and new members approved automatically.
- **Test shows its result:** Test shows a green check or a red mark, with the reason where you're looking. Test All says every connection passed, or names each one that failed. Leaving with unsaved changes asks first.
- **Nothing takes over by itself:** turning off or deleting the media manager for all other shows (or movies) warns first, then pauses those requests and lists them in your queue until another is set to take them. Anime keeps going.
- **Download updates sort themselves out:** Requestarr fills in its own address from your browser and tests it. Each card says whether downloads are reported right away or on a timer, and why.
- **Saved bot token:** a saved token shows only its last four characters.
- **Adding the bot for an import:** use the + card beside the servers, since the Invite bot button is gone. A server's card takes the bot out, or adds it back.
- **Default access in provisioning files:** a media manager whose file leaves out its default access now approves new members' requests automatically, like one added in the web app. Set it in the file to have them wait for you.
- **Onboard from a member's page:** it opens the Onboard window for them right there, as on the Members page, instead of the list of everyone to add. Someone you removed has it too, so you can add them back.
- **Onboard page and window:** the page has a toolbar with Onboard, Refresh, Options and Filter, and setting people up opens in a window there, laid out like a member's Change access.
- **One Save for access:** a member's Change access window saves every type's access and limit together, instead of a button for each.
- **Toolbars on more pages:** the Queue, Access requests, Outages and audit log pages have Refresh and Options in a toolbar, and Changes under Settings has Refresh.
- **Open in the app from the request's page:** its toolbar has the button, which says why when there's nothing to open. The lists and the search have one link a row, to the request's page.
- **Update cards stay as posted:** a card already in the admin or announcements channel is never edited on your server, even when a build's words change later.

## 0.7.0010 (2026-11-22), with 0.7.0004 to 0.7.0010

### For users

#### New
- **Asking for access:** friends who aren't members yet can ask for access from the welcome channel, and they hear back privately.
- **Access requests paused:** pressing the request button too many times in a short while pauses that person's access requests. An admin can lift the pause, and the message they see says so.
- **Update cards:** each update in the announcements channel shows its build number and day, with the main change and how many more. Read changes shows you the full list, just for you.
- **Your name stays yours:** when you change your name in Discord, Requestarr calls you by your new name, and a new username renames your request channel to match.
- **Report a problem:** the bug reports channel has a Report a problem button. Pick the part of Requestarr, say what happened and what you expected, and it reaches the people who build it. Reports are public, and the form says so.

#### Fixed
- **No stacked copies:** pressing Help, My requests or Read changes again replaces your earlier answer instead of adding another copy under it.

#### Changed
- **Your channel:** your request channel sits with the announcements channel in the Requestarr Users group, and your panel is always its newest message.
- **Easier to read:** the welcome message, the paused notice and Read changes are coloured cards with large headings, at normal message size.
- **Outage notices:** while requests are paused, the notice stays pinned at the top of the announcements channel, and it goes away once things work again.
- **Softer logo:** the arrow in Requestarr's logo is a soft charcoal instead of solid black, so it sits more gently next to the teal.
- **Link Plex is hidden for now:** the button comes back once the admin connects a Plex server.

### For admins

#### New
- **Member pages show their Discord profile:** the header behind a member's name shows their Discord banner, or their profile colour when they have none, with their picture large.
- **History removal from Discord:** a title your library doesn't have, often from an import, can be put to a removal vote from Discord too. Remove a title finds it, and its feed card has Delete; only Requestarr's lists change.
- **Years for imported titles:** a title imported without a year gets it from The Movie Database, so it shows as "Hollow Trees (2026)". Titles already imported are filled in too.
- **Pages update by themselves:** Requests, Members, the Queue and every other list change as soon as something changes, in Discord or anywhere else, with no refresh, as Sonarr's pages do.
- **Long jobs in System, then Tasks:** an import from Requestrr and onboarding several people at once run as tasks, listed under System, then Tasks while they run, with their messages under Events.
- **Settings in the web app:** a server without a provisioning file is set up and run from the web app alone. A first-run setup asks for your sign-in, the Discord bot and a first Sonarr or Radarr, which you can skip.
- **Connections as cards:** Settings, then Connections, holds the Discord bot, each Sonarr and Radarr and the media servers as cards, the way Sonarr's Indexers page does. Each shows whether it's connected, with Test All Connections in the toolbar.
- **Cast with nothing to set:** cast from The Movie Database works with a key built into Requestarr. To use your own, set it on the server's container; System, then Status, warns if the built-in one stops working.
- **Settings, then Changes:** every change to a setting is recorded: who made it, when, and from what to what.
- **Sonarr and Radarr settings like Prowlarr's apps:** adding or changing one uses the same window as Prowlarr's apps. Quality profiles and root folders are listed once the address and key work.
- **The admin portal in the web app:** everything an admin does in Discord's admin channels can be done in the web app too, with the same rules. Discord's messages change as if it had been done there, naming you with "(web app)".
- **Requests:** every request with who asked, who follows it, its status and where it went, with Sonarr's toolbar: Options, View, Sort, and Filter with filters you save. Each status is a coloured label, with a legend and totals at the bottom.
- **Three views of requests:** Posters, Overview and Table, as in Sonarr, each with its own options. Every request gets its poster and details once, imported ones included.
- **A request's page:** opens like Sonarr's series page, with its whole history in plain words and its actions. Approve, deny, already available, cancel, search again, try adding again, add seasons, and every removal step are there.
- **Select requests:** pick requests as in Sonarr, then Approve, Deny or Start removal from the toolbar. Each acts on the picks it can and confirms with the list of titles.
- **Members:** everyone with their Discord picture and @handle, their access, limits and counts, people known only from an import included. It has the same options, sorting, filters and select mode as Requests.
- **A member's page:** their picture, @handle, Discord ID and status, with what can be done to them: change access and limits, suspend, unsuspend, remove, and link Plex.
- **Onboard:** lists everyone in your Discord server who isn't a member yet, to pick one or many, set up their access together and onboard them, with each one's progress and Retry.
- **Queue, access requests, outages and audit log:** the Queue is what waits on you, each item opening the page that acts on it. Access requests, Outages and the Audit log each have their own page.
- **Header search:** press / to find a request by title, or a member by name, Discord username, Discord ID or an earlier name. It also finds titles in your library nobody requested, with Start removal right there.
- **Followers at a glance:** lists show the requester and up to five follower pictures with a count such as 3 following. Pressing it opens the request's Followers list.
- **Long lists:** Requests and Members are one long list with a letter bar, as in Sonarr. Other lists show 25 at a time with Sonarr's pager, and each list's options choose its columns.
- **Open in Sonarr or Radarr:** a request whose title is in your library has a button going straight to that title's page. If your browser can't reach an instance at its usual address, set Address in your browser on it.
- **Beta on a Synology:** the beta is one container from GitHub's registry, installed in Container Manager the way you'd install Sonarr. It uses your production library, so nothing downloads twice.
- **This server is Production or Beta:** the first-run setup asks which server this is. Beta shows the BETA strip and names its connection in Sonarr and Radarr Requestarr Beta, so the two can be told apart.
- **Delete files switch:** a setting under Settings, then Requests, decides whether Requestarr may delete anything, and it starts off. While it's off, an agreed removal waits as Delete it yourself until you press I deleted it.
- **Safe updates and rollbacks:** Requestarr backs up its data before it first starts a newer build, listed under System, then Backup. An older build started on newer data keeps running and says so instead of failing.
- **Keep the audit log for:** choose how long Requestarr keeps its record of who did what, from 90 days to forever, under Settings, then Requests. It starts at 1 year, and requests, members and renames are never removed.
- **Members who rename:** Requestarr knows each member by their Discord ID, so a rename changes nothing about them. Their names follow Discord, and each rename shows in their History.
- **Moving from Requestrr:** import past requests from Requestrr's old channels under Settings, then Import from Requestrr. You see every request before anything is written, and running it again adds nothing twice.
- **Imported people:** everyone who asked is listed under Members as imported, whether or not they're in your server. No role or channel is made until you onboard them.
- **Importing from another server:** Invite bot asks only to read there. The bot creates nothing and posts nothing in that server, and you can remove it once the import is done.
- **Build numbers:** every finished piece of work gets the next build number, like 0.7.0005, kept through testing, the beta and the release. A release is that exact build, never rebuilt.
- **Access requests:** everyone in the server sees a welcome message with Request access. Requests arrive as cards in the admin channel and the pending queue, where you approve with the access you choose or deny with a reason.
- **Default access for new members:** each media manager says what someone new gets for its type: Off, Needs approval or Approved automatically. Ones you already had keep Needs approval.
- **Spam protection:** repeated clicks on the welcome buttons make people wait, and if they keep going their access requests are paused. You get one notice, with Unblock.
- **Update cards in the admin channel:** each update is a card with its build number and day, the main change and how many more. Read changes shows the full list privately.
- **The bot keeps its own picture and banner:** Requestarr gives its bot the Requestarr picture and your environment's banner, and updates them with a release. A picture you chose yourself is kept.
- **Bug reports become issues:** reports can be filed on GitHub in the Requestarr organization, with the version and who reported it. It's off unless you turn it on with your own access key.

#### Fixed
- **Fixed: the audit log's trim deleted imported history.** The yearly trim went by when each event happened, so imported requests from years ago were deleted. It now goes by when Requestarr wrote each entry.
- **Titles already in your library:** titles added by hand or by the old Requestrr bot answer "already in the library" with no second copy, and their download events are ignored quietly.
- **No second copies after setting up again:** Requestarr finds its own groups, channels and panels even when its saved data is gone, so a reinstall never doubles them.
- **No stacked copies for admins:** pressing Pending queue, Users, Help or Read changes again replaces your earlier private answer instead of stacking copies.
- **Settings you can save:** the General settings page saves again, and each setting your provisioning file sets shows read-only, with a note to change it in the file.
- **Fixed: signing out:** after signing out, any page of the web app opens the login page instead of a bare browser error.
- **Safer logs:** a web address or user name with a line break in it can no longer add fake lines to Requestarr's log.

#### Changed
- **Keys kept out of sight:** the GitHub key for bug reports is set on the server's container, not in the web app. Keys and tokens you save are kept but never shown again.
- **No Tags page:** the Tags page is gone, since Requestarr doesn't use tags. Old links to the Discord, Sonarr and Radarr settings open the matching part of Connections.
- **Removing anything follows the removal flow:** a request that isn't in your library gets the same vote, Keep it and Force removal as any other. When it passes, it leaves Requestarr's lists with nothing to delete.
- **Two channel groups:** Requestarr's channels live in Requestarr Admin and Requestarr Users; existing channels move over with their messages kept.
- **Panels stay at the bottom:** every panel moves below anything new Requestarr posts in its channel, with no pings and no "edited" mark.
- **Outages:** the down alert, and the notice to users if you announced it, is pinned while the outage lasts and removed after. Every outage is kept in Requestarr's history.
- **Media server buttons only when connected:** Link Plex and the welcome channel's media server buttons show only for a media server you've connected, so they're hidden for now.
- **The web app's logo:** Requestarr's logo replaces the old purple square everywhere, with a coloured bar naming the environment. On your live install the bar shows the version you run.
- **Icons:** the browser tab, home screen icons and tiles use the charcoal arrow.
- **New home on GitHub:** Requestarr has its own GitHub organization, also called Requestarr. The Status page's links lead there, and beta updates come from there.
- **Kept up to date:** the parts Requestarr is built from are updated every week, and a build that fixes a security problem says so here.
- **Copyright:** Requestarr's copyright is held by its contributors, with the Servarr team's notice for the code it's built on. System, then Status, shows it.

## 0.3.4 (2026-10-24)

## 0.3.3 (2026-10-24)

## 0.3.2 (2026-10-24)

## 0.3.1 (2026-10-24)

## 0.3.0 (2026-10-24)

### For users
- **What's new history:** the announcements channel keeps a post for every version, so you can scroll back through everything that has changed.

### For admins
- **What's new history:** the admin channel keeps a post for every version as a lasting record. A new install posts the full history once when it first starts, oldest first.
- **Clearer what's new posts:** each post shows only the sections that have something in them, and a version with nothing for you or your members posts nothing at all.
- **Published container image:** Requestarr is now published on GitHub's container registry for x86-64 and ARM servers, so you can pull it instead of building it yourself.

## 0.2.4 (2026-10-24)

## 0.2.3 (2026-10-24)

## 0.2.2 (2026-10-24)

## 0.2.1 (2026-10-24)

## 0.2.0 (2026-10-22)

### For users
- **Remove what you're done with:** press **Remove…** on a request's message to put the title to a vote.
- **Still watching?** If a title you can watch might be removed, you get a message first: press **Keep it** to keep it. One keep is enough, nobody sees who pressed it, and you can take it back.
- **Your say on the admin's removals:** if the admin wants to remove something you asked for, you're asked first, and no answer by the date shown counts as yes.
- **Vote results:** everyone who was asked sees whether a title was kept or removed, and a removed title can be asked for again any time.
- **Fixed:** switching a series between dub and sub always said it was available; the message now says whether it's still on its way, partly there or ready.

### For admins
- **Removal votes:** press **Delete** on a downloaded title's feed card, or **Remove a title** on the admin panel to search every Sonarr and Radarr library, titles nobody requested included. The requester is asked first, you can force or drop a removal at every stage, and removals show in /admin requests.
- **What a removal deletes:** the files and the title go from Sonarr or Radarr without being added to the exclusion list; removing seasons deletes their files and stops monitoring them, and the show stays.
- **Removal timing:** votes run 7 days, requesters have 7 days to answer and are reminded on day 5; all three can be changed in your provisioning settings, ready for the admin web portal.
- **Nothing loaded from outside:** the TMDB logo and the feed card spacer are built into Requestarr and sent with each message, instead of being loaded from GitHub.

## 0.1.1 (2026-10-21)

## 0.1.0 (2026-10-21)

### For users
- **Request movies and TV:** type /request, pick a type, type a title, and press **Request** on the one you want.
- **Seasons and anime:** choose which TV seasons you want, or all of them including new ones as they air; for anime, choose English dub or subtitles first.
- **Follow instead of asking twice:** if someone already asked for a title, press **Follow** to be told when it's ready, without using your limit.
- **Your request keeps you posted:** its message shows when it's waiting for approval, sent, downloading, stuck and ready to watch, and you can cancel it while it's still waiting for approval.
- **Your own channel:** a pinned panel with **My requests**, **My limits**, **Link Plex** and **Help**; link your Plex account there and the admin approves it.
- **Announcements:** a channel that tells you about new features and about outages that affect everyone.

### For admins
- **Discord set up for you:** on first start Requestarr creates the admin channel, the admin feed, the request channels' category, the members role and the announcements channel, and recreates any that are deleted.
- **Members:** add them from the admin panel's member picker or /admin user; each gets a role, a private channel and a pinned panel. Suspend, unsuspend and remove them; anyone who leaves the server is suspended automatically.
- **Access per member:** for each type, off, needs approval or auto-approve, a limit per rolling window, and which Sonarr or Radarr their requests go to.
- **Approvals in one place:** approval cards, the admin feed with one card per request, Plex link requests with Approve and Deny, and /admin requests to go through everything waiting on you one item at a time.
- **Download tracking:** Requestarr adds itself as a connection in Sonarr and Radarr to follow downloads, and checks regularly as a backup.
- **Anime:** sub and dub tags and release profiles on Sonarr, with optional separate sub and dub instances.
- **Connection alerts:** you're told when Sonarr or Radarr can't be reached and when it's back, with **Announce to users** after 30 minutes.
