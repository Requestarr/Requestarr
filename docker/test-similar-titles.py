"""Titles that differ only by "The" on one local stack: releases found by a title's ID, downloads that can arrive under
another name, and a Plex of its own that matches files itself.

    test-similar-titles.py up     lets the stack's test Radarr and Sonarr find and download from stand-in-downloads.py, and
                                  starts a Plex with the test media; prints the stand-in's and Plex's addresses as JSON
    test-similar-titles.py down   removes what up made, from the test apps too
    test-similar-titles.py damage "<path>"   turns one file of the test media into one no player can read
    test-similar-titles.py make "<path>"     puts a video of its own at that path
    test-similar-titles.py song "<path>" "<artist>" "<album's artist>" "<album>" "<title>"   puts a song with those tags there
    test-similar-titles.py remove "<path>"   deletes a file or folder of the test media behind everyone's back
    test-similar-titles.py away "<folder>"   empties a library folder, as when its disk is away; back brings it back
    test-similar-titles.py back "<folder>"
    test-similar-titles.py files             lists the library's files, with their sizes

The Plex has no account (nobody signs in to it) and answers this computer alone. Only ever touches one local dev stack or
lane (compose project from REQUESTARR_COMPOSE_PROJECT): the containers it makes itself, the stack's test Sonarr and Radarr
and the test media. Needs Python 3 and Docker.
"""
import importlib.util
import json
import os
import shlex
import sys
import urllib.parse
import urllib.request
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))


def load(name):
    """The helpers for a stack's test apps are test-editions.py's."""
    spec = importlib.util.spec_from_file_location(name.replace("-", "_"), os.path.join(HERE, f"{name}.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


stack = load("test-editions")
STAND_IN = f"{stack.PROJECT}-test-downloads"
PLEX = f"{stack.PROJECT}-test-similar-plex"
PLEX_IMAGE = os.environ.get("PLEX_TEST_IMAGE", "plexinc/pms-docker:latest")
PLEX_PORT = 32400
PORT = 8080
DOWNLOADS = "/data/similar-downloads"
LOCAL_NETWORKS = "172.16.0.0/255.240.0.0,192.168.0.0/255.255.0.0,10.0.0.0/255.0.0.0"
CATEGORIES = {"radarr": ("movieCategory", "movies"), "sonarr": ("tvCategory", "tv")}
# In a library of its own, since Plex matches a title it has had in a library by what it knew there.
PLAIN = "/data/similar-plain"
# The check's own, so the test Lidarr's folder is left alone.
MUSIC = "/data/similar-music"
SONG_SECONDS = 40
LIBRARIES = [("Movies", "movie", "tv.plex.agents.movie", "Plex Movie", "/data/movies"), ("TV", "show", "tv.plex.agents.series", "Plex TV Series", "/data/tv"),
             ("Plain folders", "movie", "tv.plex.agents.movie", "Plex Movie", PLAIN), ("Music", "artist", "tv.plex.agents.music", "Plex Music", MUSIC)]


def published(container, port):
    return "http://127.0.0.1:" + stack.docker("port", container, f"{port}/tcp").splitlines()[0].rsplit(":", 1)[1]


def plex(method, path, **query):
    url = f"{published(PLEX, PLEX_PORT)}{path}?{urllib.parse.urlencode(query)}"
    request = urllib.request.Request(url, method=method, headers={"Accept": "application/json", "X-Plex-Client-Identifier": "requestarr-check"})
    with urllib.request.urlopen(request, timeout=60) as response:
        return json.loads(response.read().decode() or "{}")


def up():
    down()
    network = f"{stack.PROJECT}_default"
    media = f"{stack.PROJECT}_test-media:/data"
    stack.media(f"mkdir -p {DOWNLOADS}/movies {DOWNLOADS}/tv {PLAIN} {MUSIC} /data/movies /data/tv && chown -R 1000:1000 {DOWNLOADS} {PLAIN} {MUSIC}", user="0")
    stack.media(f"ffmpeg -v error -y -f lavfi -i color=c=black:s=1920x1080:r=1:d={stack.VIDEO_SECONDS} -f lavfi -i anullsrc=r=22050:cl=mono "
                f"-t {stack.VIDEO_SECONDS} -c:v libx264 -preset ultrafast -c:a aac -b:a 16k -metadata:s:a:0 language=eng {DOWNLOADS}/video.mkv")

    stack.docker("create", "--name", STAND_IN, "--network", network, "-p", f"127.0.0.1::{PORT}", "-v", media, "-e", f"DOWNLOADS={DOWNLOADS}",
                 stack.PYTHON_IMAGE, "python", "-I", "-u", "/stand-in-downloads.py")
    stack.docker("cp", os.path.join(HERE, "stand-in-downloads.py"), f"{STAND_IN}:/stand-in-downloads.py")
    stack.docker("start", STAND_IN)
    stack.docker("run", "-d", "--name", PLEX, "--network", network, "-p", f"127.0.0.1::{PLEX_PORT}", "-v", media,
                 "-e", "TZ=Etc/UTC", "-e", f"ALLOWED_NETWORKS={LOCAL_NETWORKS}", PLEX_IMAGE)
    for app in CATEGORIES:
        connect(app)

    stack.wait_until(lambda: "Directory" in plex("GET", "/library/sections")["MediaContainer"] or add_libraries(), "Plex starting")
    print(json.dumps({"standIn": published(STAND_IN, PORT), "plex": published(PLEX, PLEX_PORT)}))


def add_libraries():
    for name, kind, agent, scanner, folder in LIBRARIES:
        plex("POST", "/library/sections", name=name, type=kind, agent=agent, scanner=scanner, language="en-US", location=folder)


def connect(app):
    field, category = CATEGORIES[app]
    indexer = {"baseUrl": f"http://{STAND_IN}:{PORT}", "apiPath": "/api", "apiKey": "", "categories": [stack.APPS[app]["category"]]}
    client = {"host": STAND_IN, "port": PORT, "urlBase": "/client", "apiKey": "none", field: category}
    stack.wait_until(lambda: stack.docker("exec", STAND_IN, "wget", "-qO", "/dev/null", f"http://localhost:{PORT}/api?t=caps", check=False) == "", "the stand-in starting")
    stack.add(app, "indexer", "Newznab", indexer, enableRss=False, enableAutomaticSearch=True, enableInteractiveSearch=True, priority=1)
    stack.add(app, "downloadclient", "Sabnzbd", client, enable=True, priority=1)


def down():
    for app in CATEGORIES:
        for resource in ("indexer", "downloadclient"):
            for ours in [r for r in stack.call(app, "GET", resource) if r["name"] == stack.NAME]:
                stack.call(app, "DELETE", f"{resource}/{ours['id']}")
    stack.docker("rm", "-f", "-v", STAND_IN, PLEX, check=False)
    stack.media(f"rm -rf {DOWNLOADS} {PLAIN} {MUSIC}", user="0")


def quoted(path):
    if not path.startswith(("/data/movies/", "/data/tv/", f"{MUSIC}/")) or ".." in path:
        stack.fail(f"{path} isn't in the test library.")
    return shlex.quote(path)


def damage(path):
    path = quoted(path)
    stack.media(f"test -f {path} && head -c 4096 /dev/urandom > {path}", user="0")


def make(path):
    """Plex takes two files alike for one that moved, so this one has bytes of its own after the video."""
    path = quoted(path)
    stack.media(f"mkdir -p \"$(dirname {path})\" && {{ cat {DOWNLOADS}/video.mkv; head -c 64 /dev/urandom; }} > {path}")


def song(path, artist, album_artist, album, title):
    """A hum of its own pitch, so no two songs are alike."""
    tags = " ".join(shlex.quote(part) for tag, value in (("artist", artist), ("album_artist", album_artist), ("album", album), ("title", title))
                    for part in ("-metadata", f"{tag}={value}"))
    pitch = 200 + zlib.crc32(path.encode()) % 2000
    path = quoted(path)
    stack.media(f"mkdir -p \"$(dirname {path})\" && ffmpeg -v error -y -f lavfi -i sine=frequency={pitch}:duration={SONG_SECONDS} {tags} {path}")


def remove(path):
    stack.media(f"rm -rf {quoted(path)}", user="0")


def away(folder):
    folder = quoted(f"{folder}/").rstrip("/")
    stack.media(f"mkdir -p {folder}-away && mv {folder}/* {folder}-away/", user="0")


def back(folder):
    folder = quoted(f"{folder}/").rstrip("/")
    stack.media(f"test ! -d {folder}-away || {{ mv {folder}-away/* {folder}/ && rmdir {folder}-away; }}", user="0")


def files():
    print(stack.media(f"find /data/movies /data/tv {MUSIC} -type f -exec stat -c '%s %n' {{}} + | sort -k2"))


COMMANDS = {"up": (up, 0), "down": (down, 0), "damage": (damage, 1), "make": (make, 1), "song": (song, 5), "remove": (remove, 1), "away": (away, 1),
            "back": (back, 1), "files": (files, 0)}

if __name__ == "__main__":
    if not stack.ALLOWED.fullmatch(stack.PROJECT):
        stack.fail(f"{stack.PROJECT} isn't the local dev stack or one of its lanes.")
    command, arguments = COMMANDS.get(sys.argv[1] if len(sys.argv) > 1 else None, (None, 0))
    if command is None or len(sys.argv) != 2 + arguments:
        stack.fail(f"use one of: {', '.join(COMMANDS)}")
    command(*sys.argv[2:])
