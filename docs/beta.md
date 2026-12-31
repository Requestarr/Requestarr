# Beta

The beta gets each version first, and it can break. Run it beside your released Requestarr, with its own Discord server, bot, folder and port.

## Install the beta

1. Create a second Discord server and a second bot, as in [Create the Discord bot](setup-guide.md#1-create-the-discord-bot).
2. Create a folder named `requestarr-beta`. In it, create `compose.yaml`:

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

3. Follow [Install](setup-guide.md#2-install) from step 2, then the rest of that guide. Use port 9798.

**Result:** the web app's logo says BETA.

## Use your existing apps

The beta can share Sonarr, Radarr and Lidarr with your released Requestarr. Requests, members and limits are separate.

| Action in the beta | Files in your library |
|---|---|
| Removing a title, with **Delete files in media managers** off (the default) | Kept |
| `/replace` | The replaced file is deleted |
| Lowering an artist's quality | The artist's files are deleted and downloaded again |

## Update the beta

Same as [Update](admin-guide.md#update), in the beta's folder.

## Run a specific build

1. In `compose.yaml`, set the image to that build, such as `ghcr.io/requestarr/requestarr:0.7.0067-beta`.
2. Run `docker compose up -d`.
3. If the build is older than the one you had, restore its backup: [Go back to an older version](admin-guide.md#go-back-to-an-older-version), steps 3 and 4.

To follow the newest beta again, set the image back to `requestarr/requestarr:beta`.

## Remove the beta

1. In the beta's folder, run `docker compose down`.
2. Delete the folder.
3. In each app, open **Settings → Connect** and delete `Requestarr Beta (availability)`.

## Move the beta's data to the released version

1. Wait until the released version's number is the same as the beta's, or higher.
2. If you also run the released version, run `docker compose down` in its folder. In each app, delete the connection `Requestarr (availability)`.
3. In the beta's `compose.yaml`, change `beta` to `latest`.
4. Run `docker compose up -d`.

## Moved sections

For links to the older page.

| Older section | Now |
|---|---|
| <a id="what-you-need"></a><a id="b1-download-the-image"></a><a id="b2-run-it"></a><a id="b9-with-a-compose-file-instead"></a><a id="b3-the-first-run-setup"></a><a id="b5-check-requestarr-in-discord"></a><a id="after-installing-check"></a>What you need, Download the image, Run it, With a compose file | [Install the beta](#install-the-beta) |
| <a id="b4-delete-files-and-why-it-starts-off"></a>Delete files, and why it starts off | [Use your existing apps](#use-your-existing-apps) |
| <a id="b6-updating"></a>Updating | [Update the beta](#update-the-beta) |
| <a id="b7-going-to-a-specific-build"></a><a id="b8-rolling-back"></a>Going to a specific build, Rolling back | [Run a specific build](#run-a-specific-build) |
| <a id="taking-the-beta-down"></a><a id="earlier-beta-setups"></a>Taking the beta down | [Remove the beta](#remove-the-beta) |
