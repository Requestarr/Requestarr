# Admin guide

Most tasks work in both places:

| Place | Who |
|---|---|
| `#requestarr-admin` in Discord | The admin panel, `/admin` and request cards |
| The web app, `http://<server address>:9797` | Everything in Discord, plus settings |

Members use only Discord.

## Requests

### Answer a request

1. Press **Pending queue** on the admin panel, or type `/admin requests`.
2. Press a button on the card:

   | Button | Effect |
   |---|---|
   | **Approve** | Adds the title to its app and starts a search |
   | **Deny** | Refuses it. The member sees the reason, if you give one |
   | **Already available** | Closes it as ready |
   | **Skip** | Leaves it waiting |

### Cancel a request

1. Open the request's card, or its page in the web app.
2. Press **Cancel request**.

**Result:** the app stops searching. No files are deleted.

### Fix a stuck or failed download

1. Open its card from **Pending queue**. The card says what went wrong, and for which episodes or albums.
2. Press **Search again** for another release, or **Try adding again** if the title never reached the app.

### Switch a show between Dub and Sub

1. Open the show's request card and press **Switch to Dub** or **Switch to Sub**.
2. To replace episodes already downloaded, search for the show in Sonarr.

## Members

### Add a member

See [Add a member](setup-guide.md#5-add-a-member).

### Answer a request to join

1. Open the card in `#requestarr-admin`.
2. Press **Approve…**, set their access, and press **Add with this access**. To refuse, press **Deny**.

**Result:** the bot sends them a private message. After a denial they can ask again in 7 days.

### Change access or limits

1. Type `/admin user` and pick the member, or open their page under **Members**.
2. Change a menu:

   | Control | Effect |
   |---|---|
   | **Movies access**, **TV access**, **Music access** | **off**, **needs approval** or **auto-approve** |
   | **Limits, their requests…** | Requests allowed in a number of days, for each type. `0` removes the limit. |

### Suspend, restore or remove a member

Open their card and press the button.

| Button | Their channel | Their Plex access | Undo |
|---|---|---|---|
| **Suspend** | Read-only | Removed | **Unsuspend** |
| **Remove** | Archived | Removed | **Add to Requestarr** |

"Plex access" means what Requestarr shared. Libraries you shared yourself stay.

A member who leaves the Discord server is suspended automatically. If they come back, press **Unsuspend**.

### Unblock someone

People who press the welcome button too often are blocked ([limits](reference.md#limits-and-timers)).

1. Open the notice in `#requestarr-admin`, or the person's card.
2. Press **Unblock**.

### Make someone an admin

1. In Discord, give them the **Requestarr Admin** role.
2. If they don't have **Manage Server**, let them see `/admin`:
   1. Open **Server Settings → Integrations**, pick the bot and press **Manage**.
   2. Under **Commands**, pick `/admin`.
   3. Under **Roles & Members**, add **Requestarr Admin** and allow it.
   4. Under **Channels**, turn off **All Channels** and allow `#requestarr-admin`.

The server's owner is always an admin. To use another role, set **Admin role ID** in the Discord server's window (**Show Advanced**).

> **Anyone who can manage roles in your server can give out this role.**

## Plex

### Give a member Plex access

| If | Do this |
|---|---|
| They pressed **Link Plex** | Press **Approve Plex link** on the card |
| You're linking them yourself | Open their card, press **Link Plex…**, then pick an account or **Invite someone new…** |

**Result:** Plex sends them an invite. When they accept, Requestarr posts the Plex setup steps in their channel. Someone you're already connected to in Plex has the libraries at once.

Shared libraries follow the member's access. Turning music off, for example, unshares the music library.

### Change or unlink a Plex account

1. Open **Members → Plex users**.
2. Press **Change** or **Unlink**.

| Unlinking | Effect |
|---|---|
| Someone Requestarr invited | They lose access |
| Someone you already shared with | They keep the libraries they had before |

### Allow or stop downloads

1. Open **Members → Plex users**.
2. Use the switch in **Downloads**, or press **Turn off for everyone**.

Plex keeps one setting per person for all your servers. Most people also need their own Plex Pass to download.

### Fix titles that are wrong in Plex

Requestarr compares your apps with Plex once a day.

1. Open **Requests → Library repair**.
2. Press a row to see what's wrong, what your app says and what Plex says.
3. Press a button:

   | Button | Effect |
   |---|---|
   | **Fix** | Corrects Plex as the row describes |
   | **Fix all** | Fixes every row Requestarr is sure about |
   | **Change Plex** | Uses your app's answer when Requestarr can't tell which is right |
   | **Ignore** | Hides the row. Find it with the **Ignored** filter |
   | **Check now** | Compares again |

Library repair never changes or deletes a file. A row with the wrong file has no **Fix**. Use `/replace` on that title.

Requested titles are fixed automatically when their files match your app.

To fix one title, press **Fix in Plex** on its page. Messages: [Plex messages](troubleshooting.md#plex-messages).

## Removing titles

### Turn on deleting

Off by default. While it's off, an approved removal waits in the queue for you to delete by hand.

1. Open **Settings → Requests**.
2. Turn on **Delete files in media managers** and save.

### Remove a title

1. Press **Remove a title** on the admin panel, or open the title's page in the web app.
2. Pick the whole title, or seasons or albums.
3. Press a button:

   | Button | Effect |
   |---|---|
   | **Start removal** | Asks the person who requested it, then everyone who can watch it |
   | **Force: delete now** | Deletes it without asking members |

**How a removal is decided:**

| Stage | Time | Outcome |
|---|---|---|
| Requester is asked | 7 days, reminder on day 5 | **No** sends it to you to decide. No answer counts as yes. |
| Members vote | 7 days | One **Keep it** keeps the title |

If nobody requested the title, it goes straight to the vote.

**What is deleted:**

| Removal | Effect |
|---|---|
| Whole title | Files and the title in its app. Not added to the exclusion list, so it can be requested again. |
| Seasons or albums | Their files. The app stops monitoring them. |

### Finish a removal by hand

1. Delete the title in the app the card names.
2. Press **I deleted it**.

### Stop a removal

Press **Drop removal** on its card.

## Outages

| Time without a connection | What happens |
|---|---|
| 3 minutes | An alert is pinned in `#requestarr-admin`. New requests of that type pause. |
| 30 minutes | The alert gets **Announce to users** |
| Connected again | The alert is removed. Members are told only if you announced it. |

If the bot itself is disconnected for 10 minutes, Requestarr restarts to reconnect it.

Past outages: **System → Outages**.

## Maintenance

### Update

1. Read the message in `#requestarr-admin`, or **System → Updates**. If it says **Before you upgrade**, do that first.
2. If it says the version needs a new compose file, copy your port, folder and time zone into the new one.
3. Update the container:

   ```bash
   docker compose pull
   docker compose up -d
   ```

   In another Docker app, pull the image and recreate the container.

**Result:** **System → Status** shows the new version. Requestarr backs up its data before the new version changes it.

Requestarr doesn't update itself. Tools such as [Portainer](https://docs.portainer.io/user/docker/stacks/webhooks) can. They don't wait for **Before you upgrade** steps.

To stop update messages, turn off **Tell me about new versions** in **Settings → General**.

### Go back to an older version

1. In `compose.yaml`, replace `latest` with the older version's number.
2. Run `docker compose up -d`.
3. Open **System → Backup**. Backups are named after the version they were made for. Find the oldest one with a higher number than the version you're now running.
4. Press its restore icon, then **Restore**.

**Result:** you're on the older version with its data. Everything since that update is lost.

To update again, change the number back to `latest`.

### Reset the web app's sign-in

> **The web app is open to your whole network from step 2 until you save the new sign-in.**

1. Set the sign-in to none. This also saves a copy of the settings file.

   ```bash
   docker compose exec requestarr sed '-i.copy' 's/AuthenticationMethod>.*</AuthenticationMethod>None</' /config/config.xml
   ```

   In another Docker app, run the part from `sed` on in the container's console.

2. Restart the container:

   ```bash
   docker compose restart
   ```

3. Open the web app. Set **Authentication Method** to **Forms (Login Page)**, enter a username and a new password, and press **Save**.

If the container won't start, edit `config/config.xml` by hand: set `<AuthenticationMethod>None</AuthenticationMethod>`, then start the container.

If `compose.yaml` sets `REQUESTARR__AUTH__METHOD` or `REQUESTARR__AUTH__ENABLED`, first remove them and run `docker compose up -d`.

### Change the bot's picture and banner

Open **Settings → Connections**, press the Discord server's card, and find **Bot picture and banner**.

| Setting | Effect |
|---|---|
| **Keep the picture and banner up to date** | Off: Requestarr never changes them |
| **Replace ones chosen by hand** | On: Requestarr's always replace yours |

### Report a problem

1. In `#requestarr-bug-reports`, press **Report a problem** and fill in the form. It's posted in that channel only.
2. To send it to Requestarr's developers, press **Open it on GitHub** on the report, check it, and submit it.

GitHub issues are public and need a GitHub account.
