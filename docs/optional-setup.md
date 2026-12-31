# Optional setup

## Connect Plex

Shares your Plex libraries with members, by what each member can request.

1. Open **Settings → Connections**. Under **Media servers**, press **+**, then **Plex**.
2. Press **Sign in with Plex** and approve it on Plex's page.
3. Pick your **Server**. Only servers you own are listed.
4. Set what each library holds: **Movies**, **TV**, **Music** or **Not shared**.
5. Set the options:

   | Option | Default | Effect |
   |---|---|---|
   | **Editions** | Off | Members can pick a version of a title. Needs Plex Pass on the server owner's account. |
   | **Allow downloads** | Off | People you share with from now on can download. Doesn't change anyone who already has access. |
   | **Address** (Show Advanced) | Plex's own | Use it if Requestarr can't reach the server. |

6. Press **Test**, then **Save**.

**Result:** members get a **Link Plex** button on their panel. To approve them, see [Give a member Plex access](admin-guide.md#give-a-member-plex-access).

### Link people who already have access

1. Open **Members → Plex users**.
2. Match each Plex account to its Discord member.
3. Press **Link accounts**.

**Result:** they keep every library they had. No invites are sent.

The account that owns the server is tagged **Owns this server**. Linking it changes nothing in Plex.

## Connect Bazarr

Adds `/subtitles`. Needs Bazarr 1.5.3 or later, connected to the same Sonarr and Radarr.

1. In Bazarr, open **Settings → Languages** and set default language profiles. Bazarr doesn't search for a title without one.
2. In Bazarr, open **Settings → General** and copy the API key.
3. In Requestarr, open **Settings → Connections**. Under **Subtitles**, press **+**, then **Bazarr**.
4. Enter the **Address** and **API key**.
5. Pick the **Default language** and **Default type**.
6. Press **Test**, then **Save**.

**Result:** `/subtitles` appears in Discord.

## Add a Sonarr for anime

1. Set up a second Sonarr with its own root folder.
2. Add it under **Settings → Connections**, as in [Connect your apps](setup-guide.md#4-connect-your-apps).
3. Set **What this Sonarr is for** to **Anime**.
4. Add its root folder to your media server as a separate library.

**Result:** shows with the genre Anime go to this Sonarr. All others go to the first one.

> **The two Sonarrs need different root folders and different libraries.** With a shared root folder they overwrite each other's files. In a shared library, a show in both appears twice.

## Offer movie and show versions

Members pick a version, such as Extended or Director's Cut, on a title's card. Needs **Editions** on in the Plex connection.

### Movies

Special cuts need their own Radarr. Without one, cards offer only the standard cut and the default version.

1. Set up a second Radarr with its own root folder, such as `/movies-editions`.
2. Add it under **Settings → Connections** and set **What this Radarr is for** to **Special editions**.
3. In Plex, add its root folder to your existing movie library.

**Result:** both cuts show under one title in Plex. The second Radarr holds one cut of each movie.

### Shows

Set **Extended episodes** on the Sonarr connection:

| Value | Effect |
|---|---|
| **Replace standard** | Extended episodes replace the standard ones. |
| **Separate show** | The extended show goes to a second Sonarr set to **Special editions**. Add that Sonarr's root folder to your Plex TV library. Needs Plex Media Server 1.43.3 or later. |

### Default version

**Default version** on each connection is used when a member doesn't pick one. If no release of that version is found, the title arrives in another.

## Import from Requestrr

Reads Requestrr's channels and records who asked for what. Nothing in those channels is posted, edited or deleted.

1. In the [Discord Developer Portal](https://discord.com/developers/applications), open your application, then **Bot**. Turn on **Message Content Intent** and save.
2. Give the bot **View Channel** and **Read Message History** on each Requestrr channel.
3. In Requestarr, open **Settings → Import from Requestrr**.
4. If the channels are in another server, press **+** and add the bot there.
5. Select the channels. **Show every channel** lists the ones Requestrr didn't answer in.
6. Select the roles whose members you want to bring in, including people who never requested anything.
7. Check the list of requests: who asked, when, and whether the title is in your library.
8. Press **Import**.

**Result:**

- Requests keep their original dates.
- Titles not in your library are kept as history. Nothing is sent to your apps.
- Everyone who asked is under **Members** as **Imported, not onboarded**. Press **Onboard** to give them a channel.

You can import again. Only new requests are added.

### Post the history in members' channels

| For | Do this |
|---|---|
| One member | They type `/history`, or you press **Post History** on their page |
| Everyone | Type `/admin history` without a member |
| Each member as they're onboarded | Turn on **Post when onboarding** in the Discord server's window |

Each request is posted once, without a ping.

### Remove the bot from Requestrr's server

Press that server's card and **Remove the bot from this server**. Imported requests are kept.

## Use your own Movie Database key

The image includes a key. Do this only to use your own.

1. Create an account at [themoviedb.org](https://www.themoviedb.org). Open **Settings → API** and request a developer key.
2. In `compose.yaml`, add it under `environment:`

   ```yaml
   REQUESTARR_TMDB_API_KEY: your-key
   ```

3. Run `docker compose up -d`.

Requestarr uses TMDB and the TMDB APIs but is not endorsed, certified, or otherwise approved by TMDB. With your own key, The Movie Database's terms of use apply to you.
