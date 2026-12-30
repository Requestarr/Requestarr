# Running the beta

For the project owner: an always-on Requestarr for testers, on its own Discord server (Requestarr Beta). It uses **your production Sonarr and Radarr**: one library, so testers request from the titles you already have, and nothing downloads twice. It runs the published `beta` image, which only ever holds builds you passed in QA ([release flow](development.md#release-flow)).

It's one container, installed the way you'd install Sonarr or Radarr from a registry: the image from Docker Hub, then a name, a port, a folder, your time zone and the GitHub key for bug reports. No compose file, no other files, no shell. Everything else is set in its web app.

**Production's files are safe by default.** Requestarr deletes nothing in Sonarr or Radarr until you turn on **Delete files** (B.4). Until then a removal that's agreed only waits in the admin queue for you to delete it by hand.

**Titles Requestarr didn't add.** Your Sonarr and Radarr already hold titles added by hand or by the old Requestrr bot, and Requestrr may still add more. Requestarr shares the library with them: a request for one answers "already in the library" and adds nothing, Sonarr and Radarr's download events for them are ignored quietly, and a removal of one only starts from the admin panel's **Remove a title**.

Do the steps in order; each ends with what to check before going on.

## What you need

- Your Synology with **Container Manager** (DSM 7.2 or newer).
- Your production Sonarr and Radarr, and their API keys (each one's **Settings → General → API Key**).
- The Requestarr Beta Discord server, and a Discord application with a bot for it, set up as in [section 2](setup-guide.md#2-create-your-discord-bot) (Server Members Intent on, invited with the same permissions). You need its bot token, application ID and the server's ID.
- **A GitHub key for bug reports:** a fine-grained token with only Issues: read and write on Requestarr/Requestarr (GitHub: Settings, Developer settings, Fine-grained tokens). Beta files every report on GitHub with it; it goes on the container (B.2), never in the web app.
- **A folder for Requestarr's data.** In **File Station**, in the `docker` shared folder, create `requestarr-beta`. Its settings, database and backups live there, where you can see and back them up. Requestarr runs as its own user inside the container, not as you, so let it write there: right-click the folder, **Properties → Permission → Create**, user or group **Everyone**, tick **Read** and **Write**, apply to this folder, sub-folders and files, **Done**, **Save**.

## B.1 Download the image

The image is on Docker Hub, the registry Container Manager starts with.

1. **Container Manager → Registry.** If **Registry → Settings** has another registry in use, select **Docker Hub** and press **Use**.
2. Search for `requestarr/requestarr`, select it and press **Download**.
3. Choose the tag **`beta`** and **Apply**.

If the search finds nothing, use **Image → Add → Add from URL** with `requestarr/requestarr:beta` instead.

**Check:** **Image** lists `requestarr/requestarr` with the tag `beta`.

## B.2 Run it

In **Image**, select `requestarr/requestarr:beta` and press **Run**. Each screen:

1. **General settings:** **Container name** `requestarr-beta`. Tick **Enable auto-restart**. Leave the resources as they are. **Next.**
2. **Advanced settings:**
   - **Port settings:** the container's port `9797` (TCP) gets the local port **`19797`** (beta's: the standard 9797 with a 1 in front, so production keeps 9797). Remove any other ports listed.
   - **Volume settings:** **Add Folder**, choose `docker/requestarr-beta`, and mount it at **`/config`**, read and write.
   - **Environment:** add the variable **`TZ`** with your time zone, for example `Europe/London` ([the list](https://en.wikipedia.org/wiki/List_of_tz_database_time_zones)). Also add **`REQUESTARR_GITHUB_ISSUES_TOKEN`** with the GitHub key for bug reports (a fine-grained token with only Issues: read and write on Requestarr/Requestarr), so beta's reports reach GitHub; it's never set in the web app. Cast from The Movie Database needs nothing: the image has Requestarr's own key built in ([4.6](setup-guide.md#46-cast-from-the-movie-database-optional) says how to use yours instead).
   - Leave the network as **bridge**. **Next.**
3. **Summary:** tick **Run this container after the wizard is finished**, then **Done**.

**Check:** **Container** shows `requestarr-beta` running, and its **Log** (Details, then Log) ends with "Application started". If the log says access to a path under `/config` is denied, the folder's permission (What you need) is missing: add it, then start the container again.

## B.3 The first-run setup

Open `http://<your server's address>:19797`. A new install opens its first-run setup:

1. **Your sign-in.** Choose **Forms (login page)**, keep **Authentication Required** on **Enabled** (beta requires sign-in for every address, so it needs no allowed hosts), and choose a username and password. Save, then sign in. If you forget them, see [Can't sign in](setup-guide.md#36-cant-sign-in); the container is `requestarr-beta`.
2. **The Discord bot.** Paste the beta bot's token and **Save**: that's all you type. Requestarr reads the bot's application from Discord and shows its name and picture. Press **Add the bot to your Discord server**, pick the Requestarr Beta server on Discord's page, and come back: the setup notices the bot joined on its own (no refresh) and makes the **Requestarr Admin** role there. If the bot is already in several servers, pick the one from the list instead. Then tick who else is an admin and **Save**; Requestarr gives them the role in Discord, and the server's owner is always one. There's no Production or Beta to choose: the beta image says it's beta, which gives the web app the BETA strip and beta's icons, keeps every "what's new" post for good, and names Requestarr's connection in Sonarr and Radarr for beta.
3. **Production's Sonarr.** You can **Skip for now** and add Sonarr and Radarr later on the Connections page. Otherwise press the **+** card and choose **Sonarr**: a name (`Sonarr`), its **Address** as the Synology reaches it (`http://<your server's address>:8989`, the server's own IP address: inside Requestarr's container, localhost and network names may not work), its API key. The quality profile starts on **Any** and the root folder on the only one there is; change them if you like, press **Test** (a green check when it passes), and **Save**.

The setup then says Requestarr is ready. Finish under **Settings → Connections**, which holds what Requestarr connects to as cards, the way Sonarr's Indexers page does: **Discord**, **Media managers** (Sonarr and Radarr), **Media servers** (Plex) and **Subtitles** (Bazarr), with **Options** below. Press a card to change it; the **+** card in Media managers adds a Sonarr or Radarr.

- **Media managers, the + card, Radarr:** production's Radarr the same way (and Sonarr, if you skipped it in the setup) (`http://<your server's address>:7878`, its key, the root folder your movies are in, **Test**, **Save**).
- **Options:** **Requestarr's address for media managers** starts filled in from the address your browser used (`http://<your server's address>:19797`); check it, press **Test** beside it to see which of your media managers reach it, then **Save Changes** in the toolbar. Each Sonarr and Radarr card then says **Updates: right away**; one that can't reach the address says it's checked on a timer instead, and why.

Every change is recorded on **Settings → Changes**. Keys and tokens are kept in Requestarr's own database; a saved token shows only its last four characters. The beta server's card in **Settings → Connections** says, read-only, **Beta server: set by the beta image**.

**A beta set up before the beta image said so** (one set to **Beta** by hand) keeps working. Update it once (B.6); the image then says it's beta, and the saved choice is dropped.

**Check:** the web app shows the BETA strip; **Settings → Connections** shows both Sonarr and Radarr cards Connected (**Test All Connections** tests them again and shows the result on their cards); **System → Status** has no Discord, Sonarr, Radarr or webhook warnings; and in Sonarr and Radarr, **Settings → Connect** lists **Requestarr Beta (availability)**. Requestarr adds that connection itself, named for beta so it can be told apart from production's Requestarr later. Its **Test** passes.

## B.4 Delete files, and why it starts off

**Settings → Requests → Delete files in Sonarr and Radarr** decides whether Requestarr may delete anything in your Sonarr and Radarr: a removal vote that passes, **Force removal**, **Delete** on a request's card, and **Remove a title**. It starts **off**, because beta runs new code against your real library, and a beta bug must never delete production's files.

While it's off, a removal still runs as usual: the requester is asked, the vote is held and closed, the outcome is recorded and everyone who was asked is told. Then, instead of deleting, it puts **Delete it yourself** in the admin queue (`/admin requests`, and the web app's **Queue**), with the title and the Sonarr or Radarr it's in. Delete it there yourself, then press **I deleted it**: its requests close and everyone is told. **Drop removal** keeps it after all. Every card that starts a removal says deleting is turned off on this server.

Turn it on once you trust removals on beta. The change is recorded on **Settings → Changes**.

**Check:** **Settings → Requests** shows **Delete files in media managers** off.

## B.5 Check Requestarr in Discord

**Check:**

- In the Requestarr Beta server: the bot is online, `#requestarr-admin` (in the Requestarr Admin group) has the admin panel at the bottom, and `#requestarr-welcome` (in the Requestarr Info group, with `#requestarr-announcements` and `#requestarr-feed`) shows the welcome message with **Request access**.
- `#requestarr-admin-updates` shows "what's new" for every build, and `#requestarr-announcements` the members' part. On beta these posts stay for good.

Then add yourself and the testers from the admin panel's member picker ([5.5 of the setup guide](setup-guide.md#55-add-your-first-user)), once they've joined the Requestarr Beta server.

## After installing, check

These need the beta server, so they aren't on the QA checklist. Check them once beta runs, and the update after its next build:

- **The image:** Container Manager found and downloaded `requestarr/requestarr:beta` from Docker Hub (B.1), or **Add from URL** did.
- **The folder's permission is enough:** the container's log ends with "Application started", with no access denied under `/config` (B.2).
- **The web app** on port 19797 shows the BETA strip (B.3).
- **The connection in production:** production's Sonarr and Radarr list **Requestarr Beta (availability)** under **Settings → Connect**, and its **Test** passes (B.3).
- **The GitHub key reaches beta:** a report sent with **Report a problem** gets a card with its GitHub link (the key set on the container in B.2).
- **Updates:** when the next build reaches beta, Portainer's **Recreate** with **Re-pull image**, or in Container Manager downloading the `beta` tag again and **Action → Reset**, brings `requestarr-beta` up on the new build with its settings and data (B.6).
- **Skipping Sonarr or Radarr** (on a fresh install, if you try it): **Skip for now** in the setup's third step finishes the setup, and **Settings → Connections** shows only the **+** card under Media managers.

## B.6 Updating

Once a build has been on beta for a day, `#requestarr-admin` gets a message that it's out, and **System → Updates** lists what it changes. If the message says **Before you upgrade**, do that first. Update by hand:

**With Portainer,** the easy way if you run it. It works on a container made in Container Manager too:

1. **Containers**: open `requestarr-beta`. If it isn't listed, set **Items per page** to **All**.
2. **Recreate**, turn on **Re-pull image**, then **Recreate**.

It downloads the newest beta and makes the container again with the same name, port, folder and variables.

**With Container Manager:** it shows **Update available** only for images with the tag `latest`, so never for the beta. **Reset** keeps the container's settings; **Run** starts from blank ones, so don't use Run to update.

1. **Registry**: search for `requestarr/requestarr`, select it and press **Download**. Choose the tag **`beta`** and **Apply**. The new download takes the old image's place.
2. **Image**: wait until `requestarr/requestarr` with the tag `beta` has finished downloading.
3. **Container**: open `requestarr-beta`'s **Details** and check that the folder `docker/requestarr-beta` is mounted at `/config`: that folder is your data. Then **Action → Stop**.
4. **Action → Reset**, and confirm. Container Manager makes the container again from the new image with the same settings: name, port, folder, time zone and key. Your data is in the `docker/requestarr-beta` folder, so it stays.
5. **Action → Start**, if it isn't running already.

**Check:** **System → Status** shows the new build's number, and `#requestarr-admin-updates` gets its "what's new".

**If it still shows the old number,** make the container again yourself. The folder keeps all the data:

1. **Container**: open `requestarr-beta`'s **Details** and copy the value of `REQUESTARR_GITHUB_ISSUES_TOKEN`.
2. **Action → Stop**, then **Action → Delete**.
3. **Image**: select `requestarr/requestarr` with the tag `beta`, press **Run**, and fill in the screens as in B.2:
   - **Container name** `requestarr-beta`, **Enable auto-restart** ticked
   - local port `19797` for the container's `9797`
   - folder `docker/requestarr-beta` at `/config`, read and write
   - `TZ` with your time zone, and `REQUESTARR_GITHUB_ISSUES_TOKEN` with the value you copied

**Production** will run the tag `latest`, so there **Image** shows **Update available**, and **Update** is all it takes.

**Before it changes anything, Requestarr backs up its data.** When it starts on a newer build than the one that last ran, it takes a backup first; the web app lists it under **System → Backup** as an **Update** backup.

**When a build needs a change to how the container runs** (a new port or folder), its "what's new" in `#requestarr-admin-updates` says so in plain words, and one that needs a new compose file is also told in `#requestarr-admin`. Container Manager can't change those on a container that exists, so make it again as above, with the change.

Each build sent to the beta has its own number, counting every build: 0.7.0005 is the fifth. A release is that same build, with the same number, so what production runs is exactly what the beta testers ran.

## B.7 Going to a specific build

Docker Hub has only the newest beta. GitHub's registry keeps every beta build under a tag of its own: its number, then `-beta`. No login is needed. A number without `-beta`, and `latest`, are production's.

To run one particular build, for example to skip a bad one: **Image → Add → Add from URL**, with that build's address, for example `ghcr.io/requestarr/requestarr:0.7.0050-beta`. Then in **Container**, copy the value of `REQUESTARR_GITHUB_ISSUES_TOKEN` from `requestarr-beta`'s **Details** (GitHub shows a key only once), stop it, **Action → Delete** it, and **Run** `ghcr.io/requestarr/requestarr:0.7.0050-beta` as in B.2, with the same name, port, folder, time zone and key. It stays on that build until you run `requestarr/requestarr:beta` again the same way. The oldest build there is `0.7.0045-beta`.

**Check:** **System → Status** shows that build's number.

## B.8 Rolling back

Going back means the older build **and** the data from before the update, because a newer build may have changed the database in ways an older one can't read:

1. Run the older build (B.7).
2. In the web app, **System → Backup**: on the **Update** backup taken just before you moved past this build (the one from when the next build first started; the newest one if you went back one build), press **Restore**. Requestarr restarts on that data.

Anything done since that update (new requests, votes) is lost with the restore.

If an older build starts on a newer database without the restore, Requestarr keeps running, and **System → Status** and its log say, in plain words, that the database was last used by a newer Requestarr and to restore the Update backup from before that update.

**Check:** **System → Status** shows the older number and no database warning.

## B.9 With a compose file instead

If you'd rather keep the container's settings in a file, [`deploy/beta/compose.yaml`](../deploy/beta/compose.yaml) runs the same container: **Container Manager → Project → Create**, name `requestarr-beta`, a path for the project (for example `/docker/requestarr-beta-project`), **Create docker-compose.yml**, paste the whole file and fill in its values block (port, time zone, and the data folder made in What you need, with its permission), then **Next** and **Done**. Then the first-run setup (B.3) as above. To update, use Portainer (B.6), or download the `beta` tag again (B.6, Container Manager's steps 1 and 2), then the project's **Action → Build** starts it. For a specific build, put its address, such as `ghcr.io/requestarr/requestarr:0.7.0050-beta`, on the `image:` line, then **Action → Build**.

## Taking the beta down

**Container Manager → Container → `requestarr-beta` → Action → Stop** stops it and keeps everything. **Delete** removes the container; Requestarr's data stays in `docker/requestarr-beta` until you delete that folder too. Your Sonarr and Radarr keep everything; remove the **Requestarr Beta (availability)** connection from each if you won't run beta again.

## Earlier beta setups

The first beta folder (with its own Sonarr and Radarr, `-beta` media folders and `update.sh`) is retired: beta now shares production's Sonarr and Radarr. No beta server ran it, so there's nothing to move.
