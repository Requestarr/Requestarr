# Requestarr

Media requests in Discord for Sonarr, Radarr and Lidarr.

Each member gets a private request channel in Discord. Admins decide what each member can ask for, approve requests, and share Plex libraries to match. Titles are removed only after the people who can watch them have had a say.

## Features

### For members
- A private request channel in Discord that only the member and the admins can see.
- `/request` for movies, TV and music. Pick seasons, albums and, where there's more than one, the version.
- One request per title. Anyone else who asks for it is told when it's ready too.
- `/replace` for a bad copy, `/upgrade` for better quality, `/repair` for a title Plex shows wrong, and `/subtitles` in any language.
- Ask for Plex access from the same channel.

### For admins
- Add, suspend and remove members from Discord or the web app.
- Access for each member and content type: off, needs approval, or automatic, with optional limits.
- Approve requests from Discord or the web app.
- Share Plex libraries by each member's access. Libraries you already shared are never taken away.
- Fixes for shows that need special release settings, applied for you.
- Bring over your requests from Requestrr.

### Removing titles
Before a title is removed, everyone who can watch it is asked if they still want it. One "keep" stops the removal. Admins can override.

## Works with

| For | App | Version |
|---|---|---|
| TV | Sonarr | 4 or later |
| Movies | Radarr | 5 or later |
| Music | Lidarr | 2 or later |
| Subtitles | Bazarr | 1.5.3 or later |
| Sharing | Plex | |

You can connect more than one of each media manager. Jellyfin, comics and books are planned.

## Install

You need Docker, a Discord server you manage, and Sonarr, Radarr or Lidarr.

The image is `requestarr/requestarr` on [Docker Hub](https://hub.docker.com/r/requestarr/requestarr), for x86-64 and ARM. The [setup guide](docs/setup-guide.md) covers the Discord bot, the install and the first run.

After that:

- [Optional setup](docs/optional-setup.md): Plex, Bazarr, anime, movie and show versions, and moving from Requestrr
- [Admin guide](docs/admin-guide.md): requests, members, removals and updates
- [Reference](docs/reference.md): every page, channel, setting and limit
- [Command reference](docs/commands.md): every Discord command
- [Troubleshooting](docs/troubleshooting.md)
- [Beta](docs/beta.md)

## Architecture

- Built on the Servarr foundation, derived from [Prowlarr](https://github.com/Prowlarr/Prowlarr)
- .NET 10 backend, React web portal, SQLite storage
- Discord integration via [Discord.Net](https://github.com/discord-net/Discord.Net)

## Development

- [CHANGELOG.md](CHANGELOG.md): what changed in each version, the same notes Requestarr posts in Discord
- [docs/development.md](docs/development.md): building, tests, the release flow (`dev`, then QA, then the beta, then a release) and how version numbers follow it, the local QA and dev stacks (`.\docker\dev.ps1 up` in PowerShell, or `docker/dev.sh up`) and their helpers for testing by hand, the provisioning file, and the Discord interaction test harness
- [docs/upstream.md](docs/upstream.md): which Prowlarr commit the foundation came from, what was removed, and how to pull upstream fixes

## Background

Requestarr is inspired by [Requestrr](https://github.com/thomst08/requestrr) and is a ground-up rebuild on the Servarr foundation, adding per-user channels, access control, and governed removals. It is an independent project and is not affiliated with or endorsed by the Servarr team or the Requestrr maintainers.

Cast and episode counts come from [The Movie Database](https://www.themoviedb.org). This product uses the TMDB API but is not endorsed or certified by TMDB.

## License

Licensed under the GNU General Public License v3.0. Requestarr includes code derived from Servarr projects, which are also licensed under GPL-3.0.
