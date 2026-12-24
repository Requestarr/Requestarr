"""A throwaway Bazarr for the live subtitles check, linked to one local stack's TEST Sonarr and Radarr.

    test-bazarr.py up FOLDER..   puts a real video with subtitles inside over every video in these title folders, starts it,
                                 waits until it has read them, and prints its address and made-up API key, as JSON; with
                                 no folder it only starts it, with nothing to find subtitles for
    test-bazarr.py files         the subtitle files beside the test library's videos, one path a line
    test-bazarr.py stop          stops it, as when the owner's is down
    test-bazarr.py down          removes it and its settings

Its only source of subtitles is the video itself (Bazarr's own embedded subtitles provider), so a check decides what can
be found and nothing is asked of any subtitle site. The video, made with the ffmpeg in Bazarr's image, has English in all
three types and French, Japanese and Icelandic in full; nothing else. Titles get a language profile with French alone, so
every other language is one the title's profile doesn't have.

The videos go in before it starts: Bazarr reads a video once and keeps what it found, or that it couldn't.

Only ever touches one local dev stack or lane (compose project from REQUESTARR_COMPOSE_PROJECT): the container it makes
itself and the test media. Reads the test apps' keys from the environment and never prints them. Needs Python 3 and Docker.
"""
import json
import os
import re
import secrets
import shlex
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request

PROJECT = os.environ.get("REQUESTARR_COMPOSE_PROJECT", "requestarr-dev")
ALLOWED = re.compile(r"requestarr-dev(-lane\d+)?")
NAME = f"{PROJECT}-test-bazarr"
IMAGE = os.environ.get("BAZARR_TEST_IMAGE", "lscr.io/linuxserver/bazarr:latest")
CONFIG = "/config/config/config.yaml"
KEY_LABEL = "requestarr.test-key"
LIBRARY = ("/data/tv/", "/data/movies/")
VIDEO = "/tmp/test-video.mkv"
WAIT_SECONDS = 180
SECONDS = 25
# The video's subtitles: ISO 639-2 code, title and disposition.
TRACKS = [("eng", "", "0"), ("eng", "SDH", "hearing_impaired"), ("eng", "Forced", "forced"), ("fre", "", "0"), ("jpn", "", "0"),
          ("ice", "", "0")]
PROFILE = {"profileId": 1, "name": "French", "cutoff": None, "mustContain": [], "mustNotContain": [], "originalFormat": False, "tag": None,
           "items": [{"id": 1, "language": "fr", "audio_exclude": "False", "audio_only_include": "False", "hi": "False", "forced": "False"}]}


def fail(message):
    print(f"test-bazarr: {message}", file=sys.stderr)
    sys.exit(1)


def docker(*command, check=True):
    out = subprocess.run(["docker", *command], capture_output=True, text=True, encoding="utf-8")
    if check and out.returncode != 0:
        fail(f"docker {command[0]}: {out.stderr.strip() or out.stdout.strip()}")
    return out.stdout.strip()


def media(script):
    """Runs a script on the test media, as its app user, in a container of Bazarr's image (it has ffmpeg)."""
    return docker("run", "--rm", "-u", "1000:1000", "-v", f"{PROJECT}_test-media:/data", "--entrypoint", "sh", IMAGE, "-c", script)


def address():
    port = docker("port", NAME, "6767/tcp").splitlines()[0].rsplit(":", 1)[1]
    return f"http://127.0.0.1:{port}"


def call(method, resource, form=None, **query):
    url = f"{address()}/api/{resource}" + ("?" + urllib.parse.urlencode(query) if query else "")
    data = None if form is None else urllib.parse.urlencode(form).encode()
    key = docker("inspect", NAME, "--format", f'{{{{index .Config.Labels "{KEY_LABEL}"}}}}')
    with urllib.request.urlopen(urllib.request.Request(url, data=data, method=method, headers={"X-API-KEY": key}), timeout=60) as response:
        text = response.read().decode()
        return json.loads(text) if text else None


def wait_until(ready, what):
    until = time.monotonic() + WAIT_SECONDS
    while time.monotonic() < until:
        try:
            if ready():
                return
        except (urllib.error.URLError, ConnectionError, TimeoutError):
            pass
        time.sleep(1)
    fail(f"Bazarr didn't {what} in {WAIT_SECONDS} seconds")


def settings():
    """Its settings file as it starts: its key, and the test apps by their names on the stack's network."""
    keys = {app: os.environ.get(f"{app.upper()}_TEST_API_KEY") or fail(f"{app.upper()}_TEST_API_KEY isn't set") for app in ("sonarr", "radarr")}
    key = secrets.token_hex(16)
    config = {
        "analytics": {"enabled": False},
        "auth": {"apikey": key},
        "general": {"use_sonarr": True, "use_radarr": True, "enabled_providers": ["embeddedsubtitles"], "auto_update": False},
        "sonarr": {"ip": "sonarr-test", "port": 8989, "apikey": keys["sonarr"]},
        "radarr": {"ip": "radarr-test", "port": 7878, "apikey": keys["radarr"]},
    }
    return key, config


def up(*folders):
    down()
    videos = fill(folders) if folders else set()
    key, config = settings()
    start(key, config)
    wait_until(lambda: call("GET", "system/status"), "start")
    call("POST", "system/settings", form=[("languages-enabled", "fr"), ("languages-profiles", json.dumps([PROFILE]))])
    wait_until(lambda: videos <= read(folders), "read the test Sonarr and Radarr")
    print(json.dumps({"url": address(), "network": f"http://{NAME}:6767", "key": key, "videos": len(videos)}))


def start(key, config):
    docker("create", "--name", NAME, "--label", f"{KEY_LABEL}={key}", "--network", f"{PROJECT}_default", "-p", "127.0.0.1::6767",
           "-e", "PUID=1000", "-e", "PGID=1000", "-e", "TZ=Etc/UTC", "-v", f"{PROJECT}_test-media:/data", IMAGE)
    with tempfile.TemporaryDirectory() as folder:
        # JSON is YAML too. The image makes its app user the owner of /config when it starts.
        path = os.path.join(folder, "config")
        os.mkdir(path)
        with open(os.path.join(path, "config.yaml"), "w", encoding="utf-8") as file:
            json.dump(config, file)
        docker("cp", path, f"{NAME}:{os.path.dirname(CONFIG)}")
    docker("start", NAME)


def fill(folders):
    """The videos in these folders, each now a real one."""
    if not all(f.startswith(LIBRARY) for f in folders):
        fail(f"name title folders inside {' or '.join(LIBRARY)}")
    lines = "".join(f"{n}\n00:00:{n:02d},000 --> 00:00:{n:02d},900\nLine {n}\n\n" for n in range(1, SECONDS - 4))
    subtitles = " ".join("-i /tmp/test-video.srt" for _ in TRACKS)
    maps = " ".join(f"-map {n + 2}" for n in range(len(TRACKS)))
    names = " ".join(f"-metadata:s:s:{n} language={code} -metadata:s:s:{n} title='{title}' -disposition:s:{n} {disposition}"
                     for n, (code, title, disposition) in enumerate(TRACKS))
    where = " ".join(shlex.quote(f) for f in folders)
    found = media(f"""set -e
cat > /tmp/test-video.srt <<'SRT'
{lines}SRT
ffmpeg -v error -y -f lavfi -i testsrc=size=320x180:rate=10:duration={SECONDS} -f lavfi -i anullsrc=r=22050:cl=mono {subtitles} \\
    -map 0:v -map 1:a {maps} -t {SECONDS} -c:v libx264 -preset ultrafast -c:a aac -c:s srt -metadata:s:a:0 language=eng {names} {VIDEO}
find {where} -name '*.mkv' -exec sh -c 'cat {VIDEO} > "$1" && echo "$1"' _ {{}} \\;""")
    return set(found.splitlines()) or fail(f"no videos in {', '.join(folders)}")


def read(folders):
    """The videos of these folders Bazarr has read from their apps; their titles get the profile, without which it looks
    for nothing (given only now, as it drops a title whose profile it doesn't know yet)."""
    movies = [m for m in call("GET", "movies", length=-1)["data"] if os.path.dirname(m["path"]) in folders]
    series = [s for s in call("GET", "series", length=-1)["data"] if s["path"] in folders]
    for movie in movies:
        call("POST", "movies", radarrid=movie["radarrId"], profileid=PROFILE["profileId"])
    for show in series:
        call("POST", "series", seriesid=show["sonarrSeriesId"], profileid=PROFILE["profileId"])
    episodes = [e for s in series for e in call("GET", "episodes", **{"seriesid[]": s["sonarrSeriesId"]})["data"]]
    return {v["path"] for v in movies + episodes}


def files():
    print(media(f"find {' '.join(LIBRARY)} -name '*.srt' | sort"))


def stop():
    docker("stop", NAME)


def down():
    docker("rm", "-f", "-v", NAME, check=False)


COMMANDS = {"up": up, "files": files, "stop": stop, "down": down}

if __name__ == "__main__":
    if not ALLOWED.fullmatch(PROJECT):
        fail(f"{PROJECT} isn't the local dev stack or one of its lanes.")
    if len(sys.argv) < 2 or sys.argv[1] not in COMMANDS or (len(sys.argv) > 2 and sys.argv[1] != "up"):
        fail(f"use one of: {', '.join(COMMANDS)}")
    COMMANDS[sys.argv[1]](*sys.argv[2:])
