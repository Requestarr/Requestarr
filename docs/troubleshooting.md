# Troubleshooting

Start with **System → Status**. It lists every problem Requestarr knows about, with the cause.

## Installing

| Problem | Fix |
|---|---|
| The container restarts, or isn't healthy | Run `docker compose logs requestarr`. If access to `/config` is denied, run `sudo chown 1654:1654 config`, then `docker compose restart`. |
| The web app doesn't open | Something else may use port 9797. Change the first number in `"9797:9797"` and run `docker compose up -d`. |
| You forgot the username or password | [Reset the web app's sign-in](admin-guide.md#reset-the-web-apps-sign-in) |

## Discord bot

| Problem | Fix |
|---|---|
| "Private application cannot have a default authorization link" | In the Developer Portal, set **Installation → Install Link** to **None**. Then turn off **Public Bot**. |
| The bot stays offline | Check **System → Status**. Usually the token is wrong, or the bot isn't in the server. |
| The bot can't create or give roles | Move its role higher in **Server Settings → Roles** |
| Members who leave aren't noticed | Turn on **Server Members Intent** in the Developer Portal |
| A warning about Pin Messages | Turn on **Pin Messages** for the bot's role |
| Discord shows old commands after an update | Press Ctrl+R in Discord, or quit and reopen it |

## Commands

| Problem | Cause and fix |
|---|---|
| A type is missing from `/request` | The member's access to it is off, or no app for it has connected yet |
| An admin can't see `/admin` | They don't have **Manage Server**. See [Make someone an admin](admin-guide.md#make-someone-an-admin). |
| "Only the Requestarr admin can use this command" | You aren't the server's owner and don't have the **Requestarr Admin** role |
| "Admin commands only work in the Requestarr admin channel" | Use `#requestarr-admin` |

## Connections

| Problem | Fix |
|---|---|
| "Backend check failed" | Open the connection the message names. Correct the address, API key, quality profile or root folder, or update the app. |
| "can't reach Requestarr at …" | Correct [Requestarr's address for media managers](reference.md#requestarrs-address-for-media-managers). Until then, downloads are checked every 15 minutes. |
| A name or address Requestarr is reached by is refused | Add it to **Allowed Hosts** in **Settings → General**. List every name and address, including the one your apps use. |
| Bazarr finds nothing for a title | Give the title a language profile in Bazarr |

## Plex messages

| Message | Fix |
|---|---|
| None of Plex's libraries has the folder | Add the folder to a Plex library, or check the drive Plex sees |
| Plex can't play the file. It looks damaged. | Use `/replace` |
| Plex sees the file but doesn't add it | Use `/replace` |
| Plex has the file in more than one folder | Rename one of the folders, or correct the match in Plex |
| Requestarr can't tell if the folder is this title's | If it is, use **Fix Match** in Plex |
| Plex keeps showing it as another title | Use **Fix Match** in Plex |
| Its old entry is still in Plex, with no file | Delete the entry in Plex, unless it's a title of its own |
| Plex keeps it in its trash | Empty that library's trash in Plex |
| Its files may only be on a disk that's away | Reconnect the drive. If the files are gone, delete the entry in Plex. |
| Files Plex had are gone. Is a disk away? | Reconnect the drive. If the files are gone, empty the library's trash in Plex. |
| Plex keeps it there twice | Use **Merge** on the two entries in Plex |

When Library repair shows two titles for the same files:

| The files are | Do this |
|---|---|
| The title in your app | Press **Fix** |
| The title in Plex, and nobody requested it | Add that title in your app and remove the other |
| The title in Plex, and someone requested it | Use `/replace` |
| Some of each | Use `/replace` on the files the row names |
| Not clear | Press **Change Plex** if your app is right. Otherwise press **Ignore**. |
