# Reference

Commands and buttons: [Command reference](commands.md).

## Web app

| Page | Contents |
|---|---|
| **Requests** | Every request |
| **Requests → Not requested** | Library titles nobody requested |
| **Requests → Library repair** | Titles that are wrong in the media server |
| **Members** | Every member, their access and limits |
| **Members → Plex users** | Everyone your Plex server is shared with |
| **Activity → Queue** | Everything waiting for an admin |
| **Activity → History** | Everything done, including settings changes. Kept for 1 year; change it under **Settings → Requests**. |
| **Settings** | Connections, Requests, Series Fixes, Import from Requestrr, General, UI |
| **System** | Status, Outages, Tasks, Backup, Updates, Events, Log Files |

Press `/` to search.

## Channels

| Channel | Group | Seen by | Contents |
|---|---|---|---|
| `#requestarr-admin` | Requestarr Admin | Admins | Admin panel, approvals, problems, removals, new versions |
| `#requestarr-admin-feed` | Requestarr Admin | Admins | Repairs, replacements, upgrades and Plex invites |
| `#requestarr-admin-updates` | Requestarr Admin | Admins | What's new in each version |
| `#requestarr-welcome` | Requestarr Info | Everyone | **Request access** |
| `#requestarr-announcements` | Requestarr Info | Members | News and outages. Admins can post. |
| `#requestarr-feed` | Requestarr Info | Members | Titles being added, with **Follow** |
| `#requestarr-bug-reports` | Requestarr Info | Members | Problem reports |
| `#requestarr-access-blocked` | Requestarr Info | Blocked people | Why they're blocked |
| Member channels | Requestarr Users | That member and admins | Their requests |

You can rename and reorder channels. Deleted shared channels are created again when Requestarr starts.

Discord allows 500 channels in a server, which is room for about 470 members.

## Connection settings

| Setting | Apps | Description |
|---|---|---|
| **Name** | All | What admins see. Must be unique. |
| **Address**, **API key** | All | How Requestarr reaches the app |
| **Address for links** (Show Advanced) | All | The address you open the app at, if it's different |
| **Quality profile**, **Root folder** | All | Used for new requests |
| **Metadata profile** | Lidarr | Kinds of release that need no approval |
| **Series type for new shows** | Sonarr | Standard suits most shows. Anime is detected. |
| **What this app is for** | All | Shown with more than one of an app. See [Routing](#routing). |
| **Default access for new members** | All | Approved automatically, Needs approval or Off |
| **Default language** | Sonarr | Dub or Sub, for anime |
| **Apply series fixes** | Sonarr, Radarr | Global Default, On or Off |
| **Upgrades** | All | See [Upgrades](#upgrades) |
| **Default version**, **Extended episodes** | Sonarr, Radarr | See [Offer movie and show versions](optional-setup.md#offer-movie-and-show-versions) |

### Requestarr's address for media managers

The address your apps use to tell Requestarr about downloads.

| Setup | Address |
|---|---|
| Same Compose file or Docker network | `http://requestarr:9797` |
| Another Docker network or machine | `http://<server address>:9797` |
| No Docker, same machine | `http://localhost:9797` |
| No Docker, different machines | `http://<Requestarr's machine>:9797` |

With a URL base, add it to the end: `http://requestarr:9797/requestarr`.

If an app can't reach it, Requestarr checks that app every 15 minutes instead.

## Routing

With more than one Sonarr, Radarr or Lidarr, the title decides which one gets a request.

| What it's for | Gets |
|---|---|
| **All other shows**, **movies** or **music** | Everything no other connection is for |
| **Anime** | Shows with the genre Anime |
| **Special editions** | Versions kept apart from the standard copy |
| **Nothing yet** | No new requests |

Each purpose belongs to one connection. If the connection for all other titles is off or deleted, those requests pause.

## Request states

| State | Meaning |
|---|---|
| **Waiting for approval** | An admin has to answer |
| **Request sent** | Added to the app, search started |
| **Downloading** | In the download queue |
| **Download stuck** | Something still missing had its last download refused, or not moving for 6 hours, and nothing else came for 30 minutes. Only admins see the reason. |
| **Download failed** | The same, when the last download failed |
| **Partly available** | Some seasons are ready |
| **Available** | Everything that has aired or been released is ready |
| **Removed** | Deleted from its app |

## Limits and timers

| What | Default | Change it in |
|---|---|---|
| Request limit | None | The member's card |
| Time to answer about a removal | 7 days | **Settings → Requests** |
| Reminder about a removal | Day 5 | **Settings → Requests** |
| Removal vote | 7 days | **Settings → Requests** |
| Asking to join again after a denial | 7 days | **Settings → Requests** |
| Welcome button, 5 useless presses in an hour | Wait 1 minute | **Settings → Requests** |
| Welcome button, 10 useless presses in an hour | Wait 24 hours | **Settings → Requests** |
| Welcome button, 5 more within 24 hours | Blocked | **Settings → Requests** |
| Upgrade search | 7 days | The connection's window |

## Upgrades

**Upgrades** in each connection's window controls `/upgrade`. There's one row for each quality: 480p, 720p, 1080p and 2160p, or Lossy and Lossless in Lidarr.

| Setting | Values | Default |
|---|---|---|
| **Moving up to this tier** | Automatic, Needs approval, Disabled | Automatic. 2160p needs approval. |
| **Better copies within the tier** | On: automatic. Off: needs approval. | On |
| **Give up after (days)** | Number of days | 7 |

- Members are offered your quality profiles that are better than the copy they have.
- A profile counts as its cutoff quality. With **Upgrades Allowed** off, it counts as the best quality it allows at that resolution, other than a remux.
- During an upgrade, the title uses a temporary profile named `Requestarr upgrade: …`. Afterward it returns to its own profile, or to one that includes the new quality.
- If you change the title's profile during an upgrade, the upgrade stops.

## Music requests

| Choice | What's added |
|---|---|
| **All albums (including new releases)** | Every album the metadata profile takes, and new ones |
| **Choose albums** | Only those albums |

These always need approval:

| Request | Effect of approving |
|---|---|
| A kind of album outside the metadata profile | The artist moves to a copy of the profile that includes it |
| A lower quality for an artist | The artist's files are deleted and downloaded again |

Quality applies to a whole artist.

## What Requestarr adds to your apps

It never changes or deletes your own tags, profiles or connections.

| Added | App | Purpose |
|---|---|---|
| Connection `Requestarr (availability)` | All | Reports downloads |
| Tags `requestarr-dub`, `requestarr-sub`, each with a release profile | Sonarr | Anime language |
| Tag `requestarr-only-<ID>` with a release profile | Sonarr, Radarr | Keeps titles with similar names apart |
| Tags and release profiles starting with `requestarr` | Sonarr, Radarr | [Series fixes](#series-fixes) |
| Quality profiles starting with `Requestarr` | All | [Upgrades](#upgrades) |
| Edition tag in movie file naming | The **Special editions** Radarr | Lets Plex tell cuts apart |

### Titles already in your library

| Event | What Requestarr does |
|---|---|
| Requestarr is connected | Nothing is renamed, moved or removed |
| A member requests one | Says it's available. For a show, they can still ask for missing seasons. |
| One is downloaded or upgraded | Tells nobody |
| One is removed | Only when an admin starts it |

### Searching for versions

To look for versions of a title that isn't in your library, Requestarr adds it unmonitored, searches, and removes it. Notifications you set up in the app may mention it.

### Anime release words

| Profile | Must contain one of | Must not contain |
|---|---|---|
| Dub | `Dual Audio`, `Dual-Audio`, `DualAudio`, `Multi-Audio`, `Multi Audio`, `Dubbed`, `English Dub`, `Eng Dub`, `Eng-Dub`, `EN Dub`, `[Dub]`, `(Dub)` | |
| Sub | | `Dubbed`, `English Dub`, `Eng Dub`, `Eng-Dub`, `EN Dub`, `[Dub]`, `(Dub)` |

Change them in the Sonarr's window, under **Show Advanced**. To stop using Dub and Sub, turn off **Subtitles or English dub for anime** there.

Anime is added with the series type **Anime**. If you change a show's type in Sonarr, Requestarr leaves it.

### Series fixes

Rules that stop one title from getting another title's files. Included: **Pokémon (1997): no Horizons**.

| Applies to | Setting |
|---|---|
| Everything | **Settings → Series Fixes**, **Auto Apply** |
| One connection | **Apply series fixes** in its window |
| One title | **Edit** on its page |

### Titles with similar names

For titles such as "Runner" and "The Runner", Requestarr:

- ends the folder's name with the title's ID, such as `Runner (2026) {tmdb-1377237}`
- refuses releases named as the other title
- checks each file that arrives

| Message in `#requestarr-admin` | Do this |
|---|---|
| Runner arrived as **The Runner** (2026). Removed, and searching again. | Nothing |
| Runner arrived as **The Runner** (2026). Removed, but the search failed. | Search for the title in its app |
| Check **Runner** (2026): the file may be another title. | Check the app's queue and the title's folder. Import or remove the download by hand. |

After a file like this arrives, Requestarr checks for up to 2 days that Plex shows the right title.

Two titles with the same name and year can't be told apart by release name, so neither gets a release profile.

## Plex sharing

| Event | Effect in Plex |
|---|---|
| Access to a type is turned on or off | Its libraries are shared or unshared |
| A member is suspended or removed | Everything Requestarr shared is unshared |
| A library is set to **Not shared** | Requestarr never shares it |
| Plex is disconnected in Requestarr | Shares stay as they are |
| Plex can't be reached | Requestarr tries again every 15 minutes |

Libraries you shared yourself are never taken away.

### What a repair does

1. Scans the title's folder in Plex.
2. Corrects every entry that holds the title's files, by the title's ID.
3. Moves other titles' files back to their own entries.
4. Refreshes the title's information.

To tell two titles apart, it looks up their episode and album lists where Sonarr and Lidarr get theirs. Only the title's ID is sent.

It never deletes a file or empties Plex's trash. Versions of a movie you merged by hand may be split.
