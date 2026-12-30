# Requestarr setup guide

From nothing to members requesting in Discord. Do sections 1 to 5 in order; 6 to 8 are optional.

This guide is for the released version. The beta installs the same way, with a few differences: read [3.7](#37-trying-the-beta) first. Version 1.0 is the first release; until it's out, there is only the beta.

## 1. Before you start

You need:

- A Discord server where you are the owner or have Manage Server.
- Docker with Docker Compose, on the machine that will run Requestarr.
- At least one of Sonarr 4, Radarr 5 or Lidarr 2, or later, reachable from that machine.
- Optional: Plex, to share your libraries with members, and Bazarr 1.5.3 or later, for subtitles.

## 2. Create your Discord bot

Every Requestarr install uses its own bot. Discord's own reference is https://discord.com/developers/docs/quick-start/getting-started.

1. Open https://discord.com/developers/applications and choose **New Application**. Name it, for example "Requestarr".
2. **General Information:** an icon and description are optional. Leave Interactions Endpoint URL, Linked Roles, Terms of Service and Privacy Policy empty.
3. **Installation:** set Installation Contexts to **Guild Install** only, set **Install Link** to **None**, and save.
   Do this before step 4. Discord refuses to make a bot private while an install link is set ("Private application cannot have a default authorization link").
4. **Bot:**
   - Set the bot's username. Leave its icon and banner empty: Requestarr sets them itself (5.13).
   - Turn **Public Bot** off, so nobody else can add your bot.
   - Under Privileged Gateway Intents, turn **Server Members Intent** on. Leave Presence and Message Content off.
   - Ignore the Bot Permissions grid on this page. It saves nothing.
   - Save.
5. **OAuth2 → URL Generator:**
   - Scopes: tick `bot` and `applications.commands`.
   - Permissions: tick Manage Roles, Manage Channels, View Channels, Send Messages, Embed Links, Read Message History and Pin Messages.
   - Integration Type: **Guild Install**.

   The generated link ends with `permissions=2251800082205712&integration_type=0&scope=bot+applications.commands`.
6. Open the generated link, pick your server, and authorize. The bot shows as offline until Requestarr runs.
7. **Bot → Reset Token**, and copy the token. You paste it in Requestarr's first-run setup (3.2). Never paste it into chat, issues or screenshots. If you lose it, reset it again.
8. In your server, open **Server Settings → Roles** and keep the bot's role above any roles it should manage.

Don't verify a self-hosted bot. Verification is only for bots in 100 or more servers, and it permanently locks the name and owner.

<a id="3-install-requestarr-docker-compose"></a>

## 3. Install Requestarr

The image is `requestarr/requestarr` on [Docker Hub](https://hub.docker.com/r/requestarr/requestarr), for x86-64 and ARM. To build it yourself, see the [developer guide](development.md#local-build).

<a id="31-build-the-image"></a><a id="32-create-an-install-folder"></a><a id="34-check-that-it-is-healthy"></a>

### 3.1 Start it

1. Make an empty folder named `requestarr`, and save this in it as `compose.yaml`:

   ```yaml
   services:
     requestarr:
       image: requestarr/requestarr:latest
       container_name: requestarr
       environment:
         TZ: Etc/UTC
       volumes:
         - ./config:/config
       ports:
         - "9797:9797"
       restart: unless-stopped
   ```

2. Change `Etc/UTC` to [your time zone](https://en.wikipedia.org/wiki/List_of_tz_database_time_zones), for example `Europe/London`.
3. **On Linux only:** open a terminal in the folder, make the data folder, and let Requestarr write to it. It runs as user 1654.

   ```bash
   mkdir config
   sudo chown 1654:1654 config
   ```

4. In a terminal in the folder, start it:

   ```bash
   docker compose up -d
   ```

5. After about 30 seconds, check it. **STATUS** should say `(healthy)`:

   ```bash
   docker compose ps
   ```

Everything Requestarr keeps, its settings, database and backups, is in the `config` folder.

#### Using something else?

Portainer, Synology Container Manager, Unraid and other Docker apps run Requestarr too. This is what yours needs:

| | |
|---|---|
| **Image** | `requestarr/requestarr` |
| **Tag** | `latest`, or `beta` for the beta |
| **Port** | `9797` in the container, on any free port of your server |
| **Folder** | an empty one of its own, mounted at `/config`. User 1654 must be able to write to it. |
| **Variable** | `TZ`, with your time zone |

Then go on with 3.2.

<a id="33-first-start"></a>

### 3.2 The first-run setup

Open Requestarr at your server's address and port 9797, for example `http://192.168.1.10:9797`. A new install opens its setup:

1. **Your sign-in.**
   - **Authentication Method:** **Forms (Login Page)**.
   - **Authentication Required:** leave it on **Enabled**.
   - Choose a username and password, and press **Save**. Requestarr asks for them the next time you open it.
2. **The Discord bot.**
   - Paste the bot's token (section 2, step 7) and press **Save**. Its name and picture appear.
   - If it isn't in your server yet, press **Add the bot to your Discord server** and pick the server. The page notices by itself.
   - Tick who else is an admin, and save. The server's owner always is one.
3. **Media manager.** Press the **+** card and add a Sonarr, Radarr or Lidarr ([4.1](#41-add-a-connection)), or **Skip for now**.

Moving from Requestrr? The setup links to the import when it's done (5.15).

<a id="35-open-the-web-portal"></a>

### 3.3 The web app

Only admins use it. Members never sign in; they use Discord.

- **Requests:** every request. Open one to approve, deny, cancel, add seasons or remove it. Below it: **Not requested** (what's in your libraries that nobody asked for) and, while a media server is connected, **Library repair** ([4.14](#414-library-repair)).
- **Members:** every member. Add, suspend or remove them, and change their access and limits.
- **Activity:** the **Queue** of what waits on you, access requests, and **History**, which records everything done, settings changes included.
- **Settings:** Connections, Requests, Series Fixes, Import from Requestrr, General and UI.
- **System:** Status, Outages, Tasks, Backup, Updates, Events and Log Files.

Press `/` to search requests and members. What you do here shows in Discord as if you had done it there.

History is kept for 1 year. Change that under **Settings → Requests**, **Keep the audit log for**.

<a id="36-updating"></a>

### 3.4 Updating

Once a version has been out for a day, `#requestarr-admin` gets a message that it's out, and **System → Updates** lists what it changes.

- If the message says **Before you upgrade**, do that first.
- If it says the version needs a new compose file, open its link and put your own port, folder and time zone in that file.
- To stop these messages, turn off **Tell me about new versions** in **Settings → General**. Requestarr reads this from GitHub once a day and sends nothing about your server.

**With Docker Compose,** in the folder with `compose.yaml`:

```bash
docker compose pull
docker compose up -d
```

**With anything else:** pull the image again and recreate the container, the way your Docker app does it.

Your settings and data stay in the `config` folder, and Requestarr backs them up before a newer version changes anything.

**Check:** **System → Status** shows the new version, and `#requestarr-admin-updates` gets its "what's new".

**By itself:** Requestarr doesn't update itself. Tools such as [Portainer](https://docs.portainer.io/user/docker/stacks/webhooks) can do it for you. An update can then come at any time, and one that says **Before you upgrade** won't wait for you.

### 3.5 Going back to an older version

An older version can't always read a newer one's data, so go back to the backup from before the update too:

1. In `compose.yaml`, change `latest` to the older version's number, then run `docker compose up -d`.
2. In the web app, open **System → Backup**. Each update makes a backup first, named after the version it updated to. Press the restore icon beside the oldest one with a newer number than the version you're going back to, then **Restore**.

Anything done since that update is lost. Requestarr stays on that version until you change the number back to `latest`.

### 3.6 Can't sign in

If you forgot the web app's username or password, choose new ones. Requests, members and settings are kept.

1. In the folder with `compose.yaml`, stop Requestarr: `docker compose stop`.
2. Open its data folder, `config`.
3. Make a copy of `config.xml`. Then open `config.xml` in a text editor and change this line to say `None`:

   ```xml
   <AuthenticationMethod>None</AuthenticationMethod>
   ```

4. Start Requestarr: `docker compose start`.
5. Open the web app right away. Set **Authentication Method** to **Forms (Login Page)**, enter a username, type a new password over the old one, confirm it, and press **Save**.

**Until you press Save, the web app is open to anyone on your network.**

**Can't open or save the file?** Leave Requestarr running and do this instead of steps 1 to 4. It makes the copy too.

```bash
docker compose exec requestarr sed '-i.copy' 's/AuthenticationMethod>.*</AuthenticationMethod>None</' /config/config.xml
docker compose restart
```

In another Docker app, run the first line from `sed` on in the container's console, then restart the container.

**If your sign-in is set outside the web app,** the steps above don't change it:

- **A provisioning file:** change `REQUESTARR_ADMIN_PASSWORD` in `secrets.env`, then run `docker compose up -d --force-recreate` ([10.2](#102-how-the-file-works)).
- **Environment variables:** remove `REQUESTARR__AUTH__METHOD` and `REQUESTARR__AUTH__ENABLED` from `compose.yaml` and run `docker compose up -d`. Then do the steps above.

### 3.7 Trying the beta

The beta gets each new version first. Things can break in it, so run it beside your released Requestarr, not instead of it. It needs its own Discord server, bot, folder, name and port.

1. Make a second Discord server and a second bot (section 2). Two Requestarrs can't share a bot.
2. Make an empty folder named `requestarr-beta`, and save this in it as `compose.yaml`:

   ```yaml
   name: requestarr-beta

   services:
     requestarr:
       image: requestarr/requestarr:beta
       container_name: requestarr-beta
       environment:
         TZ: Etc/UTC
       volumes:
         - ./config:/config
       ports:
         - "9798:9797"
       restart: unless-stopped
   ```

3. Do 3.1 from step 2 on, in this folder. Then do 3.2 and the rest of this guide, with port 9798 instead of 9797.

The beta's logo says BETA, so you can tell the two apart.

**Your library.** The beta can use the same Sonarr, Radarr and Lidarr as your released Requestarr. Its connection there is named "Requestarr Beta (availability)". Leave **Delete files in media managers** off ([5.9](#59-removing-titles)), as it is on every new install: then removing a title in the beta deletes no files. `/replace`, and switching an artist to a lower quality, still delete the files they replace.

**What's separate.** Requests, members and limits on one aren't known to the other.

**Found a problem?** Report it ([5.14](#514-bug-reports)).

**Updating** is the same as in 3.4, in the beta's folder.

**A certain build.** Docker Hub has only the newest beta. GitHub's registry has each one by its number:

1. In `compose.yaml`, change the image to that build, for example `ghcr.io/requestarr/requestarr:0.7.0067-beta`.
2. Run `docker compose up -d`.
3. If it's older than the one you had, restore the backup too (3.5, step 2).

It stays on that build until you change the image back to `requestarr/requestarr:beta`.

**Leaving the beta:**

1. In the beta's folder, run `docker compose down`, then delete the folder.
2. In each app it used, open **Settings → Connect** and delete "Requestarr Beta (availability)".

**To keep the beta's data in the released version:**

1. Wait until the released version's number is the same as the beta's or higher.
2. If you run the released version too, take that one down first: do **Leaving the beta** for it, where the connection is "Requestarr (availability)".
3. In the beta's `compose.yaml`, change `beta` to `latest`, then run `docker compose up -d`.

## 4. Connect Sonarr and Radarr

Movies go to Radarr and TV to Sonarr. Lidarr has its own section (7).

<a id="41-api-keys"></a>

### 4.1 Add a connection

1. In Sonarr or Radarr, open **Settings → General** and copy the **API Key**.
2. In Requestarr, open **Settings → Connections** and press the **+** card under **Media managers**. Choose the app.
3. Fill in its **Address**, for example `http://192.168.1.10:8989`. Use the server's IP address. `localhost` won't work: inside Requestarr's container it means Requestarr itself.
4. Paste the **API key**. The quality profiles and root folders load by themselves.
5. Pick the **Quality profile** and **Root folder**, press **Test**, then **Save**.

Then, once for all of them, under **Options** on the same page:

6. Check **Requestarr's address for media managers**. It starts as the address your browser used, for example `http://192.168.1.10:9797`.
7. Press **Test** beside it, then **Save Changes**.

Each card then says **Updates: right away**. One that can't reach that address is checked on a timer instead, and says so.

### 4.2 Connection settings

| Setting | What it does |
|---|---|
| **Name** | What admins see. No two share one. |
| **Address**, **API key** | How Requestarr reaches the app. |
| **Address for links** (Show Advanced) | The address you open the app at yourself, for **Open in Sonarr** and similar links. Leave it empty when it's the same. |
| **Quality profile**, **Root folder** | What new requests are added with. |
| **Series type for new shows** (Sonarr) | Standard fits most shows. Anime is detected for you. |
| **What this Sonarr is for** (or Radarr, Lidarr) | Shown once you have more than one ([4.4](#44-which-instance-a-request-goes-to)). |
| **Default access for new members** | Approved automatically, Needs approval or Off. |
| **Default language** (Sonarr) | Dub or Sub, for anime ([4.7](#47-anime-sub-or-dub)). |
| **Apply series fixes** | [4.8](#48-series-fixes) |
| **Upgrades** | [4.10](#410-upgrades) |
| **Default version**, **Extended episodes** | [4.11](#411-movie-and-show-versions) |

Requestarr checks each connection on every start. A problem shows under **System → Status**, with its cause.

### 4.3 Several instances of one type

Add as many as you need, each with its own card. Common setups:

- a separate Sonarr for anime ([4.7](#47-anime-sub-or-dub))
- a separate Radarr for special editions ([4.11](#411-movie-and-show-versions))

<a id="44-which-instance-a-users-requests-go-to"></a>

### 4.4 Which instance a request goes to

It depends on what is asked for, never on who asks. Members never pick or see the instance.

| What it's for | Takes |
|---|---|
| **All other shows**, **All other movies**, **All other music** | Everything no other instance is for. |
| **Anime** (Sonarr) | Shows whose genres say anime. Without one, they go to All other shows. |
| **Special editions** (Sonarr, Radarr) | Versions kept apart from the standard copy ([4.11](#411-movie-and-show-versions)). |
| **Nothing yet** | No new requests. |

One instance per purpose: choosing one another instance has moves it here.

If you turn off or delete the instance for all other shows, movies or music, those requests are paused and members are told. The **Queue** lists it until another takes over.

### 4.5 What happens to a request

1. The member types `/request` in their channel, picks a type, and enters a title or an ID, such as `tmdb:603` or `tvdb:12345`.
2. They pick a result and see its card: poster, details, and whether it's already there or already requested.
3. **TV:** **All seasons** (new ones too), or **Choose seasons**. **Music:** all albums, or chosen ones (section 7).
4. What happens next depends on their access:
   - **off:** refused
   - **needs approval:** a card with **Approve** and **Deny** appears in `#requestarr-admin`
   - **auto-approve:** sent straight away
5. Requestarr adds the title to the app, monitored, and starts a search.
6. The member's message follows the download (4.9). Each change posts it again at the bottom of their channel, with a ping.

Good to know:

- Someone who asks for a title already requested can **follow** it, and is told when it's ready too. Following never counts toward a limit.
- **Add seasons** on a TV request adds more at any time, without approval.
- A title already in the library ends as 🎉 **Already available**.
- Limits (5.6) count over a rolling window. Someone at theirs is told when the next request frees up.

### 4.6 Cast from The Movie Database (optional)

Cards show the top three cast and episode counts from The Movie Database. The published image has Requestarr's own key built in, so there's nothing to set.

To use your own key:

1. Create an account at themoviedb.org, then open **Settings → API** and request a developer key (personal use is free).
2. Add it to `compose.yaml` under `environment:`, as `REQUESTARR_TMDB_API_KEY: your-key`.
3. Run `docker compose up -d`.

If the key stops working, **System → Status** says so, and results show the genre instead of the cast. The key is never stored in the database or logs.

Requestarr uses TMDB and the TMDB APIs but is not endorsed, certified, or otherwise approved by TMDB. With your own key, The Movie Database's terms of use apply to you.

### 4.7 Anime: sub or dub

A new anime request gets its Sonarr's **Default language**: **Dub** (English audio) or **Sub** (original audio with subtitles). Anime is any show Sonarr lists with the genre Anime. Members don't pick; the card says which it gets.

**Switching a show:**

- A member presses **Ask to switch to Dub** (or Sub) on the show's card, and an admin approves or denies it.
- An admin switches directly on the request's card, or with **Edit** on the show's page in the web app.
- Files already downloaded stay. To replace them, search for the show in Sonarr.

**In Sonarr,** Requestarr adds two tags, `requestarr-dub` and `requestarr-sub`, and a release profile for each. It never touches your own.

| Profile | Must contain (any one) | Must not contain |
|---|---|---|
| Dub | `Dual Audio`, `Dual-Audio`, `DualAudio`, `Multi-Audio`, `Multi Audio`, `Dubbed`, `English Dub`, `Eng Dub`, `Eng-Dub`, `EN Dub`, `[Dub]`, `(Dub)` | nothing |
| Sub | nothing | `Dubbed`, `English Dub`, `Eng Dub`, `Eng-Dub`, `EN Dub`, `[Dub]`, `(Dub)` |

To change those words, turn on **Show Advanced** in the Sonarr's window. To stop using sub and dub, turn off **Subtitles or English dub for anime** there.

**Series type:** anime is always added as Sonarr's **Anime** type. If a show numbers better as Standard, change it in Sonarr; Requestarr never changes it back.

**A separate Sonarr for anime:** add a second Sonarr and set **What this Sonarr is for** to **Anime**.

- The two need **different root folders**, or they fight over the same files.
- Add them to your media server as **separate libraries**. In one library, a show in both appears twice.

### 4.8 Series fixes

Some titles get another title's files, because the names clash. Requestarr comes with fixes for them, each tied to one title by its ID. It comes with one: **Pokémon (1997): no Horizons**, which keeps Pokémon Horizons episodes out of the original series.

**Settings → Series Fixes** lists every fix, its rule and the requests that use it. Turn fixes on or off at three levels:

- **Everywhere:** **Auto Apply** at the top of that page.
- **One connection:** **Apply series fixes** in its window: **Global Default**, **On** or **Off**.
- **One title:** **Edit** on its page: **Connection Default**, **On** or **Off**.

A fix is a tag and a release profile in the app, both starting with `requestarr`, made only when a title needs one. Your own tags and profiles are never touched.

<a id="48-downloads-and-availability"></a>

### 4.9 Downloads and availability

Requestarr follows each request and tells the member, and anyone following it, as it changes:

| State | When |
|---|---|
| ⬇️ **Downloading** | A release is in the download queue. |
| ⚠️ **Download stuck** | The app or the download client flags it, or nothing has moved for 6 hours. Only admins see the reason. |
| ⚠️ **Download failed** | The download failed. The app usually tries another release by itself, so the request stays open. |
| 🎉 **Partly available** | TV: some of the seasons are there. The message says which. |
| 🎉 **Available** | Everything asked for is there. Seasons that haven't aired don't hold it back. |

**How it hears about downloads:**

- **Right away:** Requestarr adds a connection named "Requestarr (availability)" to each app. You set nothing up there.
- **On a timer:** it also checks every 15 minutes, in case a message was missed.

**The address the apps use** is **Requestarr's address for media managers** under **Settings → Connections**, Options:

| Setup | Address |
|---|---|
| Docker, Sonarr/Radarr in the same Compose file or on the same Docker network | `http://requestarr:9797` |
| Docker, Sonarr/Radarr on another network or machine | `http://{your server's address}:9797` |
| Not in Docker, all on one machine | `http://localhost:9797` |
| Not in Docker, different machines | `http://{Requestarr's machine}:9797` |

If Requestarr has a URL base, add it to the end, for example `http://requestarr:9797/requestarr`.

**When it can't reach Requestarr,** **System → Status** names the instance and the address. Nothing is lost: updates arrive on the timer.

**A title deleted by hand** in its app ends as 🗑️ **Removed**, and its members are told once. Someone can request it again later.

### 4.10 Upgrades

`/upgrade` asks for a better copy of a title. **Upgrades** in each connection's window decides what's allowed, one row per quality: **480p**, **720p**, **1080p** and **2160p**, or **Lossy** and **Lossless** in a Lidarr.

- **Moving up to this tier:** **Automatic**, **Needs approval** or **Disabled**. To start with, only 2160p needs approval.
- **Better copies within the tier:** ticked, a better copy at the same quality is automatic; unticked, it needs approval.
- **Give up after (days):** how long an upgrade waits, 7 to start with.

**What members are offered:** your own quality profiles above the copy they have, as far as the rows allow. A profile counts as the quality it upgrades to (its cutoff). With **Upgrades Allowed** off in the app, the cutoff does nothing, so it counts as the best copy it allows at that resolution, other than a remux. With nothing better, they're told it's already the best the server keeps.

**What an upgrade does:**

1. Requestarr puts the title on a temporary quality profile of its own ("Requestarr upgrade: 1080p Remux") and searches.
2. When the better copy is in, the member who asked is told, and the title goes back to its own profile, if that includes the new quality. If not, it goes to one that does; Requestarr makes one when there is none.
3. If nothing better comes in time, the title goes back to its own profile and the member is told.

Requestarr never changes your profiles, and only deletes ones it made. If you give a title another profile meanwhile, the upgrade ends and the title stays where you put it.

### 4.11 Movie and show versions

With Plex's **Editions** on (section 6), the card of a movie or show gets a **Version** menu when releases of more than one version are found: Standard, Extended, Director's Cut, Final Cut, Unrated, IMAX and the others Radarr recognizes. Requestarr looks when the card opens, and the menu appears when the search ends. Its first choice, **Server default**, is the connection's **Default version**.

**How it looks.** Radarr and Sonarr can only search for a title they have. For a title not in the library, Requestarr adds it unmonitored, searches and removes it again, so notifications you've set up there may mention it. What it finds is kept for about 6 hours.

**Default version** is a preference: when no release of that version turns up, the title still arrives in another.

**Movies.** Special cuts live on a Radarr of their own, so the standard copy stays where it is:

1. Run a second Radarr with a root folder of its own, such as `/movies-editions`.
2. Connect it under **Settings → Connections** and set **What this Radarr is for** to **Special editions**.
3. In Plex, edit your movie library and add that folder to it, beside the one it has. Both cuts then show under one title.

A cut picked on a card goes there and only releases of that cut are taken. Requestarr adds Plex's edition tag to that Radarr's movie file naming, so a file ends in, for example, `{edition-Directors Cut}`. That Radarr holds one cut of each movie. Without it, cards offer only the standard cut and the default version.

**Shows.** A show's versions are Standard and Extended. **Extended episodes** on the Sonarr says what happens when a member picks Extended:

- **Replace standard:** the show stays where it is and extended releases take the place of its standard episodes. A season counts as there once its own extended episodes are. Cancel the request and the show goes on as it was.
- **Separate show:** the show goes to a second Sonarr, set up as the second Radarr is, with **Special editions** as what it's for. Its folder ends in `{edition-Extended}`. Add its root folder to your Plex TV library and Plex lists it as an entry of its own. This needs Plex Media Server 1.43.3 or newer.

### 4.12 Titles with nearly the same name

"Runner" and "The Runner" came out in the same year. Radarr, Sonarr and Plex match by name, so one can end up in the other's place. When a title goes to Radarr or Sonarr, Requestarr looks for others whose name differs only by a word like The, A or And, or not at all. A movie from another time (more than a year apart) only counts when it's in your library too. If there is one:

- its folder ends in its own ID, such as `Runner (2026) {tmdb-1377237}`, which Plex reads
- it gets a tag, `requestarr-only-` and its ID, and a release profile with that tag that refuses the other title's releases. Two titles with the same name and year get neither, since no release name tells them apart. Nor does a title that is itself known by the other's name, unless the other is in your library

One added to the library by hand later gets the tag and the profile too. Leave both in place. Nothing already in your library is renamed or moved, and your naming settings stay as they are. A title without a lookalike goes in as always.

**What arrives is checked.** The admin channel gets one line when it isn't right:

| Message | What to do |
| --- | --- |
| Runner arrived as **The Runner** (2026). Removed, and searching again. | Nothing. The release is blocked too. |
| Runner arrived as **The Runner** (2026). Removed, but the search failed. | Search for Runner in the app that downloads it. |
| Check **Runner** (2026): the file may be another title. | Look in the app's queue and the title's folder. A download waiting there needs a manual import, or removing. |

**Plex.** After a requested title's file is replaced, or one with a lookalike arrives, Requestarr looks at what Plex shows for it for up to 2 days. Another title's information is corrected by ID. One you matched by hand to the right title is left alone. If Plex had put both titles' files under one entry, that entry is split first, and so are other versions you merged into it.

### 4.13 Titles missing or wrong in Plex

A file can be downloaded and still not show in Plex, or show as something else. Members use `/repair`. Admins can also press **Fix in Plex** on the request's page in the web app, which covers everything the title has. Requestarr then:

1. finds the title's folder in Plex and scans only that folder (the whole library when Plex has nothing in it yet)
2. looks for every entry in the library that has, or had, a file from that folder, whatever it's called
3. corrects those by the title's own ID, so its files end up in one entry
4. gives back what isn't its own: another title's file under it goes to that title's entry, and the two stay two
5. refreshes its information, and reads the result back
6. asks the files themselves whose they are: the names they came with, how many episodes each season has, and how long they play

An entry left with nothing is gone from Plex then, and the answer names it: "Removed the wrong entry, The Runner (2026)." An entry with files of its own keeps them. No file is ever deleted: Requestarr doesn't use Plex's own delete, which can remove files, and never empties its trash. If Plex lists other files with it, they are split off first. That also separates versions of a movie you merged by hand.

A file that turns out to be another title's is named, and nothing else is done: a repair changes only what Plex shows, never a file. `/replace` gets the right one, and changes only the file. The new copy is scanned into Plex; nothing there is repaired unless someone asks.

Plex may see your library under another path than your apps do (`/tv` instead of `/data/tv`). Requestarr finds the folder by looking in Plex's own library folders, so there's nothing to set. When a member asked, their card in `#requestarr-admin-feed` says why Plex can't show a title; **Fix in Plex** says it on the page:

| Message | What to do |
| --- | --- |
| none of Plex's libraries has the folder | Add the folder to a Plex library, or check the drive Plex sees. |
| Plex can't play the file. It looks damaged. | Use `/replace` to get a new copy. |
| Plex sees the file but doesn't add it | The same. Plex skips files it can't read. |
| Plex has the file in more than one folder | Rename one of the folders, or correct the match in Plex. |
| Requestarr can't tell if the folder is this title's | Another title's folder may have the same name. Use Fix Match in Plex if it's the right one. |
| Plex keeps showing it as another title | Use Fix Match on it in Plex. Requestarr never splits an artist's albums apart. |
| its old entry is still in Plex, with no file | Delete it in Plex, if it's not a title of its own. |

<a id="414-plex-problems"></a>

### 4.14 Library repair

Once a day, and soon after an update, Requestarr compares what your apps have with what Plex shows. It finds:

- a title or episode that isn't in Plex, though its file is there
- a title shown as another one, or episodes under another show
- a title that's there twice
- an entry whose files are all gone
- a title that plays another title's files, because Plex put them under it or because the file itself is another title's

Each row under **Requests → Library repair** says what the title is, what's wrong, what your app and Plex each say, and what **Fix** will do. Filter by type at the top right. Press a row for its folder, its files and what happened last time. A row without **Fix** says what you can do instead.

A title someone requested is put right without asking, as long as its files say your app is right. Everything else waits for you: **Fix** puts one right and **Fix all** every row it's sure about, after asking. **Ignore** hides a row for good; find it again with the **Ignored** filter. **Check now** compares again; so does **System → Tasks**. The admin channel gets one message when something was found, and **Show them** opens the same list there. If a repair doesn't work, the row says why and isn't tried again until you press **Fix**.

**Two titles by one name.** When your app and Plex say different titles, Requestarr asks the files: the names they came with, how many episodes each season has, and how long they play. The row says which one they are:

| The files are | What you can do |
| --- | --- |
| the title in your app | **Fix** changes Plex. |
| the title in Plex | Nobody requested it: add that one in your app and remove the other. Someone did: use `/replace` to get the right files. |
| some of each | Use `/replace` on the ones the row names. |
| not clear | **Change Plex** if your app is right, or **Ignore**. Open the row to see what was found for each. |

To tell two titles apart, Requestarr looks up their episodes and albums where Sonarr and Lidarr get theirs. Only the title's ID is sent.

A row whose file is wrong has no **Fix**: Library repair never changes a file. It says which file, what it really is, and to use `/replace`.

An entry is only cleared while the other titles beside it can be read, so a drive that's away takes nothing out of Plex.

| Message | What to do |
| --- | --- |
| Plex keeps it in its trash | Empty that library's trash in Plex, or turn on **Empty trash automatically after every scan** there. |
| its files may only be on a disk that's away | Bring the drive back, or delete the entry in Plex if it's really gone. |
| Files Plex had are gone. Is a disk away? | Many files of that library can't be found at once. Nothing there is cleared until they're back. If they're really gone, empty the library's trash in Plex. |
| Plex keeps it there twice | Use Merge on the two in Plex. |

### 4.15 A library that's already in use

Requestarr works beside what you already have:

- **Titles it didn't add** stay as they are. Nothing is renamed, moved or removed, whether you added them by hand or another bot did, before or after.
- **A request for one** says it's already available, and adds nothing. For a show, members can still ask for seasons that aren't there.
- **Its downloads** aren't announced to anyone.
- **Removing one** happens only when an admin starts it ([5.9](#59-removing-titles)).

The web app lists them under **Requests → Not requested**.

## 5. Admin setup in Discord

### 5.1 Connect the bot

The first-run setup does this (3.2). To change the bot later, open **Settings → Connections** and press your server's card under **Discord**.

If the bot can't connect, **System → Status** says why. If it stays disconnected for 10 minutes, Requestarr restarts itself for a fresh connection.

### 5.2 Who is an admin

- **The server's owner,** always.
- **Anyone with the "Requestarr Admin" role.** Requestarr creates it on its first start. It has no Discord permissions of its own.

To add an admin, give them the role in Discord. To remove one, take it away. Anyone who can manage roles in your server can hand it out, so keep Manage Roles to people you trust.

To use a role you already have, turn on **Show Advanced** in the Discord server's window and fill in **Admin role ID** (or **Admin role name**).

### 5.3 Who sees which commands

| Command | Who sees it | What it does |
|---|---|---|
| `/request` | everyone | Requests a movie, show or artist. Lists only the types that person may request. |
| `/history` | everyone | Posts their imported requests in their channel, once (5.15). |
| `/replace` | everyone | Replaces a bad episode, movie, album or track with a different release. |
| `/upgrade` | everyone | Asks for a better copy (4.10). |
| `/repair` | everyone, while a media server is connected | Puts a title right that Plex shows wrong or not at all (4.13). |
| `/subtitles` | everyone, while a Bazarr is connected | Gets subtitles (section 8). |
| `/help` | everyone | A guide for each thing a member can do, seen only by whoever asks. |
| `/admin` | members with **Manage Server** | `/admin user`, `/admin requests`, `/admin history` and `/admin help`. |

Everything else is a button or a menu. Requestarr checks who may do what on every click, whatever Discord shows.

**Optional:** co-admins with the Requestarr Admin role but not Manage Server don't see `/admin`. To show it to them, and only in the admin channel:

1. Open **Server Settings → Integrations → (your Requestarr bot) → Manage**.
2. Under **Commands**, pick `/admin`.
3. Under **Roles & Members**, add the **Requestarr Admin** role and allow it.
4. Under **Channels**, turn off **All Channels** and allow only `#requestarr-admin`.

### 5.4 The admin channel and request channels

Requestarr creates these on its first start, in three channel groups:

| Channel | Group | What it's for |
|---|---|---|
| `#requestarr-admin` | Requestarr Admin | The admin panel, approvals, anything stuck or being removed, news about members, and when a new version is out. Only admins see it. |
| `#requestarr-admin-feed` | Requestarr Admin | Who asked to repair, replace or upgrade what, why, and how it ended, and who was sent a media server invite. Only admins see it, and only Requestarr posts there. |
| `#requestarr-admin-updates` | Requestarr Admin | What's new in each version. Only admins see it, and only Requestarr posts there. |
| `#requestarr-welcome` | Requestarr Info | Where people ask to join (5.12). Everyone sees it. |
| `#requestarr-announcements` | Requestarr Info | News for members (5.8). |
| `#requestarr-feed` | Requestarr Info | What's being added, for members: one card a title, with **Follow**. It never says who asked. |
| `#requestarr-bug-reports` | Requestarr Info | Problems people report (5.14). |
| `#requestarr-access-blocked` | Requestarr Info | Only people blocked from asking to join see it (5.12). |
| Each member's own channel | Requestarr Users | Only that member and the admins see it. |

You can rename the channels and reorder them. Deleted ones come back on the next start. When the members' group reaches Discord's 50 channels, Requestarr starts another.

**The admin panel,** always the last message in `#requestarr-admin`:

- **Pending queue (n):** everything waiting on you, the same as `/admin requests`.
- **Users:** everyone, with their status and access.
- **Add or find a member:** pick anyone in the server to open their card.
- **Remove a title:** any title in a connected app, requested or not (5.9).
- **Help:** admin help.

**The buttons on a request's card** are only those that apply now. Open one from `/admin requests`, or from **Their requests** on a member's card:

| Button | Shown | What it does |
|---|---|---|
| **Approve**, **Deny**, **Already available** | while it waits for approval | Decides it. |
| **Cancel request** | until something downloads | Cancels it. If it was sent, the title is unmonitored; nothing is deleted. |
| **Add seasons** | open TV requests | Adds seasons, without approval or a limit. |
| **Delete** | once something is downloaded | Starts a removal (5.9). |
| **Force removal**, **Drop removal** | while a removal is open | Removes it now (it asks first), or keeps it. |

**Everything waiting on you: `/admin requests`.** It shows one private card at a time, oldest first: approvals, failed or stuck downloads, people asking to join, Plex links, language switches, upgrades, and apps that can't be reached. **Skip** moves on. The web app's **Queue** lists them all at once.

### 5.5 Add your first user

1. In `#requestarr-admin`, press **Add or find a member** and pick the person.
2. Press **Add to Requestarr**.
3. Change their access on the card if you need to (5.6).

They get a private channel with a panel in it: **My requests**, **My limits**, **Help**, and **Link Plex** (named after your media server) while one is connected.

In the web app, **Members → Onboard** adds one person or many at once.

New members start with each connection's **Default access for new members** (4.2). A type with nothing connected is off.

**How many fit:** Discord allows 500 channels in a server and each member has one, so about 470 on a server of Requestarr's own.

### 5.6 The member card: access, limits and more

Open it with `/admin user`, or with **Users** or **Add or find a member** on the panel. The web app has the same on each member's page.

| On the card | What it does |
|---|---|
| **Movies access**, **TV access**, **Music access** | **off:** they can't request it. **needs approval:** each request waits for you. **auto-approve:** requests go straight through. |
| **Limits, their requests…** | How many requests in how many days, for each type (0 removes the limit), and a list of their requests. |
| **Link Plex…** / **Plex…** | Links their Plex account: pick one already on your server, or **Invite someone new…**. Once linked, change it or unlink it. |
| **Approve Plex link** / **Deny Plex link** | While they're asking for Plex access. |
| **Suspend** / **Unsuspend** | Suspended, they can read their channel but can't request. |
| **Remove** | Asks first. Archives their channel and keeps their history. **Add to Requestarr** brings them back. |

### 5.7 When Sonarr or Radarr can't be reached

Requestarr checks every connection once a minute.

- **Never connected yet:** members don't see that type at all.
- **Lost for 3 minutes:** one alert is pinned in `#requestarr-admin`, and new requests of that type are paused. Nobody's access changes.
- **Back again:** the alert goes, and a message says how long it was down.
- **Still down after 30 minutes:** the alert gets **Announce to users** (5.8).

**System → Outages** in the web app keeps every outage.

### 5.8 The announcements channel

Members can read `#requestarr-announcements` but not post. Admins can type their own news there. Members see it through one shared role, **Requestarr Members**, which Requestarr gives and takes itself.

| When | What Requestarr posts there |
|---|---|
| You press **Announce to users** on an outage alert | That requests of that type are paused. |
| An outage you announced ends | That they work again. |
| Requestarr starts on a new version | A one-line card. **Read changes** shows the rest to whoever presses it. |

`#requestarr-admin-updates` gets the same version card, with the changes for admins too; a version that needs a new compose file is also told in `#requestarr-admin`. Version cards stay as a record.

### 5.9 Removing titles

Nothing leaves the library without asking the people who can watch it. A removal is of a whole title, or (TV) of chosen seasons.

| Started by | Where | Then |
|---|---|---|
| The requester | **Remove…** on their request | The vote starts. |
| An admin | **Delete** on its request card, or **Remove a title** on the panel | The requester is asked first. No answer in 7 days counts as yes. |
| An admin, for a title nobody requested | **Remove a title** on the panel, or **Start removal** on the title's page in the web app | The vote starts. |

**The vote.** Everyone with access to that type gets **Still watching?** in their channel, with **Keep it**. One keep is enough to keep the title. With none in 7 days, it's removed. Nothing changes while the vote is open.

**Removing.** A whole title is removed from its app with its files, **without** adding it to the exclusion list, so it can be requested again. For seasons, their files are deleted and the seasons unmonitored.

**Force removal** skips or overrides the vote at any stage. It asks first, and the history records who did it.

**Delete files starts off.** Until you turn on **Settings → Requests**, **Delete files in media managers**, a removal deletes nothing. One that's agreed waits in the queue as **Delete it yourself**:

1. Delete the title in the app the card names.
2. Press **I deleted it**. Its requests close, and everyone asked is told.

The vote's length, the requester's time to answer and the reminder are on the same page.

### 5.10 Where everything is

Every command and button is in the [command reference](commands.md).

### 5.11 When someone leaves the server

Requestarr suspends them and locks their channel. Nothing is deleted. If they rejoin, press **Unsuspend** on their card.

### 5.12 The welcome channel and access requests

Everyone in the server sees `#requestarr-welcome`. Its one message has three steps to get in and one button, **Request access**.

1. Someone presses it. Everything you've connected is picked; they press **Send**, or remove what they don't want or add a note first.
2. You get a card in `#requestarr-admin`. **Approve…** lets you choose their access; **Deny** takes an optional reason.
3. The bot tells them the answer in a private message.
4. The first message in their channel takes them through a first request, and says how to ask for media server access (5.5).

While it waits, **Change what I asked for** changes the same request, and the card you have. Each person can have one request open. After a denial they can ask again in 7 days.

**Spam protection.** Only clicks that can't do anything count, such as pressing again while a request is open:

| Clicks within an hour | What happens |
|---|---|
| 5 | They wait 1 minute. |
| 10 | They wait 24 hours. |
| 5 more within 24 hours of that | They're blocked, and you're told once. |

A blocked person sees only `#requestarr-access-blocked`. **Unblock** on the notice or on their card lifts it.

All of these are under **Settings → Requests**, **Access requests**.

### 5.13 The bot's picture and banner

Requestarr sets both, and updates them when a new version changes them. A picture or banner you chose yourself stays.

Both settings are in the Discord server's window (**Settings → Connections**), under **Bot picture and banner**:

- **Keep the picture and banner up to date:** off, and Requestarr never touches them.
- **Replace ones chosen by hand:** on, and Requestarr's always win.

### 5.14 Bug reports

**Report a problem** in `#requestarr-bug-reports` opens a short form. Requestarr adds the version, the time and the reporter's Discord name, and posts the report in that channel. It isn't sent anywhere else.

**To tell the people who build Requestarr,** press **Open it on GitHub** on the report. A new issue opens on Requestarr's GitHub page with the details filled in, without the reporter's name. Read it over and submit it. You need a GitHub account, and anyone can read what you submit.

**To file every report there by itself,** use the provisioning file ([10.4](#104-every-other-setting)). The form then says first that reports are public.

### 5.15 Moving from Requestrr

Requestarr can read Requestrr's old channels and fill in who asked for what. Open **Settings → Import from Requestrr**. It only reads: nothing in those channels is posted, edited or deleted.

**1. Let the bot read the channels.**

- It needs **View Channel** and **Read Message History** on each one.
- **Channels in another server:** press the **+** card on the Import page to add the bot there. In that server it only reads.
- **Message Content:** in the Discord Developer Portal, open your application, then **Bot**, **Privileged Gateway Intents**, turn on **Message Content Intent** and save. Then reopen the Import page.

**2. Tick the channels and roles.**

- The page lists the channels Requestrr answered in. **Show every channel** lists the rest.
- Ticking a role brings in everyone who holds it, including people who never requested anything.
- A channel with a lot of history takes a while, because Discord limits how fast a bot can read.

**3. Check the list.** Nothing is written yet. It shows every past request:

- who asked first (the requester), and who asked after them (followers)
- the day, and how it ended in Requestrr
- whether it's in your library now, matched by its ID, never by name

**4. Press Import.**

- Each request keeps its original date.
- A title not in your library is kept as history. Nothing is sent to any app.
- Everyone who asked appears under **Members** as **Imported, not onboarded**. They get no channel or access until you press **Onboard**.
- Members aren't pinged. If a download needs attention, one silent card in `#requestarr-admin` lists it.

Importing again is safe: it adds only what's new.

**5. Post the history in Discord, if you like.** It goes out slowly, without pings, and never twice:

- **One member's channel:** they type `/history`, or you press **Post History** on their page.
- **By itself when someone is onboarded:** turn on **Post when onboarding** in the Discord server's window, under **Imported History**.
- **Everyone:** `/admin history` without a member, or **Post History** in that window. **Pause** and **Cancel Posting** are there too.

**Afterwards,** if you added the bot to another server only for this, press that server's card and **Remove the bot from this server**. Requestarr keeps what it imported.

## 6. Connect Plex (optional)

Requestarr shares your Plex libraries with members, by what each may request.

**Connect it:**

1. Open **Settings → Connections**, press the **+** card under **Media servers**, then **Plex**.
2. Press **Sign in with Plex** and approve it on Plex's page.
3. Pick your **Server**. Only servers you own are listed.
4. Set what each library holds: **Movies**, **TV**, **Music** or **Not shared**.
5. Press **Test**, then **Save**.

If Requestarr can't reach the server at the address Plex gives, turn on **Show Advanced** and fill in **Address**.

**Share with a member:** approve their **Link Plex** request, or link their account from their card. Plex sends them an invite, and Requestarr tells them to accept it. Within a few minutes of accepting, they get short steps in their channel for setting up Plex: turning off its extras and pinning your libraries. After that the share follows them:

- Turning a type's access off unshares its libraries. Turning it on shares them again.
- Suspending or removing a member unshares everything Requestarr shared.
- A library marked **Not shared** is never shared by Requestarr.

**Friends you already share with** keep every library they have. Requestarr adds and removes only the ones it added itself. In the web app, open **Members**, then **Plex users**, to match them to their Discord members and link them together. Nobody is invited again.

**Linked the wrong person?** On the same page, under **Linked**, press **Change** to pick another member, or **Unlink**. Unlinking gives a friend back exactly the libraries they had before. Someone Requestarr invited loses access.

**The account that owns the server** is on the same page, tagged **Owns this server**. Link it to whichever member it belongs to, or to nobody. Nothing changes in Plex when you do, or when you change, suspend, remove or unlink that member.

If Plex can't be reached, the admin channel is told once, and Requestarr tries again every 15 minutes.

**Editions.** Turn on **Editions** in the Plex window to let members pick a version of a movie or show ([4.11](#411-movie-and-show-versions)). It needs Plex Pass on the account that owns the server.

**Downloads.** People you newly share with can't download from your libraries unless you turn on **Allow downloads** in the Plex window. Changing it later changes nobody who already has access.

- **One person:** open **Members**, then **Plex users**, and use the switch in the **Downloads** column. It's on their own page too.
- **Everyone:** press **Turn off for everyone** on the same page.
- Plex keeps one setting for each person, for every server you share with them.
- To download, most people also need their own Plex Pass. Your account doesn't.

Disconnecting Plex in Requestarr leaves the shares as they are. Remove them in Plex if you want them gone.

## 7. Lidarr (optional)

Connect it like Sonarr and Radarr ([4.1](#41-add-a-connection)). It must be Lidarr 2 or later. It has one more setting, **Metadata profile**: the kinds of release members get without approval. Lidarr's own **Standard** means studio albums.

**Requesting music.** Members search for an artist, then choose:

- **All albums (including new releases):** every album the metadata profile takes, and new ones as they come.
- **Choose albums:** only the ones they pick.

The request is ready once every album asked for has all its tracks.

**What waits for you, even with automatic access:**

- **Albums of another kind,** such as a live album. Approving moves the artist to a copy of the metadata profile with that kind added. Only the albums asked for are monitored.
- **A lower quality.** Approving deletes the artist's files and downloads them again. A higher quality is switched at once.

Quality is per artist. Admins can change it on the request's page in the web app.

## 8. Bazarr (optional)

Members get subtitles themselves, in any language, with `/subtitles`. Bazarr must be 1.5.3 or later, and connected to the same Sonarr and Radarr.

1. Open **Settings → Connections**, press the **+** card under **Subtitles**, then **Bazarr**.
2. Fill in its **Address** and **API key** (in Bazarr: Settings, General).
3. Pick the **Default language** and **Default type**. Members get these unless they choose others.
4. Press **Test**, then **Save**.

**Every title needs a language profile in Bazarr,** or Bazarr looks for nothing. Any profile will do. To give new titles one by themselves, set default profiles in Bazarr under Settings, Languages.

If Bazarr can't do it, the member is told and the admin channel gets the reason.

<a id="8-troubleshooting"></a>

## 9. Troubleshooting

**Installing**

- **The container restarts or stays unhealthy:** run `docker compose logs requestarr`. If it says access to `/config` is denied, do 3.1, step 3, then `docker compose restart`.
- **The web app doesn't open:** check that nothing else uses port 9797. To use another, change the first number in `"9797:9797"` and run `docker compose up -d`.
- **You forgot the username or password:** see [3.6](#36-cant-sign-in).

**The bot**

- **"Private application cannot have a default authorization link":** set Installation → Install Link to None first (section 2, step 3).
- **The bot doesn't come online:** **System → Status** says why. Usually the token is wrong, or the bot isn't in the server.
- **The bot can't create or assign roles:** move its role higher in Server Settings → Roles.
- **Members leaving aren't noticed:** Server Members Intent is off (section 2, step 4).
- **A warning about Pin Messages:** turn on **Pin Messages** for the bot's role in Server Settings → Roles. You don't need to invite it again.
- **Discord shows old commands after an update:** press Ctrl+R in the Discord app, or quit it fully and reopen it.

**Requests and admins**

- **The `/request` type list is empty, or a type is missing:** that member has the type off (5.6), or nothing for it has connected yet (5.7).
- **Co-admins don't see `/admin`:** it shows only to members with Manage Server (5.3).
- **"Only the Requestarr admin can use this command":** you aren't the server's owner and don't have the admin role (5.2).
- **"Admin commands only work in the Requestarr admin channel":** use `/admin` in `#requestarr-admin`.

**Connections**

- **"Backend check failed" under System → Status:** the message names the instance and the cause: a wrong address or API key, an old version, or a quality profile or root folder that isn't there. Fix it in the connection's window.
- **"can't reach Requestarr at …" under System → Status:** that app can't call Requestarr. Downloads are still found on the timer. Check the address against the table in 4.9.
- **"Provisioning file could not be applied":** see [10.2](#102-how-the-file-works).

## 10. The provisioning file (optional)

Requestarr can take its settings from a file on every start, instead of the web app. It suits people who keep their servers' setup in files. You don't need it.

The settings pages show whatever the file sets as read-only, with "Set by your provisioning file".

### 10.1 Set it up

In the folder with `compose.yaml` (3.1), add two files.

**`secrets.env`** holds every secret. Keep it out of version control. On Linux, run `chmod 600 secrets.env`.

```ini
REQUESTARR_ADMIN_USERNAME=admin
REQUESTARR_ADMIN_PASSWORD=choose-a-long-password
# At least 20 random characters: openssl rand -hex 16 makes some
REQUESTARR_API_KEY=
# Section 2, step 7
DISCORD_BOT_TOKEN=
# Developer Portal, General Information
DISCORD_APPLICATION_ID=
# Your server's ID: with Discord's Developer Mode on, right-click the server, Copy ID
DISCORD_GUILD_ID=
SONARR_API_KEY=
RADARR_API_KEY=
```

**`provisioning.yml`**

```yaml
version: 1

general:
  instanceName: Requestarr
  logLevel: info

auth:
  method: forms
  required: enabled                   # or disabledForLocalAddresses
  username: ${REQUESTARR_ADMIN_USERNAME}
  password: ${REQUESTARR_ADMIN_PASSWORD}
  apiKey: ${REQUESTARR_API_KEY}

discord:
  botToken: ${DISCORD_BOT_TOKEN}
  applicationId: ${DISCORD_APPLICATION_ID}
  guildId: ${DISCORD_GUILD_ID}

availability:
  webhookUrl: http://requestarr:9797  # how the apps reach Requestarr (4.9)

backends:
  sonarr:
    - name: Sonarr
      url: http://sonarr:8989
      apiKey: ${SONARR_API_KEY}
      qualityProfile: HD-1080p
      rootFolder: /tv
  radarr:
    - name: Radarr
      url: http://radarr:7878
      apiKey: ${RADARR_API_KEY}
      qualityProfile: HD-1080p
      rootFolder: /movies
```

Then change these parts of `compose.yaml`, under `requestarr:`

```yaml
    env_file: secrets.env
    environment:
      TZ: Etc/UTC
      REQUESTARR_PROVISIONING_FILE: /provisioning/provisioning.yml
    volumes:
      - ./config:/config
      - ./provisioning.yml:/provisioning/provisioning.yml:ro
```

Run `docker compose up -d`. The log says `Provisioning applied from /provisioning/provisioning.yml`.

### 10.2 How the file works

- `${NAME}` is replaced with the value from `secrets.env`. `${NAME:-default}` has a default for when it's empty.
- Keys in the file win over the web app. Keys you leave out aren't touched.
- An instance you take out of the file is turned off, not deleted, so its requests keep their history.
- A change to either file is applied on the next start: `docker compose up -d --force-recreate`.
- **A mistake in the file** shows under **System → Status** and in the log, with the line or the missing variable.
- **Changing the web app's password:** change `REQUESTARR_ADMIN_PASSWORD` in `secrets.env` and start it again. The username and API key work the same way.

<a id="42-provisioning-entries"></a>

### 10.3 Connections

Each type (`sonarr`, `radarr`, `lidarr`) takes a list, with any number of instances.

| Key | In the web app | Notes |
|---|---|---|
| `name` | Name | Required. No two share one. |
| `url` | Address | Required. Without `/api`. |
| `apiKey` | API key | Required. Use a `${NAME}` from `secrets.env`. |
| `browserUrl` | Address for links | |
| `qualityProfile` | Quality profile | Its name or ID. Left out: the first one. |
| `rootFolder` | Root folder | Must exist in the app. Left out: the first one. |
| `seriesType` | Series type for new shows | Sonarr: `standard`, `daily` or `anime`. |
| `metadataProfile` | Metadata profile | Lidarr. Left out: Standard, or the first one. |
| `purpose` | What this Sonarr is for | `everything` (all other shows, movies or music), `anime` (Sonarr), `specialEditions` (Sonarr, Radarr) or `nothing`. |
| `defaultAccess` | Default access for new members | `auto` (the default), `approval` or `off`. |
| `applySeriesFixes` | Apply series fixes | `global` (the default), `on` or `off`. |
| `defaultVersion` | Default version | Below. |
| `extendedEpisodes` | Extended episodes | Sonarr: `replace` (the default) or `separate`. |
| `enabled` | Use this Sonarr | `false` keeps the instance but stops using it. |
| `pollingOnly` | | `true`: check downloads on the timer only. |

`defaultVersion` is `standard` (the default) or `extended`. A Radarr also takes `directors`, `final`, `unrated`, `uncut`, `uncensored`, `ultimate`, `imax`, `openmatte`, `remastered`, `restored`, `special`, `collectors`, `anniversary`, `assembly`, `rogue`, `imperial`, `diamond`, `signature`, `redux`, `encore`, `despecialized` and `fanedit`.

A Sonarr can have an `anime` block (4.7). A list you leave out keeps its default:

```yaml
      anime:
        enabled: true          # false: sub and dub aren't used on this Sonarr
        language: dub          # dub (default) | sub
        dub:
          required: [Dual Audio, Dual-Audio, Dubbed, English Dub]
        sub:
          ignored: [Dubbed, English Dub]
```

Upgrades and Plex are set in the web app only.

### 10.4 Every other setting

All optional. The values here are the defaults, except where a comment says otherwise. If your file already has a heading, such as `general:`, add the line under that one.

```yaml
general:
  urlBase: /requestarr         # none by default: only behind a reverse proxy with a path
  allowedHosts: requestarr, 192.168.1.10   # none by default: any name is accepted

discord:
  adminRoleName: Requestarr Admin
  adminRoleId: 123456789012345678   # none by default: use a role you already have

availability:
  pollMinutes: 15              # at least 5

removal:
  voteDays: 7
  requesterTimeoutDays: 7
  reminderDay: 5               # 0: no reminder
  deleteFiles: false

accessRequests:
  denialCooldownDays: 7
  spam:
    windowMinutes: 60
    shortCooldownClicks: 5
    shortCooldownMinutes: 1
    longCooldownClicks: 10
    longCooldownHours: 24
    blockClicks: 5
    blockWithinHours: 24

auditLog:
  keepFor: 1 year              # 90 days | 6 months | 1 year | 2 years | forever

importedHistory:
  whenOnboarding: false

botProfile:
  keepUpToDate: true
  takeOver: false

tmdb:
  apiKey: ${TMDB_API_KEY:-}    # your own key instead of the built-in one (4.6)

bugReports:
  fileIssues: false            # true: each report becomes a public GitHub issue. Always on in the beta
  githubToken: ${GITHUB_ISSUES_TOKEN:-}
  repository: Requestarr/Requestarr
  reportsPerDay: 5             # per person
  minutesBetween: 2            # per person, between two reports
```

- **`allowedHosts`** is every name Requestarr is reached by: the address you browse, and the one your apps use. A name missing from it is turned away, which breaks those apps' updates. With sign-in required everywhere, you can leave it out.
- **`githubToken`** is a GitHub token that can write issues on that repository. Without one, no report is filed.
- **The port** is the one in `compose.yaml`, not in this file.
