# QA checklist

What the owner tests on the QA server, in Discord, before a build goes to staging. Requestarr posts the items that need a person in the QA server's checklist channel for the build QA runs and every version staging doesn't have yet; the owner presses Passes or Failing on each. When every item has passed and no bug report from QA is still open, the build can go to staging. The dev server has no checklist channel.

Every pull request adds its items under Unreleased, the way it adds its changelog lines. Each item is a bold name, numbered Steps (at most 5, one short action each), Expect bullets (at most 4, one thing to see each) and a line saying who checks it: the automated checks, naming the check that verifies it (run before every promotion to QA), or the owner, with the reason a person has to (it needs human eyes, or the behavior wanted isn't settled). No sentence over 20 words and no item over 80; a longer item is two items. Unreleased is what to test since the last build the beta testers got: a change to something an Unreleased item already tests rewrites that item instead of adding another. The promotion to staging gives them the build's number. See docs/development.md#qa-checklist.

## Unreleased
- **A Plex invite that still waits**
  - Steps:
    1. In Plex, invite someone by email, for one library.
    2. Before they accept, link them to a member by username.
    3. Change that member's access, then accept the invite as them.
  - Expect:
    - No second invite, and nothing in the admin channel.
    - Within 15 minutes of accepting, they have the libraries their access allows.
    - The library you shared stays.
  - Checked automatically: the live plex waiting invite check.
- **A Plex account that's refused**
  - Steps:
    1. Link a member who has Plex libraries to another Plex account, one Plex refuses.
    2. Link them to one Plex takes.
    3. Turn all their access off, then on.
  - Expect:
    - Refused, they keep their libraries, and the admin channel says why once.
    - Taken, the old account's share ends.
    - Someone already connected to you in Plex isn't told to accept an invite.
  - Checked automatically: the live plex.tv access check.
- **A pinned welcome**
  - Steps:
    1. Open a member's channel and its pinned messages.
    2. Unpin the welcome, then restart Requestarr.
    3. Delete the welcome, then restart Requestarr.
  - Expect:
    - The welcome is the one pinned message.
    - After each restart it's pinned again.
    - No "pinned a message" line stays, and nobody is pinged.
    - The panel is still the last message.
  - Checked automatically: the live member welcome check.
- **Trouble cards that come and go**
  - Steps:
    1. Let one episode's download fail while another downloads.
    2. Wait 30 minutes.
    3. Let another copy of it start.
  - Expect:
    - At first, nobody is told.
    - Then one card in the admin channel names the episode and why.
    - Their message says the rest goes on.
    - The card is gone once another copy is on its way.
  - Checked automatically: the live member feed check.
- **Updates wait for an open search**
  - Steps:
    1. Use /request and leave the results open.
    2. Let another request of yours become available.
    3. Finish the search, or leave it for 5 minutes.
  - Expect:
    - Nothing is posted below the open search.
    - Then the message comes once, with its ping.
    - Left alone, the edge turns gray and the menu still works.
  - Checked automatically: the live open cards check.
- **The look of an open search**
  - Steps:
    1. On a computer, use /request and search for a title.
    2. Pick it from the menu.
    3. Use /replace and pick a title.
    4. Look at the same on your phone.
  - Expect:
    - Each is in a box with a pink edge.
    - It's clear which message still needs you.
    - The menus and buttons fit inside the box.
  - Checked by the owner, needs human eyes: how the boxes look in Discord's own apps.

## 0.7.0082 (2027-01-01)
- **Read the setup guide**
  - Steps:
    1. Open [the setup guide](https://github.com/Requestarr/Requestarr/blob/qa/docs/setup-guide.md).
    2. Read it once, from start to finish.
  - Expect:
    - Someone who has never seen your server could follow it.
    - Nothing in it is about your own setup.
    - Nothing is missing, said twice or hard to follow.
  - Checked by the owner, needs human eyes: whether it reads well to a person is a judgment.
- **Make a bot with the guide**
  - Steps:
    1. Open [section 2 of the setup guide](https://github.com/Requestarr/Requestarr/blob/qa/docs/setup-guide.md#2-create-your-discord-bot).
    2. Do its steps 1 to 5 with a new, throwaway bot.
    3. Delete the bot.
  - Expect:
    - Every name in the guide is on Discord's page.
    - Discord refuses nothing.
    - The link ends as the guide says.
  - Checked by the owner, needs human eyes: Discord's developer pages only open for a signed-in person.
- **Where a report goes**
  - Steps:
    1. Press Report a problem on a server without a GitHub access key.
    2. Send a short report.
    3. On its card, press Open it on GitHub.
  - Expect:
    - The form says the report is posted here, for the admins.
    - The card says it's only on this server.
    - GitHub opens with the report filled in, without the reporter's name.
  - Checked automatically: the live bug reports check.
- **How a new version is told**
  - Steps:
    1. In the admin channel, find the message that Requestarr 1.1 is out. It's made up.
    2. Press Read changes.
    3. In the web app, open Settings, then General.
    4. Turn off Tell me about new versions, then Save.
  - Expect:
    - The message is easy to read, with Before you upgrade in bold.
    - Read changes shows the whole version, only to you.
    - Turning it off removes the message.
  - Checked by the owner, needs human eyes: how the message looks in Discord's own apps.
- **When a new version is out**
  - Steps:
    1. Run a version older than the newest one.
    2. Look in the admin channel a day after the newest came out.
    3. Update, then look again.
  - Expect:
    - One silent message, with its main change and what to do first.
    - A still newer version changes the same message.
    - After updating, the message is gone.
  - Checked automatically: the live new version check.
- **New versions on the Updates page**
  - Steps:
    1. In the web app, open System, then Updates.
    2. Open Settings, then General.
  - Expect:
    - The version running has a Currently Installed label.
    - Tell me about new versions is there without Show Advanced, and on.
  - Checked automatically: the web app new versions check.
- **Help for members**
  - Steps:
    1. Type the help command, or press Help on the panel.
    2. Press Open beside a command, then beside a guide.
    3. Press Back until the first page.
    4. Pick a topic from the menu.
  - Expect:
    - The commands first, then lists, then one task with numbered steps.
    - Back goes up one level each time.
    - Only what this member can use, with the connected media server's name.
  - Checked automatically: the live help check.
- **Help for admins**
  - Steps:
    1. In the admin channel, press Help on the panel.
    2. Press Open beside a row, then beside a guide.
    3. Press Back until the first page.
    4. Pick What members see from the menu.
    5. Press Back.
  - Expect:
    - What works in this channel first, then lists, then one task with numbered steps.
    - Your own channels, media server and numbers in the guides.
    - Members' help opens, and Back returns to admin help.
  - Checked automatically: the live help check.
- **Updates in a channel of their own**
  - Steps:
    1. Open the admin updates channel, in Requestarr Admin.
    2. Press Read changes on a card.
    3. Look at the admin channel.
  - Expect:
    - Every version card is in the updates channel, once and in order.
    - The admin channel has none.
    - A build that needs a new compose file is still told in the admin channel.
  - Checked automatically: the live update cards check.
- **Asking for access**
  - Steps:
    1. With an account that isn't a member, press Request access in the welcome channel.
    2. Press Send without changing anything.
    3. Press Change what I asked for, remove a type, press Send.
  - Expect:
    - The welcome message has three steps and one button.
    - The answer names every type you asked for.
    - The admin channel has one card, with the latest picks.
  - Checked automatically: the live access requests check.
- **From access to the media server**
  - Steps:
    1. Approve a new person.
    2. Look at the first message in their channel.
    3. Press Link Plex on their panel.
  - Expect:
    - A private message links to their channel.
    - The first message has three steps for a first request, and how to ask for Plex.
    - The admin channel has a card for the Plex request.
  - Checked automatically: the live access requests check.
- **Setting up Plex after accepting**
  - Steps:
    1. Give someone Plex access.
    2. Accept the invite in Plex as them.
    3. Wait a few minutes, then open their channel.
  - Expect:
    - One message with three steps, naming the libraries they were given.
    - Turn off extras and Open Plex open Plex's pages.
    - Their help has the same steps.
  - Checked automatically: the live plex sharing check.
- **Downloads from Plex**
  - Steps:
    1. Open Members, then Plex users.
    2. Turn Downloads on for one person, then look in Plex.
    3. Change it in Plex, then press Refresh from Plex.
    4. Press Turn off for everyone.
  - Expect:
    - Plex and the page always show the same.
    - It asks first, with how many people.
    - The owner's row says Owner.
  - Checked automatically: the live plex users check.
- **Downloads for new people**
  - Steps:
    1. Open Settings, then Connections, then the Plex card.
    2. Look under Editions for Allow downloads.
    3. Share Plex with someone new.
  - Expect:
    - Allow downloads is off.
    - The new person can't download.
    - Everyone who had access keeps their setting.
  - Checked automatically: the live plex sharing check.
- **Library repair**
  - Steps:
    1. Open Requests, then Library repair.
    2. Pick a type in the Filter menu.
    3. Press a row.
  - Expect:
    - Each row says its type, what's wrong and what Fix will do.
    - A row without Fix says what you can do.
    - The details show the folder and the files.
  - Checked automatically: the live plex problem rows check.
- **Ignore something to repair**
  - Steps:
    1. Open Requests, then Library repair.
    2. Press Ignore on a row, then Check now.
    3. Pick Ignored in the Filter menu.
    4. Press Stop ignoring.
  - Expect:
    - The row stays away after the check.
    - It's under Ignored, and comes back.
  - Checked automatically: the live plex problems check.
- **A library title's page**
  - Steps:
    1. In the header search, type a title nobody requested.
    2. Press it, or press Enter.
    3. Press Fix in Plex, then Start removal.
  - Expect:
    - Its page says where it is, what's downloaded and how Plex shows it.
    - It says Nobody in Requestarr.
    - Start removal asks what to remove first.
  - Checked automatically: the live library title check.
- **What nobody requested**
  - Steps:
    1. Open Requests, then Not requested.
    2. Pick a type in the Filter menu.
    3. Press a heading, then a row.
  - Expect:
    - Each title says where it is, its size and when it was added.
    - One with no files says Nothing yet.
    - The row opens the title's page.
    - Requested titles aren't listed.
  - Checked automatically: the live library title check.
- **Search after an import**
  - Steps:
    1. Type a title from the old bot in the header search.
    2. Import its request, then open the search again.
  - Expect:
    - The title is listed under Requests, with who asked.
    - The import says it's checking downloads, then its usual line.
  - Checked automatically: the web app requestrr import check.
- **Repair a title**
  - Steps:
    1. In your request channel, type /repair and a title.
    2. Pick what's wrong; press Repair.
  - Expect:
    - Your channel says what was done.
    - If Plex shows it right, it says nothing was wrong.
    - No file is removed or downloaded.
  - Checked automatically: the live fix in plex check.
- **A title that plays another title's episode**
  - Steps:
    1. Have two shows whose names start the same, one's episode under the other.
    2. Repair either one with /repair.
  - Expect:
    - Each show plays only its own episodes.
    - They stay two shows.
    - No file is removed or downloaded.
  - Checked automatically: the live other titles files check.
- **A file that is another title's**
  - Steps:
    1. Have an episode file that is really another show's.
    2. Repair the show with /repair.
    3. Open Library repair.
  - Expect:
    - The answer names the show the file is from, and /replace.
    - The row says the same and has no Fix.
    - No file is removed or downloaded.
  - Checked automatically: the live other titles files check.
- **A repair only an admin can settle**
  - Steps:
    1. Repair a title whose files look like another title's.
    2. In Library repair, press Ignore on it.
  - Expect:
    - Plex isn't changed.
    - Its row says who asked and why.
    - The member hears both times.
  - Checked automatically: the live admin feed check.
- **The admin feed**
  - Steps:
    1. As a member, repair, replace and upgrade a title.
    2. Approve one upgrade and deny another.
    3. Open the admin feed channel.
  - Expect:
    - One card each: who, why and the result.
    - The upgrade cards say who decided.
    - Members can't see the channel.
  - Checked automatically: the live admin feed check.
- **Follow a title that's ready**
  - Steps:
    1. In the feed, find a title that's ready to watch and not yours.
    2. Press Follow.
    3. Get a new season, an upgrade or a new copy of it.
    4. Remove a title you follow.
  - Expect:
    - Every card has Follow, older ones too.
    - Your channel gets one message for each.
    - No message says who asked.
  - Checked automatically: the live member feed check.
- **Forgot your password**
  - Steps:
    1. Open the web app's sign-in page.
    2. Press Forgot your password?
  - Expect:
    - The admin guide opens at Reset the web app's sign-in.
  - Checked automatically: the web app sign-in page check.

## 0.7.0067 (2026-12-29)
- **Press anywhere on a row**
  - Steps:
    1. Open Members.
    2. Press the empty part of a row.
    3. Go back, press Select Members and press a row again.
  - Expect:
    - The first press opens that member.
    - While selecting, a press ticks the row.
    - Rows on Requests do the same.
  - Checked automatically: the web app rows check.

## 0.7.0066 (2026-12-28)
- **Link the server's owner**
  - Steps:
    1. Open Members, then Plex users.
    2. Find the account tagged Owns this server.
    3. Pick a member, tick it and press Link accounts.
    4. Under Linked, press Unlink.
  - Expect:
    - The owner is first and doesn't start ticked.
    - Once linked, the tag stays beside their name.
    - Unlink says nothing changes in Plex.
  - Checked automatically: the live plex users check.
- **Members with no Plex account**
  - Steps:
    1. Open Members, then Plex users.
    2. Find Discord members with no Plex account.
    3. Press Link Plex beside a member.
  - Expect:
    - Every member not linked or picked is listed, admins included.
    - Their Plex window opens.
    - Accounts without a name say why.
  - Checked automatically: the live plex users check.

## 0.7.0065 (2026-12-27)
- **Forgot your password**
  - Steps:
    1. Open the web app's sign-in page.
    2. Press Forgot your password?
  - Expect:
    - The setup guide opens at Can't sign in.
  - Checked automatically: the web app sign-in page check.
- **Match your server's users**
  - Steps:
    1. Connect Plex, then open Members, then Plex users.
    2. Tick the matches you want.
    3. Press Link accounts.
  - Expect:
    - A line at the top says what the page is for.
    - Only Same name rows start ticked.
    - The button counts what's ticked.
    - Linked people move to Linked; no invite is sent.
  - Checked automatically: the live plex users check.
- **Change or unlink an account**
  - Steps:
    1. Under Linked, press Change and pick another member.
    2. Press Unlink, then Unlink again.
  - Expect:
    - The account moves to that member, with no new invite.
    - A friend keeps the libraries they had before linking.
    - Someone Requestarr invited loses access.
  - Checked automatically: the live plex users check.
- **Finding a title as you type**
  - Steps:
    1. Type /replace and a name a show and movies share.
    2. Pick the show.
    3. Type /replace and the name again; send it without picking.
  - Expect:
    - The list shows at once, the show first, each marked show or movie.
    - The card's heading says which kind it is.
    - Sent without picking, it asks Which one?
  - Checked automatically: the live fix in plex check.
- **Missing or wrong in Plex**
  - Steps:
    1. Type /replace and a title that's missing or wrong in Plex.
    2. Pick Missing or wrong in Plex; press Fix in Plex.
  - Expect:
    - Your channel says it's showing correctly in Plex now.
    - Plex shows it, with its own information.
    - A damaged file is said to look bad; the admin channel says why.
  - Checked automatically: the live fix in plex check.
- **Plex problems**
  - Steps:
    1. In the web app, open Activity, then Plex problems.
    2. Press Check now.
    3. Press Fix on a row.
  - Expect:
    - Requested titles are put right without pressing anything.
    - Each row says what's wrong, and goes once it's fixed.
    - No file is deleted.
    - The admin channel says how many were fixed.
  - Checked automatically: the live plex problems check.
- **A new copy shows in Plex**
  - Steps:
    1. Replace an episode with /replace.
    2. Wait until your channel says the new version is in.
  - Expect:
    - Plex shows the new copy without anyone asking.
  - Checked automatically: the live fix in plex check.

## 0.7.0060 (2026-12-26)
- **Connecting Bazarr**
  - Steps:
    1. In the web app, open Settings, then Connections.
    2. Under Subtitles, press the plus card, then Bazarr.
    3. Fill in the address and key, press Test, then Save.
  - Expect:
    - The default language is English and the type Full.
    - The info icon beside Default type explains each type.
    - A Bazarr card that says Connected.
  - Checked automatically: the web app connection windows check.
- **Getting subtitles**
  - Steps:
    1. In your request channel, type /subtitles and a movie's name.
    2. Press Get subtitles.
    3. Do it again with another language, and with All.
  - Expect:
    - Your channel says it's looking, then that they're in.
    - All names which types came and which didn't.
  - Checked automatically: the live subtitles check.
- **Subtitles for a whole season**
  - Steps:
    1. Type /subtitles and a show's name.
    2. Keep All episodes, pick a language and press Get subtitles.
  - Expect:
    - Your channel says the season's subtitles are in.
    - Each episode has a new subtitle file beside its video.
  - Checked automatically: the live subtitles check.
- **Picking a movie's version**
  - Steps:
    1. Connect a second Radarr for Special editions.
    2. Type /request and a movie with a Director's Cut.
    3. Pick Director's Cut under Version, then press Request.
  - Expect:
    - The Version menu lists Server default first.
    - The cut arrives in the second Radarr, named with its edition.
    - The standard copy stays where it was.
  - Checked automatically: the live versions check.
- **Extended episodes of a show**
  - Steps:
    1. Type /request and a show with extended releases.
    2. Pick Extended under Version and request a season.
    3. Set Extended episodes to Separate show; request another.
  - Expect:
    - The first show's episodes are replaced by extended ones.
    - The second is a show of its own, on the other Sonarr.
  - Checked automatically: the live versions check.
- **Two titles with nearly the same name**
  - Steps:
    1. Request a movie, then one whose name differs only by The.
    2. Wait until both are ready.
    3. Look at both in Radarr and in Plex.
  - Expect:
    - Each has its own folder, ending in its own ID.
    - Each has its own file.
    - Plex shows both, each with its own information.
  - Checked automatically: the live similar titles check.
- **The other title's file is caught**
  - Steps:
    1. In Radarr, pick the other title's release for one of them.
    2. Import it by hand when it waits.
  - Expect:
    - The admin channel says it was removed and is searched for again.
    - The right file takes its place.
  - Checked automatically: the live similar titles check.
- **Version settings on a connection**
  - Steps:
    1. In the web app, open Settings, then Connections.
    2. Open a Sonarr, then a Radarr.
    3. Add a second Radarr and look at what it's for.
  - Expect:
    - Both have Default version, on Standard.
    - The Sonarr has Extended episodes, on Replace standard.
    - The second Radarr can be for Special editions.
  - Checked automatically: the web app connection windows check.
- **Editions in the Plex window**
  - Steps:
    1. In the web app, open Settings, then Connections.
    2. Open your Plex card.
  - Expect:
    - Editions can be ticked when the account has Plex Pass.
    - Without it, it can't, and a Get Plex Pass link shows.
  - Checked automatically: the web app Plex editions check.
- **Three channel groups**
  - Steps:
    1. Look at the server's channel list.
    2. Look again as a member.
  - Expect:
    - Requestarr Admin has only the admin channel; members don't see it.
    - Requestarr Info has welcome, announcements, feed and bug reports.
    - Requestarr Users has members' own channels.
    - Channels you already had kept their messages.
  - Checked automatically: the live member feed check.
- **The members' feed**
  - Steps:
    1. Approve a request.
    2. As another member, press Follow on its card in the feed.
    3. Press Follow again.
  - Expect:
    - The card has the title, its type and how far along it is.
    - No card says who asked or who follows.
    - Only you see that you're following, then that you stopped.
  - Checked automatically: the live member feed check.
- **A stuck download in the admin channel**
  - Steps:
    1. Let a requested title's download fail.
    2. Get it downloaded.
  - Expect:
    - One card in the admin channel, with its buttons.
    - The same card says when the trouble is over.
  - Checked automatically: the live member feed check.
- **The upgrade is in**
  - Steps:
    1. Type /upgrade and a movie, then press Upgrade.
    2. Wait for the better copy.
  - Expect:
    - Your channel says the upgrade is in, with the new quality.
    - It's said once.
  - Checked automatically: the live upgrade check.

## 0.7.0053 (2026-12-21)
- **An upgrade finishes on its own**
  - Steps:
    1. Type /upgrade and a movie with a 1080p WEB copy; press Upgrade.
    2. Look at the movie's quality profile in Radarr.
    3. When the better copy is in, look again.
  - Expect:
    - First, a profile named Requestarr upgrade and your choice.
    - Then a profile that includes the new quality.
    - The Requestarr upgrade profile is gone.
  - Checked automatically: the live upgrade check.
- **An upgrade that finds nothing**
  - Steps:
    1. Set Give up after to 1 day on a Radarr.
    2. Type /upgrade and a movie; press Upgrade.
    3. Wait a day with nothing better found.
  - Expect:
    - Your channel says no better copy turned up in 1 day.
    - The movie is back on its own profile.
    - The admin feed has a card about it.
  - Checked automatically: the live upgrade check.
- **How long upgrades wait**
  - Steps:
    1. In the web app, open Settings, then Connections.
    2. Open a Radarr and scroll to Upgrades.
  - Expect:
    - Give up after (days) says 7.
  - Checked automatically: the web app connection windows check.

## 0.7.0050 (2026-12-21)
- **Replacing an episode**
  - Steps:
    1. In your request channel, type /replace and a show's name.
    2. On the card, pick a season, an episode and Picture problem.
    3. Press Replace.
  - Expect:
    - The list marks each title movie, show or music.
    - The card closes; your channel says it's replacing the episode.
    - A feed card headed Bad copy replaced.
  - Checked automatically: the live replace episode check.
- **Replacing a movie or a track**
  - Steps:
    1. Type /replace and a movie; pick Picture problem, press Replace.
    2. Type /replace and an artist; pick an album, one track, Audio problem.
  - Expect:
    - A movie's card asks only what's wrong.
    - The bad file is gone and a new search started.
    - For a track, the album's other tracks keep their files.
  - Checked automatically: the live replace movie and music check.
- **Upgrading a title**
  - Steps:
    1. Type /upgrade and a movie on a 1080p WEB profile.
    2. Press Upgrade.
    3. Type /upgrade and an artist on a lossy profile; press Upgrade.
  - Expect:
    - You have: 1080p WEB-DL (streaming copy).
    - Keep choices and only better ones, the best picked.
    - Upgrading the movie to 1080p Blu-ray.
    - Music has one menu, no Keep; the artist goes lossless.
  - Checked automatically: the live upgrade check.
- **Upgrading into 4K**
  - Steps:
    1. Type /upgrade and a movie at the best 1080p profile.
    2. Pick 4K under Resolution, then press Upgrade.
    3. In the admin channel, press Approve on its card.
    4. Type /upgrade and the movie again.
  - Expect:
    - Picking 4K switches the quality list to 4K's.
    - Going to 4K needs an admin's OK. Asked.
    - After Approve, you're told; the movie is on the 4K profile.
    - Last: it's already the best quality this server keeps.
  - Checked automatically: the live upgrade check.
- **Upgrades on a connection**
  - Steps:
    1. In the web app, open Settings, then Connections.
    2. Open a Radarr and scroll to Upgrades.
  - Expect:
    - Rows 480p, 720p, 1080p and 2160p, each with two settings.
    - 2160p needs approval; the others are Automatic.
    - Better copies within the tier ticked on every row.
  - Checked automatically: the web app connection windows check.
- **A member's welcome**
  - Steps:
    1. Onboard a member.
    2. Open their channel.
  - Expect:
    - First message: Welcome, the commands as clickable mentions.
    - With Plex connected and not linked: how to ask for Plex.
    - With old requests: Bring over my old requests (N); pressed, one card each, then it goes.
  - Checked automatically: the live member welcome check.
- **Link the server's users**
  - Steps:
    1. Connect Plex, then open Members, then Plex users.
    2. Tick the suggested matches.
    3. Press Link confirmed.
  - Expect:
    - Each user with a suggested member and a tag.
    - Users with no match start unticked.
    - Linked users leave the list; no new invite is sent.
  - Checked automatically: the live plex users check.
- **A friend keeps their libraries**
  - Steps:
    1. In Plex, share a friend Movies, TV and Photos, downloads on.
    2. Link them to a member with movie, TV and music access.
    3. Turn that member's music access off.
  - Expect:
    - After linking: Movies, TV, Photos and Music, downloads still on.
    - After music off: Music gone, Photos still there.
  - Checked automatically: the live plex kept libraries check.
- **Updates in a container**
  - Steps:
    1. In the web app, open System, then Updates.
  - Expect:
    - At the top, a line saying updates come from the container.
    - No Install button.
  - Checked automatically: the web app container updates check.

## 0.7.0045 (2026-12-06)
- **Series Fixes page**
  - Steps:
    1. In the web app, open Settings, then Series Fixes.
  - Expect:
    - Auto Apply alone in the top bar, on, with no help text.
    - The list fills the page, with no heading.
    - Columns: Name, Description, App, Rule, Used by.
    - Pokémon (1997): no Horizons, rule Not: Horizons, its request linked by title.
  - Checked automatically: the web app series fixes check.
- **A fixed title's page**
  - Steps:
    1. Open Pokémon (1997)'s request page in the web app.
    2. Press Edit.
  - Expect:
    - Details: Series fix, Not: Horizons (On).
    - Edit offers Connection Default (On), On and Off.
    - Not: Horizons under it, not the description.
  - Checked automatically: the web app series fixes check.
- **Series fixes on a connection**
  - Steps:
    1. In the web app, open Settings, then Connections.
    2. Open the Sonarr card, then the Radarr card.
  - Expect:
    - Each has Apply series fixes: Global Default (On), On or Off.
    - General has no series fix switch.
  - Checked automatically: the web app connection windows check.
- **A title's series fix**
  - Steps:
    1. Request Pokémon (1997) in Discord.
    2. Turn Auto Apply off, then on.
    3. Set the Sonarr's Apply series fixes to Off, then Global Default.
    4. Open its page, press Edit, choose Off, then Save.
  - Expect:
    - Each Off removes its fix tag in Sonarr; back on brings it back.
    - Off on its page wins over both.
    - History records each change.
  - Checked automatically: the live series fixes check.
- **A show's language on its page**
  - Steps:
    1. Open an anime show's page in the web app.
    2. Press Edit, choose Sub, then Save.
    3. Press Edit, choose Connection Default (Dub), then Save.
  - Expect:
    - The show is Sub in Sonarr, then back to the default.
    - The audit log records each change.
  - Checked automatically: the live anime language check.
- **Plex sharing follows access**
  - Steps:
    1. Approve a member's Link Plex request.
    2. Turn their TV access off.
    3. Suspend them, then restore them.
    4. Remove them.
  - Expect:
    - Their Plex invite shares every library their access allows; their channel says so.
    - TV off leaves only the movie libraries in their Plex.
    - Suspended or removed, their Plex shows nothing; restored, it's shared again.
  - Checked automatically: the live plex.tv sharing check.
- **Connecting a Lidarr**
  - Steps:
    1. In the web app, open Settings, then Connections.
    2. Press the plus card, then Lidarr.
    3. Type the test Lidarr's address and API key.
  - Expect:
    - Metadata profile is set to Standard.
    - Its help says members get studio albums without approval.
    - Save adds a Lidarr card.
  - Checked automatically: the web app connection windows check.
- **Asking for an artist**
  - Steps:
    1. Type /request, pick Music and an artist.
    2. Press All albums.
    3. As a second member, ask for the same artist.
    4. Press Follow request.
  - Expect:
    - The artist is in Lidarr with every studio album and new releases.
    - The second member follows the first request; no second one is made.
  - Checked automatically: the live music requests check.
- **A live album waits for an admin**
  - Steps:
    1. Ask for an artist and press Choose albums.
    2. Pick Live, then one live album, then Request.
    3. Approve it on the admin card.
  - Expect:
    - It waits for an admin, even with automatic access.
    - Approved, only that album is monitored in Lidarr.
    - Denied instead, the member is told why and nothing is added.
  - Checked automatically: the live music requests check.
- **Removing one album**
  - Steps:
    1. Ask for an artist's albums.
    2. Start a removal and pick one album.
    3. Force it as an admin.
  - Expect:
    - Only that album is unmonitored in Lidarr; the artist stays.
    - Deleting the artist in Lidarr closes its request as removed.
  - Checked automatically: the live music removals check.
- **Changing an artist's quality**
  - Steps:
    1. As a second member, ask for an artist already in Lidarr.
    2. Pick a higher quality and press Switch.
    3. Pick a lower one instead.
  - Expect:
    - Higher switches the artist in Lidarr and searches it, with no approval.
    - Lower warns what it costs and waits for an admin.
    - Approved, Lidarr's artist takes the lower quality.
  - Checked automatically: the live music quality check.
- **Import by role**
  - Steps:
    1. Open Settings, then Import from Requestrr.
    2. Tick a role under Roles.
    3. Tick a channel where one of its members asked.
    4. Press Import.
  - Expect:
    - Everyone holding the role is under Members, once each.
    - They're imported, not onboarded.
    - Nothing is posted or sent in Discord.
  - Checked automatically: the live import by role check.
- **A show deleted from Sonarr by hand**
  - Steps:
    1. Follow an available show.
    2. Delete it from the test Sonarr by hand.
    3. Wait for the next availability check.
    4. Request the show again.
  - Expect:
    - Your channel says it was removed from the library.
    - The new request is sent to Sonarr.
  - Checked automatically: the live bad episode check.
- **A movie deleted from Radarr by hand**
  - Steps:
    1. Follow an available movie.
    2. Delete it from the test Radarr by hand.
    3. Wait for the next availability check.
    4. Request the movie again.
  - Expect:
    - Your channel says it was removed from the library.
    - The new request is sent to Radarr.
  - Checked automatically: the live deleted movie check.
- **Members without a role of their own**
  - Steps:
    1. Onboard a member.
    2. In Discord, open Server Settings, then Roles.
  - Expect:
    - No new role for them.
    - Their request channel's permissions name them directly.
  - Checked automatically: the live member channels check.
- **Members moved off their own roles**
  - Steps:
    1. Start Requestarr with a member who still has a role of their own.
  - Expect:
    - Their request channel names them directly.
    - Their own role is gone from the server.
    - They can still read and post in their channel.
  - Checked automatically: the live member channels check.
- **Named request groups**
  - Steps:
    1. Onboard members until the users group holds 50 channels.
    2. Onboard one more.
  - Expect:
    - The new group is named for a place from fantasy or science fiction.
    - Groups made before keep their names.
  - Checked automatically: the live member channels check.
- **Room left near the limit**
  - Steps:
    1. On a server near Discord's 500-channel limit, open Members, then Onboard.
  - Expect:
    - A warning shows the channels in use, out of 500.
  - Checked automatically: the web app add member check.
- **Replacing a bad episode**
  - Steps:
    1. In your request channel, type /bad-episode.
    2. Pick a show, a season, an episode, and Picture problem.
  - Expect:
    - A message says the file was dropped and a search started.
    - It says whether the release it came from was blocked.
    - A feed card shows who flagged it, the episode, the reason and the outcome.
  - Checked automatically: the live bad episode check.
- **No other version found**
  - Steps:
    1. Flag an episode that has no other version to find.
    2. Wait for the search to end.
  - Expect:
    - Your message comes back at the bottom: no other version found.
    - The feed card says the same.
  - Checked automatically: the live bad episode check.
- **Following from a flag**
  - Steps:
    1. Flag an episode of a show someone else requested.
    2. Flag an episode of a show nobody requested.
    3. Press Unfollow on each message.
  - Expect:
    - Each message first says you're now following the show.
    - The unrequested show's feed card says it wasn't requested through Requestarr.
    - Neither counts against your limits.
    - After Unfollow, the button is gone and you no longer follow it.
  - Checked automatically: the live bad episode check.
- **Default anime language setting**
  - Steps:
    1. In the web app, open Settings, then Connections.
    2. Open a Sonarr.
  - Expect:
    - A Default language setting.
    - Dub is first in its list, and chosen on a new Sonarr.
    - Its help says shows already set keep theirs.
  - Checked automatically: the web app connection windows check.
- **Anime requests get the default**
  - Steps:
    1. In your channel, request an anime show.
    2. Press All seasons.
  - Expect:
    - The card names the default language, with no Dub or Sub to pick.
    - The show goes to Sonarr in that language.
  - Checked automatically: the live anime language check.
- **Asking to switch, approved**
  - Steps:
    1. Request an anime show as one member.
    2. As another, open it and press Ask to switch.
    3. In the admin channel, press Approve on its card.
  - Expect:
    - Nothing changes in Sonarr before the approval.
    - After it, the show is in the other language in Sonarr.
    - The requester is told.
  - Checked automatically: the live anime language check.
- **Asking to switch, denied**
  - Steps:
    1. Ask to switch an anime show's language.
    2. In the admin channel, press Deny on its card.
  - Expect:
    - The show keeps its language in Sonarr.
    - Whoever asked is told it stays.
  - Checked automatically: the live anime language check.
- **Language switches in the web app**
  - Steps:
    1. Open a request with a language switch waiting.
    2. Open Queue, then press Approve on one switch row.
    3. Press Deny on another switch row.
    4. Open the denied request's page.
  - Expect:
    - The request page offers Approve and Deny language switch.
    - Each decided row leaves the Queue.
    - The denied request's page offers its language under Edit, not in the toolbar.
    - The live anime language check covers the change in Sonarr.
  - Checked automatically: the web app request actions check.
- **Switching a show yourself**
  - Steps:
    1. In the admin feed, find an anime request.
    2. Press Switch to Sub, or Switch to Dub.
  - Expect:
    - The show is in the new language in Sonarr.
    - The requester is told.
  - Checked automatically: the live anime language check.
- **Activity and System menus**
  - Steps:
    1. In the web app, open Activity, then Queue, Access requests and History.
    2. Open System, then Outages, then Updates.
  - Expect:
    - Each Activity page and Outages has a toolbar with Refresh and Options.
    - Updates lists each version's changes; there's no What's new.
    - History also has a Filter menu with Settings changes.
  - Checked automatically: the web app portal pages check.
- **Old page links**
  - Steps:
    1. In the web app, open the old Queue, Outages, Audit log and What's new addresses.
    2. Open the old Settings, then Changes address.
  - Expect:
    - Each opens its page under Activity or System.
    - Changes opens History with Settings changes picked.
  - Checked automatically: the web app portal pages check.

## 0.7.0027 (2026-12-01)
- **Letter bar on a short list**
  - Steps:
    1. In the web app, open Members, sorted by name.
    2. Press the last letter in the bar on the right.
  - Expect:
    - Every member still shows, with no blank space above them.
  - Checked automatically: the web app add member check.
- **Request messages and All seasons**
  - Steps:
    1. In your request channel, request a show with All seasons.
    2. Approve it from the admin feed.
  - Expect:
    - Your mention, then the status and request number, each on its own line.
    - A sentence about the show, then Seasons: All seasons.
    - No Add seasons button on your message or the feed card.
  - Checked automatically: the live request messages check.
- **What's new grouped by kind**
  - Steps:
    1. In the web app, open System, then What's new.
    2. Look at 0.7.0010.
  - Expect:
    - Each audience's lines under New, Fixed and Changed, in that order.
    - One short line per change, many more than before.
  - Checked automatically: the web app portal pages check.
- **Imported history in Discord**
  - Steps:
    1. Import from Requestrr, with Post in the admin feed on.
    2. Onboard someone with old requests, history left out.
    3. As them, type /history in their channel, twice.
    4. In the admin channel, run /admin history.
  - Expect:
    - Their channel gets a card for each old request, oldest first, once.
    - The feed has a header, cards marked Imported, and a closing post.
    - The admin command says what it posts, or that it's done.
    - Nobody gets a ping or a notification.
  - Checked automatically: the live imported history check.
- **A quiet import**
  - Steps:
    1. Import from Requestrr with one download already stuck in Radarr.
    2. Fix that download.
  - Expect:
    - No alert or channel message after the import.
    - One silent card in the feed names the stuck download.
    - Once it's fixed, its member and the feed are told.
  - Checked automatically: the live import alerts check.
- **Lists and the app's button**
  - Steps:
    1. In the web app, open Requests in each view.
    2. Open a request that's in Sonarr.
    3. Press Open in Sonarr in its toolbar.
  - Expect:
    - No Open in links in the lists, one link a row.
    - The series' page in Sonarr opens in a new tab.
    - Links has only the outside sites.
  - Checked automatically: the web app request views check.
- **Filters for what needs attention**
  - Steps:
    1. In Requests, open Filter.
    2. Open a member's page, then Filter.
  - Expect:
    - Not available yet, Downloading, Stuck, Removed and Not in library in both.
    - Their requests and what they follow are filtered together.
  - Checked automatically: the web app request views check.
- **Dates and bold in What's new**
  - Steps:
    1. Open System, then What's new.
    2. Look at 0.7.0010, then 0.1.0.
  - Expect:
    - 0.7.0010 says November 22, west of UTC too.
    - Bold words in old lines, no asterisks.
  - Checked automatically: the web app portal pages check.
- **Onboard page and window**
  - Steps:
    1. In Members, press Onboard.
    2. Tick someone, then press Onboard in the toolbar.
    3. Press Cancel.
  - Expect:
    - Refresh, Onboard, Options and Filter in the toolbar.
    - A window with each type's access and limit, then Cancel and Onboard.
    - After Cancel, the person is still ticked.
  - Checked automatically: the web app add member check.
- **One Save for access**
  - Steps:
    1. Open a member's page in the web app.
    2. Press Change access.
  - Expect:
    - Every type's access and limit in one window.
    - One Save at the bottom, beside Cancel.
  - Checked automatically: the web app add member check.
- **Toolbars on the list pages**
  - Steps:
    1. Open Queue, Access requests, Outages, the audit log, then Changes.
  - Expect:
    - Each has a toolbar with Refresh.
    - Options too, except on Changes.
  - Checked automatically: the web app portal pages check.
- **Series fixes**
  - Steps:
    1. In the web app, open Settings, then Connections.
    2. Find Series fixes under Media managers.
    3. Request Pokémon (1997) in Discord.
  - Expect:
    - A Pokémon (1997) card, on, that comes with Requestarr.
    - The request message says a series fix was used, and why.
    - Sonarr has a requestarr-fix-pokemon tag on the show.
  - Checked automatically: the live series fixes check.
- **Requests go by what's asked for**
  - Steps:
    1. Add a second Sonarr and choose Anime under What this Sonarr is for.
    2. Request an anime show in Discord.
    3. Request a show that isn't anime.
    4. Turn the anime Sonarr off and request another anime show.
  - Expect:
    - The first anime show goes to the anime Sonarr.
    - The other show and the last anime show go to the first Sonarr.
  - Checked automatically: the live routing by content check.
- **Turning off all other shows**
  - Steps:
    1. With two Sonarrs, turn off the one for All other shows.
    2. In Discord, request a show that isn't anime, then an anime show.
    3. Run /admin requests in the admin channel.
    4. Turn that Sonarr on and request the show again.
  - Expect:
    - The show says TV requests are paused; the anime goes to the anime Sonarr.
    - The queue lists the paused requests until a Sonarr takes all other shows.
    - Then the show is requested as usual.
  - Checked automatically: the live routing by content check.
- **Warning before turning off all other shows**
  - Steps:
    1. With two Sonarrs, open the one for All other shows.
    2. Turn Use this Sonarr off and press Save.
    3. Press Cancel, then Delete.
  - Expect:
    - Save asks first: regular show requests will stop until another Sonarr takes them.
    - Delete's confirm says the same.
  - Checked automatically: the web app connection windows check.
- **Post History in the web app**
  - Steps:
    1. Open an active member who has imported requests.
    2. Press Post History in the toolbar.
    3. In Connections, open Requestarr's server and press Post History.
  - Expect:
    - Their channel gets theirs, once.
    - The server's window shows how many are posted.
    - Pause, Resume and Cancel work in both places while it posts.
    - Cancel asks first in both, saying how many are posted.
  - Checked automatically: the web app post history check.
- **Server cards on Import**
  - Steps:
    1. Open Settings, then Import from Requestrr.
    2. Press the + card and add the bot to another server.
    3. Kick the bot from that server in Discord.
    4. Press its card, then Reconnect, and add it back.
  - Expect:
    - Both windows close once the bot is in.
    - Kicked, the card stays and says Not reachable.
    - Discord's page has that server already picked.
  - Checked automatically: the web app server cards check.
- **Imported history in System, Tasks**
  - Steps:
    1. Import from Requestrr with Post in the admin feed on.
    2. Open System, then Tasks, while it posts.
  - Expect:
    - Post Imported History under Queue, with how many are posted so far.
  - Checked automatically: the web app requestrr import check.
- **Media manager wording**
  - Steps:
    1. In the web app, open Settings, then Connections.
    2. Press the Sonarr card.
    3. Press the gear at the bottom to show advanced fields.
    4. Close it and press Test All Connections.
  - Expect:
    - Labels and help in plain words you understand.
    - Test All says every connection passed, naming no apps.
    - Delete at the left, then the gear, Test, Cancel and Save.
    - An Updates line saying right away or on a timer.
  - Checked automatically: the web app connection windows check.

## 0.7.0010 (2026-11-22)
- **Member page header**
  - Steps:
    1. In the web app, open Members.
    2. Open someone with a Discord banner, then someone without.
  - Expect:
    - Their Discord banner behind the header, dimmed.
    - Without one, their profile colour instead.
    - Their picture large at the left.
  - Checked by the owner, needs human eyes: whether the banner and colours look right is a judgment of look and feel.
- **History removal from Discord**
  - Steps:
    1. In the admin channel, press Remove a title.
    2. Search for a title marked Not in library.
    3. Pick it, then Start removal.
    4. Press Drop on its feed card.
  - Expect:
    - The card says Sonarr and Radarr don't have it.
    - Its requester is asked first, as for any title.
    - Drop keeps the request in its history.
  - Checked automatically: the live history removal check.
- **Update cards**
  - Steps:
    1. Open the admin channel, then the announcements channel.
    2. Look at the update card in each.
  - Expect:
    - One card in each, titled Requestarr.
    - The build number with qa, like 0.7.0005-qa, then since the last beta.
    - The main change underneath, and how many more.
    - No cards for the versions 0.4.0 to 0.6.0.
  - Checked automatically: the live update cards check.
- **Read changes**
  - Steps:
    1. Press Read changes on the update card.
  - Expect:
    - The full list of what changed since the last beta.
    - Only you see it.
  - Checked automatically: the live Read changes check.
- **Build number in the web app**
  - Steps:
    1. Open System, then Status.
    2. Look at the version, the logo and About.
  - Expect:
    - The build number with qa, like 0.7.0005-qa.
    - The same number on the logo.
    - Under About, the copyright of Requestarr's contributors and the Servarr team's notice.
    - Under About, the credit to The Movie Database.
  - Checked automatically: the web app status page check.
- **Web app logo**
  - Steps:
    1. Look at the web app's header in the light theme.
    2. Switch to the dark theme and look again.
    3. Look at the icon in the browser tab.
  - Expect:
    - A full-height R beside the yellow QA bar, with no box around it.
    - The arrow in a soft charcoal.
    - In the dark theme, the logo and the tab icon on charcoal gray, never on black.
  - Checked automatically: the web app header check.
- **Signing in and out**
  - Steps:
    1. Open the web app and sign in with the QA login.
    2. Open the account menu at the top right, then press Logout.
    3. Open the web app's address again.
    4. Sign in again.
  - Expect:
    - The login page with the QA logo every time you're signed out.
    - Never a browser error.
    - Signing in brings you back to where you were going.
  - Checked automatically: the web app sign-in and sign-out check.
- **General settings**
  - Steps:
    1. Sign in, then open Settings, then General.
    2. Change a setting the provisioning file doesn't set, such as Backup Retention.
    3. Press Save.
    4. Look again in the dark theme.
  - Expect:
    - It saves with no error.
    - Fields the file sets, such as Allowed Hosts, Authentication and Username, are greyed out.
    - They say "Set by your provisioning file", in both themes.
    - The port has a note about Docker.
  - Checked automatically: the web app general settings check.
- **Sign-in logo**
  - Steps:
    1. Sign out of the web app.
    2. Look at the sign-in page in the light theme, then the dark theme.
  - Expect:
    - The logo with a light arrow, easy to read on the gray box, in both.
  - Checked automatically: the web app sign-in page check.
- **Loading screen**
  - Steps:
    1. Reload the web app and watch it while it starts.
  - Expect:
    - The QA logo, the same as the header's.
    - No purple square.
  - Checked automatically: the web app loading screen check.
- **Bot picture and banner**
  - Steps:
    1. In the Requestarr QA server, click the bot's name to open its profile.
  - Expect:
    - The plain Requestarr picture.
    - The yellow QA banner.
  - Checked by the owner, needs human eyes: the bot's profile only shows in the Discord app, and how it looks is a judgement.
- **Pages update by themselves**
  - Steps:
    1. Open Requests in the web app, as a table.
    2. Change a request from somewhere else.
  - Expect:
    - Its row changes within a few seconds, with no refresh.
  - Checked automatically: the web app live updates check.
- **Approving in Discord shows at once**
  - Steps:
    1. Open Requests in the web app.
    2. In Discord's admin channel, approve a waiting request.
  - Expect:
    - Its status in the web app changes within a few seconds, with no refresh.
  - Checked by the owner, couldn't verify: the automated checks can't press an admin's button in Discord.
- **Requests views**
  - Steps:
    1. In the web app, open Requests.
    2. Use View to switch between Overview, Posters and Table.
    3. In Posters, open Options and change the poster size.
    4. Do it again in the dark theme.
    5. Press Open in Sonarr in Overview.
  - Expect:
    - Sonarr's posters, overview and table, with a status-coloured bar under each poster.
    - Options sets the poster size and what shows with each title.
    - Table has a small poster on each row.
    - The series' page in Sonarr opens in a new tab.
  - Checked automatically: the web app request views check.
- **Jump bar and coming back**
  - Steps:
    1. In Requests, sort by Title.
    2. Press a letter in the bar on the right.
    3. Open a request, then go back.
  - Expect:
    - The list jumps to the titles starting with that letter.
    - Going back returns to the same place in the list.
  - Checked automatically: the web app request views check.
- **Requests and members pages**
  - Steps:
    1. In the web app, open Requests, then a request.
    2. Open Members, then a member.
    3. Do it again in the dark theme.
  - Expect:
    - Every request with its requester, followers, status and instance, with filters.
    - Request and member pages open like Sonarr's series page, actions in the toolbar.
    - Each member's picture beside their name and @handle, as tall as both, with access and counts.
    - Timeline and history entries open in full from their details button.
  - Checked automatically: the web app portal pages check.
- **Queue, outages and audit log**
  - Steps:
    1. In the web app, open Queue, Access requests, Outages and Audit log.
    2. Open System, then What's new.
    3. Do it again in the dark theme.
  - Expect:
    - The Queue has the same waiting items as the admin channel's queue.
    - Access requests shows who is waiting to join or paused.
    - Outages shows what can't be reached, and past outages.
    - The audit log with its filters, and each version's changes in What's new.
  - Checked automatically: the web app portal pages check.
- **Requestarr's settings pages**
  - Steps:
    1. In the web app, open Settings, then Connections.
    2. Press each + card, then a Sonarr card.
    3. Open Requests and Changes.
    4. Do it again in the dark theme.
  - Expect:
    - Cards under Discord, Media managers and Media servers, with Options below.
    - Media managers' + lists Sonarr and Radarr; Media servers' + says not built yet.
    - A Sonarr card shows its quality profile, series type and Anime, read-only.
    - Requests keeps the audit log 1 year; Changes lists who changed what.
  - Checked automatically: the web app settings pages check.
- **Default access for new members**
  - Steps:
    1. In the web app, open Settings, then Connections.
    2. Press a Sonarr card.
  - Expect:
    - Default access for new members, set to Needs approval.
    - Its help says what someone you onboard gets from this media manager.
  - Checked automatically: the web app settings pages check.
- **Followers**
  - Steps:
    1. In the web app, open Requests, in each view.
    2. Press a title's follower pictures.
  - Expect:
    - The requester small, then at most five follower pictures and "+37 following" (a "+40" badge on Posters).
    - Rows stay one line however many follow a title.
    - The request's page opens at Followers, listing everyone with their @handle and when they followed.
  - Checked automatically: the web app request views check.
- **Long jobs in Tasks**
  - Steps:
    1. In Settings, then Import from Requestrr, confirm an import.
    2. Open System, then Tasks.
  - Expect:
    - Import Requestrr is listed in the queue, with when it ran.
  - Checked automatically: the web app requestrr import check.
- **Importing from Requestrr**
  - Steps:
    1. Open Settings, then Import from Requestrr.
    2. If the old channels are in another server, press Invite bot.
    3. Tick the old channels; untick one, then tick it again.
    4. Scroll down, then press Import.
    5. Open Requests.
  - Expect:
    - Only Requestrr's channels listed; ticking one lists its requests.
    - Ticking it again doesn't read it again.
    - One sortable list; Import stays in reach.
    - Requests show their original dates; missing titles say Not in library.
  - Checked by the owner, couldn't verify: the automated checks never read a real server's history.
- **Imported people**
  - Steps:
    1. After an import, open Members.
    2. Open an imported person's page.
    3. Run the import again.
  - Expect:
    - People in your server who aren't members say Imported, not onboarded.
    - Old-server people say Imported, not in this server, with no role or channel made.
    - Their page says where their history came from.
    - Running it again finds nothing new.
  - Checked by the owner, couldn't verify: the automated checks never read a real server's history.
- **Reading another server**
  - Steps:
    1. Open the invite from Invite the bot to read another server.
    2. After the import, look at that server's channels.
  - Expect:
    - The invite asks only to view channels and read their history.
    - The bot created and posted nothing there.
  - Checked by the owner, couldn't verify: the automated checks never touch a second real server.
- **Titles Requestarr didn't add**
  - Steps:
    1. In your request channel, request a movie already in the test Radarr, not requested through Requestarr.
  - Expect:
    - It says the movie is already in the library, ready for you.
    - No second copy in Radarr.
  - Checked automatically: the live shared library check.
- **Deleting turned off**
  - Steps:
    1. With deleting files turned off, start a removal of a title.
    2. Let the vote pass with no keeps.
    3. Open the admin queue.
    4. Delete the file in Radarr yourself.
  - Expect:
    - The removal card says deleting is turned off; everyone asked is told it's deleted by hand.
    - The title still in Radarr with its file.
    - A Delete it yourself item naming the title and the Radarr it's in.
    - Once it's deleted, the removal closes.
  - Checked automatically: the live deleting turned off check.
- **Acting on one request**
  - Steps:
    1. In Requests, press Select Requests, then tick one Not in library row.
    2. Press Start removal in the toolbar, then start it.
  - Expect:
    - No buttons on rows or posters.
    - Left of Refresh: Approve, Deny, Start removal, plus what its page offers.
    - Those it doesn't allow are greyed out.
    - A removal vote starts, as for a title in the library.
  - Checked automatically: the web app request actions check.
- **Picking requests**
  - Steps:
    1. In Requests, press Select Requests, then tick three rows.
    2. Press Select All, then Unselect All.
    3. Press Stop Selecting.
  - Expect:
    - A box on each row, as in Sonarr; nothing below the list.
    - An action is live when any of the three allows it.
    - Select All picks every request the filter shows.
    - The boxes and actions go away after Stop Selecting.
  - Checked automatically: the web app request actions check.
- **Removing a title from search**
  - Steps:
    1. In the header search, type a title in Radarr nobody requested.
    2. Press Start removal on it.
  - Expect:
    - It's listed under In your library, not requested, with its poster.
    - Start removal opens its dialog for that title.
  - Checked automatically: the web app request actions check.
- **Long lists**
  - Steps:
    1. In Requests, scroll to the end of the list.
    2. Choose Movies in Filter.
    3. Press Select Requests, then Select All, then scroll to the end.
  - Expect:
    - One scroll with no pager, as Sonarr's series list.
    - The footer's totals count only movies; its colours match the labels.
    - Every movie ticked, at the end of the list too.
  - Checked automatically: the web app paging check.
- **Member page sections**
  - Steps:
    1. Open the page of a member with many requests.
    2. Make the window narrow, then phone-sized.
  - Expect:
    - Each heading says how many, such as Their requests (101).
    - Each section has Sonarr's pager across its full width, never squeezed.
    - No Requester column in their own requests.
  - Checked automatically: the web app paging check.
- **Onboard list**
  - Steps:
    1. In Members, press Onboard.
    2. Type part of a name in the box at the top.
    3. Tick someone, then press Set up.
  - Expect:
    - Everyone in the server who isn't a member, with joined date and roles.
    - The list narrows as you type.
    - A summary of what they'll get, then Confirm.
  - Checked automatically: the web app add member check.
- **Onboarding from the list**
  - Steps:
    1. In Onboard, tick someone, press Set up, then Confirm.
  - Expect:
    - Each person's progress, then who was added and who failed and why.
    - Their role, channel and panel in Discord.
  - Checked automatically: the web app add member check.
- **Picking members**
  - Steps:
    1. In Members, press Select Members, then tick a member.
    2. Press Suspend in the toolbar, then Unsuspend.
  - Expect:
    - Left of Onboard: Suspend, Unsuspend, Change access, Remove member.
    - Those no pick allows are greyed out.
    - The status changes each time.
  - Checked automatically: the web app add member check.
- **Onboarding from Members**
  - Steps:
    1. In Members, press Select Members, then tick people imported but not onboarded.
    2. Press Onboard, then Cancel.
  - Expect:
    - One window over the list, naming only those who can be onboarded.
    - What they get, then Confirm; no other pages.
  - Checked automatically: the web app add member check.
- **Acting from the web app**
  - Steps:
    1. As an admin in the web app, deny a pending request with a reason.
    2. Approve another request.
    3. Suspend a member, then unsuspend them.
    4. Start a removal, then drop it.
    5. Approve someone asking to join.
  - Expect:
    - Each one done as it is from Discord, its answer in the sidebar's messages.
    - The member's request messages and their channel's notices change the same way.
    - The admin channel's cards change too, naming you with (web app).
  - Checked automatically: the live portal actions check.
- **Header search**
  - Steps:
    1. On any page of the web app, press /.
    2. Type part of a request's title, then part of a member's name.
    3. Do it again in the dark theme.
  - Expect:
    - The search placed and styled like Sonarr's.
    - The request under Requests, and the member under Members.
    - Each one opens its page.
  - Checked automatically: the web app header search check.
- **Renamed members**
  - Steps:
    1. Change a test member's server display name in Discord.
    2. Open their page in the web app.
    3. Search for their old name, then their Discord ID.
    4. Change their Discord username.
  - Expect:
    - Their new name on their page and their request channel's description.
    - A Renamed line in History, and their Discord ID with a copy button.
    - The header search finds them by their old name and their Discord ID.
    - A new username renames their request channel and role to match.
  - Checked automatically: the live member renames check.
- **Project links**
  - Steps:
    1. In the web app, open System, then Status.
    2. Look at More Info.
  - Expect:
    - The home page and issue links open the Requestarr project in the Requestarr organization on GitHub.
  - Checked automatically: the web app project links check.
- **Access requests paused**
  - Steps:
    1. With a test account that isn't a member, open the welcome channel.
    2. Press Request access about fifteen times, until the channel disappears.
    3. Press Unblock on the admin channel's notice.
  - Expect:
    - The blocked channel's message is titled Access requests paused.
    - It says an admin can lift the pause.
    - The admin channel has a notice with Unblock.
    - Unblock brings the welcome channel back for that account.
  - Checked automatically: the live access requests check.
- **The QA checklist**
  - Steps:
    1. Open the QA checklist channel in the Requestarr QA group.
    2. Look at it as a member who isn't an admin.
  - Expect:
    - A summary card at the top, then a card for each thing to test.
    - Each card has its steps as a numbered list and what to expect as bullets.
    - Passes and Failing buttons on each card.
    - A member who isn't an admin doesn't see the group.
  - Checked automatically: the live checklist channel check.
- **Passing an item**
  - Steps:
    1. Press Passes on a card.
    2. Press it again.
  - Expect:
    - The card says who passed it and when.
    - The summary count goes up by one.
    - No "Something went wrong" message.
  - Checked automatically: the live passing check.
- **Failing an item**
  - Steps:
    1. Press Failing on a card.
    2. Pick the part of Requestarr and describe what went wrong.
    3. Do the same on two more cards, one after another.
  - Expect:
    - A form opens every time, never "You've sent a report just now".
    - Each card marked failing, with a link to its own bug report.
    - The summary says the checklist can't complete while one fails.
  - Checked automatically: the live failing check.
- **Passes carry over**
  - Steps:
    1. After the next promotion to QA, open the QA checklist channel.
  - Expect:
    - Every item you passed before still passed, with your name and when.
    - An item whose words changed starts again.
    - The summary says how many carried over and how many are new or changed.
  - Checked automatically: the live carry-over check.
- **Report a problem**
  - Steps:
    1. Open the bug reports channel in the Requestarr Users group.
    2. Press Report a problem and pick a part.
    3. Read the note that reports are public.
    4. Send a short test report.
  - Expect:
    - Your report's card, with the reports in the order they were sent.
    - The Report a problem message below them.
    - No reply pointing at a deleted message.
    - Once it's filed, a link to its issue in the Requestarr organization on GitHub.
  - Checked automatically: the live bug reports check.
- **Report limit**
  - Steps:
    1. As a member who isn't an admin, send a report.
    2. Press Report a problem again straight away.
  - Expect:
    - Requestarr asks you to wait.
    - No second card posted.
  - Checked automatically: the live report limit check.
- **Why a report isn't on GitHub**
  - Steps:
    1. Look at the card of a report you sent.
  - Expect:
    - Either the link to its GitHub issue, or the exact reason it isn't there yet.
    - For example, the server having no GitHub access key.
  - Checked automatically: the live bug reports check.
- **Only your items on QA**
  - Steps:
    1. Open the QA checklist channel on the QA server.
    2. Read a few cards.
  - Expect:
    - Only the items that need you, each saying why.
    - Steps as a numbered list and Expect as bullets, on their own lines.
    - The summary counting only those items.
    - Nothing from the automated checks.
  - Checked by the owner, needs human eyes: how the checklist cards read in the Discord app.
