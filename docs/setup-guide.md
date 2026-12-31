# Install Requestarr

**You need:**

- A Discord server you own, or have **Manage Server** on
- Docker with Docker Compose
- Sonarr 4, Radarr 5 or Lidarr 2, or later

**Steps:**

1. [Create the Discord bot](#1-create-the-discord-bot)
2. [Install](#2-install)
3. [Run the first-run setup](#3-run-the-first-run-setup)
4. [Connect your apps](#4-connect-your-apps)
5. [Add a member](#5-add-a-member)
6. [Test it](#6-test-it)

To run the beta, see [Beta](beta.md).

## 1. Create the Discord bot

1. Open the [Discord Developer Portal](https://discord.com/developers/applications), press **New Application** and name it `Requestarr`.
2. Set these pages in this order. Save each one.

   | Page | Setting | Value |
   |---|---|---|
   | **Installation** | Installation Contexts | **Guild Install** only |
   | **Installation** | Install Link | **None** |
   | **Bot** | Username | Your choice |
   | **Bot** | Public Bot | Off |
   | **Bot** | Server Members Intent | On |
   | **Bot** | Presence Intent, Message Content Intent | Off |

3. Open **OAuth2 → URL Generator** and select:

   | Setting | Value |
   |---|---|
   | Scopes | `bot`, `applications.commands` |
   | Bot Permissions | Manage Roles, Manage Channels, View Channels, Send Messages, Embed Links, Read Message History, Pin Messages |
   | Integration Type | **Guild Install** |

4. Open the generated URL, pick your server and press **Authorize**.
5. Open **Bot**, press **Reset Token** and copy the token.
6. In Discord, open **Server Settings → Roles** and drag the bot's role above every role it should manage.

**Result:** the bot is in your server's member list, offline.

> **Keep the token private.** Anyone who has it controls the bot. If it leaks, press **Reset Token** again.

> **Don't submit the bot for verification.** It permanently locks the bot's name and owner.

## 2. Install

### Docker Compose

1. Create a folder named `requestarr`. In it, create `compose.yaml`:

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

2. Replace `Etc/UTC` with your [time zone](https://en.wikipedia.org/wiki/List_of_tz_database_time_zones), such as `America/New_York`.
3. Linux only: create the data folder and give it to user 1654.

   ```bash
   mkdir config
   sudo chown 1654:1654 config
   ```

4. Start the container:

   ```bash
   docker compose up -d
   ```

5. Wait 30 seconds, then check it:

   ```bash
   docker compose ps
   ```

**Result:** **STATUS** shows `(healthy)`. Settings, database and backups are in `config`.

### Other Docker apps

For Portainer, Synology Container Manager, Unraid and similar.

| Setting | Value |
|---|---|
| Image | `requestarr/requestarr` |
| Tag | `latest` |
| Container port | `9797` |
| Volume | An empty folder, mounted at `/config`, writable by user 1654 |
| Environment variable | `TZ` = your time zone |

## 3. Run the first-run setup

Open `http://<server address>:9797`.

| Screen | Do this |
|---|---|
| **Your sign-in** | Set **Authentication Method** to **Forms (Login Page)**. Leave **Authentication Required** on **Enabled**. Enter a username and password. Press **Save**. |
| **The Discord bot** | Paste the token. Press **Save**. If the bot isn't in your server yet, press **Add the bot to your Discord server**. Select any other admins. Save. |
| **Media manager** | Press **Skip for now**. Step 4 adds your apps. |

**Result:** the bot is online, and your server has the [Requestarr channels](reference.md#channels).

## 4. Connect your apps

Repeat steps 1 to 5 for each Sonarr, Radarr and Lidarr.

1. In the app, open **Settings → General** and copy the **API Key**.
2. In Requestarr, open **Settings → Connections**. Under **Media managers**, press **+** and choose the app.
3. Fill in:

   | Setting | Value |
   |---|---|
   | **Address** | The app's address with an IP, such as `http://192.168.1.10:8989`. Not `localhost`. |
   | **API key** | The key you copied |
   | **Quality profile** | The profile for new requests |
   | **Root folder** | The folder for new requests |
   | **Metadata profile** | Lidarr only: the kinds of release members get without approval |

4. Press **Test**.
5. Press **Save**.
6. When every app is added, check **Requestarr's address for media managers** under **Options**. Press **Test** beside it, then **Save Changes**.

**Result:** each card says **Connected** and **Updates: right away**.

All settings: [Connection settings](reference.md#connection-settings).

## 5. Add a member

1. In `#requestarr-admin`, press **Add or find a member** and pick the person.
2. Press **Add to Requestarr**.
3. Set their access for movies, TV and music:

   | Access | Their requests |
   |---|---|
   | **off** | Not possible |
   | **needs approval** | Wait for an admin |
   | **auto-approve** | Go straight to the app |

**Result:** they have a private channel under **Requestarr Users**.

To add several people at once, open **Members → Onboard** in the web app.

## 6. Test it

1. In a member's channel, type `/request`, pick a type and enter a title.
2. Pick a result, then press **Request**, or choose the seasons or albums.
3. If a card appears in `#requestarr-admin`, press **Approve**.

**Result:** the title is in the app, and the member's message changes to **Downloading**, then **Available**.

If it doesn't work, see [Troubleshooting](troubleshooting.md).

## Next

| To | See |
|---|---|
| Share Plex libraries with members | [Connect Plex](optional-setup.md#connect-plex) |
| Let members get subtitles | [Connect Bazarr](optional-setup.md#connect-bazarr) |
| Keep anime in its own Sonarr | [Add a Sonarr for anime](optional-setup.md#add-a-sonarr-for-anime) |
| Offer director's cuts and extended editions | [Offer movie and show versions](optional-setup.md#offer-movie-and-show-versions) |
| Bring over requests from Requestrr | [Import from Requestrr](optional-setup.md#import-from-requestrr) |
| Run it day to day | [Admin guide](admin-guide.md) |

## Moved sections

For links to the older guide.

| Older section | Now |
|---|---|
| <a id="1-before-you-start"></a>1. Before you start | [Install Requestarr](setup-guide.md#install-requestarr) |
| <a id="2-create-your-discord-bot"></a>2. Create your Discord bot | [Create the Discord bot](setup-guide.md#1-create-the-discord-bot) |
| <a id="3-install-requestarr"></a><a id="3-install-requestarr-docker-compose"></a><a id="31-start-it"></a><a id="31-build-the-image"></a><a id="32-create-an-install-folder"></a><a id="34-check-that-it-is-healthy"></a><a id="using-something-else"></a>3. Install Requestarr, 3.1 Start it | [Install](setup-guide.md#2-install) |
| <a id="32-the-first-run-setup"></a><a id="33-first-start"></a>3.2 The first-run setup | [Run the first-run setup](setup-guide.md#3-run-the-first-run-setup) |
| <a id="33-the-web-app"></a><a id="35-open-the-web-portal"></a>3.3 The web app | [Web app](reference.md#web-app) |
| <a id="34-updating"></a><a id="36-updating"></a>3.4 Updating | [Update](admin-guide.md#update) |
| <a id="35-going-back-to-an-older-version"></a>3.5 Going back to an older version | [Go back to an older version](admin-guide.md#go-back-to-an-older-version) |
| <a id="36-cant-sign-in"></a>3.6 Can't sign in | [Reset the web app's sign-in](admin-guide.md#reset-the-web-apps-sign-in) |
| <a id="37-trying-the-beta"></a>3.7 Trying the beta | [Beta](beta.md) |
| <a id="4-connect-sonarr-and-radarr"></a><a id="41-add-a-connection"></a><a id="41-api-keys"></a>4. Connect Sonarr and Radarr, 4.1 Add a connection | [Connect your apps](setup-guide.md#4-connect-your-apps) |
| <a id="42-connection-settings"></a>4.2 Connection settings | [Connection settings](reference.md#connection-settings) |
| <a id="43-several-instances-of-one-type"></a><a id="44-which-instance-a-request-goes-to"></a><a id="44-which-instance-a-users-requests-go-to"></a>4.3 Several instances, 4.4 Which instance a request goes to | [Routing](reference.md#routing) |
| <a id="45-what-happens-to-a-request"></a>4.5 What happens to a request | [Request states](reference.md#request-states) |
| <a id="46-cast-from-the-movie-database-optional"></a>4.6 Cast from The Movie Database | [Use your own Movie Database key](optional-setup.md#use-your-own-movie-database-key) |
| <a id="47-anime-sub-or-dub"></a>4.7 Anime | [Add a Sonarr for anime](optional-setup.md#add-a-sonarr-for-anime) |
| <a id="48-series-fixes"></a>4.8 Series fixes | [Series fixes](reference.md#series-fixes) |
| <a id="49-downloads-and-availability"></a><a id="48-downloads-and-availability"></a>4.9 Downloads and availability | [Requestarr's address for media managers](reference.md#requestarrs-address-for-media-managers) |
| <a id="410-upgrades"></a>4.10 Upgrades | [Upgrades](reference.md#upgrades) |
| <a id="411-movie-and-show-versions"></a>4.11 Movie and show versions | [Offer movie and show versions](optional-setup.md#offer-movie-and-show-versions) |
| <a id="412-titles-with-nearly-the-same-name"></a>4.12 Titles with nearly the same name | [Titles with similar names](reference.md#titles-with-similar-names) |
| <a id="413-titles-missing-or-wrong-in-plex"></a>4.13 Titles missing or wrong in Plex | [Plex messages](troubleshooting.md#plex-messages) |
| <a id="414-library-repair"></a><a id="414-plex-problems"></a>4.14 Library repair | [Fix titles that are wrong in Plex](admin-guide.md#fix-titles-that-are-wrong-in-plex) |
| <a id="415-a-library-thats-already-in-use"></a>4.15 A library that's already in use | [Titles already in your library](reference.md#titles-already-in-your-library) |
| <a id="5-admin-setup-in-discord"></a><a id="51-connect-the-bot"></a>5. Admin setup in Discord, 5.1 Connect the bot | [Discord bot problems](troubleshooting.md#discord-bot) |
| <a id="52-who-is-an-admin"></a><a id="53-who-sees-which-commands"></a>5.2 Who is an admin, 5.3 Who sees which commands | [Make someone an admin](admin-guide.md#make-someone-an-admin) |
| <a id="54-the-admin-channel-and-request-channels"></a><a id="58-the-announcements-channel"></a>5.4 The admin channel and request channels, 5.8 The announcements channel | [Channels](reference.md#channels) |
| <a id="55-add-your-first-user"></a>5.5 Add your first user | [Add a member](setup-guide.md#5-add-a-member) |
| <a id="56-the-member-card-access-limits-and-more"></a><a id="511-when-someone-leaves-the-server"></a>5.6 The member card, 5.11 When someone leaves | [Members](admin-guide.md#members) |
| <a id="57-when-sonarr-or-radarr-cant-be-reached"></a>5.7 When Sonarr or Radarr can't be reached | [Outages](admin-guide.md#outages) |
| <a id="59-removing-titles"></a>5.9 Removing titles | [Removing titles](admin-guide.md#removing-titles) |
| <a id="510-where-everything-is"></a>5.10 Where everything is | [Command reference](commands.md) |
| <a id="512-the-welcome-channel-and-access-requests"></a>5.12 The welcome channel and access requests | [Answer a request to join](admin-guide.md#answer-a-request-to-join) |
| <a id="513-the-bots-picture-and-banner"></a>5.13 The bot's picture and banner | [Change the bot's picture and banner](admin-guide.md#change-the-bots-picture-and-banner) |
| <a id="514-bug-reports"></a>5.14 Bug reports | [Report a problem](admin-guide.md#report-a-problem) |
| <a id="515-moving-from-requestrr"></a>5.15 Moving from Requestrr | [Import from Requestrr](optional-setup.md#import-from-requestrr) |
| <a id="6-connect-plex-optional"></a>6. Connect Plex | [Connect Plex](optional-setup.md#connect-plex) |
| <a id="7-lidarr-optional"></a>7. Lidarr | [Music requests](reference.md#music-requests) |
| <a id="8-bazarr-optional"></a>8. Bazarr | [Connect Bazarr](optional-setup.md#connect-bazarr) |
| <a id="9-troubleshooting"></a><a id="8-troubleshooting"></a>9. Troubleshooting | [Troubleshooting](troubleshooting.md) |
| <a id="10-the-provisioning-file-optional"></a><a id="101-set-it-up"></a><a id="102-how-the-file-works"></a><a id="103-connections"></a><a id="104-every-other-setting"></a><a id="42-provisioning-entries"></a>10. The provisioning file | [Development guide](development.md#provisioning-file) |
