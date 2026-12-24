"""Movie and show versions on one local stack: test apps for Special editions, and releases to find.

    test-editions.py up         starts a stand-in indexer (stand-in-indexer.py), a second test Radarr and a second test Sonarr,
                                and lets all four test apps find its releases and download them to a folder of their own;
                                prints the two new apps' addresses as JSON
    test-editions.py deliver    everything the four apps have asked for so far arrives, each under its release's name, and is
                                imported; prints the files now in the library, one path a line
    test-editions.py releases   the releases each app was given, one "app: name" a line
    test-editions.py down       removes what up made, from the stack's own test Sonarr and Radarr too

An app here does all of it itself: it searches, picks a release, asks a download client for it (Usenet Blackhole, a pair of
folders) and imports what appears. The videos are eleven minutes of nothing, long enough not to be taken for samples. The
second apps use the same API keys as the stack's own test apps.

Only ever touches one local dev stack or lane (compose project from REQUESTARR_COMPOSE_PROJECT): the containers it makes
itself, the stack's test Sonarr and Radarr and the test media. Reads the test apps' keys from the environment and never
prints them. Needs Python 3 and Docker.
"""
import json
import os
import re
import shlex
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
PROJECT = os.environ.get("REQUESTARR_COMPOSE_PROJECT", "requestarr-dev")
ALLOWED = re.compile(r"requestarr-dev(-lane\d+)?")
PYTHON_IMAGE = os.environ.get("PYTHON_IMAGE", "python:3-alpine")
VIDEO_IMAGE = os.environ.get("BAZARR_TEST_IMAGE", "lscr.io/linuxserver/bazarr:latest")
INDEXER = f"{PROJECT}-test-indexer"
INDEXER_PORT = 8080
NAME = "Requestarr stand-in"
DOWNLOADS = "/data/editions-downloads"
VIDEO = f"{DOWNLOADS}/video.mkv"
VIDEO_SECONDS = 660
WAIT_SECONDS = 180
# The four apps. root: the second ones' root folder, which up makes; the stack's own have theirs already.
APPS = {
    "radarr": {"kind": "radarr", "port": 7878, "category": 2040, "library": "/data/movies"},
    "sonarr": {"kind": "sonarr", "port": 8989, "category": 5040, "library": "/data/tv"},
    "radarr-editions": {"kind": "radarr", "port": 7878, "category": 2040, "library": "/data/movies-editions", "own": True},
    "sonarr-editions": {"kind": "sonarr", "port": 8989, "category": 5040, "library": "/data/tv-editions", "own": True},
}


def fail(message):
    print(f"test-editions: {message}", file=sys.stderr)
    sys.exit(1)


def docker(*command, check=True):
    out = subprocess.run(["docker", *command], capture_output=True, text=True, encoding="utf-8")
    if check and out.returncode != 0:
        fail(f"docker {command[0]}: {out.stderr.strip() or out.stdout.strip()}")
    return out.stdout.strip()


def media(script, user="1000:1000"):
    """Runs a script on the test media in a container of an image that has ffmpeg."""
    return docker("run", "--rm", "-u", user, "-v", f"{PROJECT}_test-media:/data", "--entrypoint", "sh", VIDEO_IMAGE, "-c", script)


def container(app):
    return f"{PROJECT}-{app}" if APPS[app].get("own") else f"{PROJECT}-{app}-test-1"


def key(app):
    name = f"{APPS[app]['kind'].upper()}_TEST_API_KEY"
    return os.environ.get(name) or fail(f"{name} isn't set")


def address(app):
    port = docker("port", container(app), f"{APPS[app]['port']}/tcp").splitlines()[0].rsplit(":", 1)[1]
    return f"http://127.0.0.1:{port}"


def call(app, method, resource, body=None, **query):
    url = f"{address(app)}/api/v3/{resource}" + ("?" + urllib.parse.urlencode(query) if query else "")
    data = None if body is None else json.dumps(body).encode()
    request = urllib.request.Request(url, data=data, method=method, headers={"X-Api-Key": key(app), "Content-Type": "application/json"})
    try:
        with urllib.request.urlopen(request, timeout=120) as response:
            text = response.read().decode()
            return json.loads(text) if text else None
    except urllib.error.HTTPError as error:
        # An app still starting answers 5xx; the waits try again.
        if error.code >= 500:
            raise
        fail(f"{app} refused {method} {resource}: HTTP {error.code} {error.read().decode()[:300]}")


def wait_until(ready, what):
    until = time.monotonic() + WAIT_SECONDS
    while time.monotonic() < until:
        try:
            if ready():
                return
        except (urllib.error.URLError, ConnectionError, TimeoutError):
            pass
        time.sleep(1)
    fail(f"{what} didn't happen in {WAIT_SECONDS} seconds")


def up():
    down()
    folders = [app["library"] for app in APPS.values()] + [f"{DOWNLOADS}/{name}/{end}" for name in APPS for end in ("nzb", "done")]
    media(f"mkdir -p {' '.join(folders)} && chown -R 1000:1000 {DOWNLOADS} {' '.join(a['library'] for a in APPS.values() if a.get('own'))}", user="0")
    # One frame a second in full HD: the apps take the quality from the picture's size over the name's.
    media(f"ffmpeg -v error -y -f lavfi -i color=c=black:s=1920x1080:r=1:d={VIDEO_SECONDS} -f lavfi -i anullsrc=r=22050:cl=mono "
          f"-t {VIDEO_SECONDS} -c:v libx264 -preset ultrafast -c:a aac -b:a 16k -metadata:s:a:0 language=eng {VIDEO}")

    network = f"{PROJECT}_default"
    docker("create", "--name", INDEXER, "--network", network, PYTHON_IMAGE, "python", "-I", "-u", "/stand-in-indexer.py")
    docker("cp", os.path.join(HERE, "stand-in-indexer.py"), f"{INDEXER}:/stand-in-indexer.py")
    docker("start", INDEXER)

    for app in (name for name, about in APPS.items() if about.get("own")):
        start(app, network)
    for app in APPS:
        wait_until(lambda: call(app, "GET", "system/status"), f"{app} starting")
        connect(app)
    print(json.dumps({app: {"url": address(app), "network": f"http://{container(app)}:{APPS[app]['port']}", "root": APPS[app]["library"]}
                      for app in APPS if APPS[app].get("own")}))


def start(app, network):
    kind = APPS[app]["kind"]
    # The key by name only: docker reads its value from this process's environment, so no command line has it.
    os.environ[f"{kind.upper()}__AUTH__APIKEY"] = key(app)
    settings = ["PUID=1000", "PGID=1000", "TZ=Etc/UTC", f"{kind.upper()}__AUTH__APIKEY", f"{kind.upper()}__AUTH__METHOD=External",
                f"{kind.upper()}__AUTH__REQUIRED=DisabledForLocalAddresses", f"{kind.upper()}__LOG__ANALYTICSENABLED=false"]
    image = docker("inspect", container(kind), "--format", "{{.Config.Image}}")
    docker("run", "-d", "--name", container(app), "--network", network, "-p", f"127.0.0.1::{APPS[app]['port']}",
           *[part for setting in settings for part in ("-e", setting)], "-v", f"{PROJECT}_test-media:/data", image)


def connect(app):
    """The stand-in indexer, a download folder of its own, and for a second app its root folder."""
    indexer = {"baseUrl": f"http://{INDEXER}:{INDEXER_PORT}", "apiPath": "/api", "apiKey": "", "categories": [APPS[app]["category"]]}
    client = {"nzbFolder": f"{DOWNLOADS}/{app}/nzb", "watchFolder": f"{DOWNLOADS}/{app}/done"}
    add(app, "indexer", "Newznab", indexer, enableRss=False, enableAutomaticSearch=True, enableInteractiveSearch=True, priority=1)
    add(app, "downloadclient", "UsenetBlackhole", client, enable=True, priority=1)
    if APPS[app].get("own"):
        call(app, "POST", "rootfolder", {"path": APPS[app]["library"]})


def add(app, resource, implementation, values, **settings):
    schema = next(s for s in call(app, "GET", f"{resource}/schema") if s["implementation"] == implementation)
    for field in schema["fields"]:
        if field["name"] in values:
            field["value"] = values[field["name"]]
    call(app, "POST", resource, {**schema, "name": NAME, **settings})


def asked_for(app):
    """The releases the app asked its download client for that haven't arrived."""
    return [line[:-len(".nzb")] for line in media(f"cd {DOWNLOADS}/{app}/nzb && ls -1").splitlines() if line.endswith(".nzb")]


def deliver():
    for app in APPS:
        for release in asked_for(app):
            arrive(app, release)
    print(media("find " + " ".join(a["library"] for a in APPS.values()) + " -name '*.mkv' | sort"))


def arrive(app, release):
    """The release's videos in the folder the app watches, imported once the app has seen them stop changing."""
    done = f"{DOWNLOADS}/{app}/done/{release}"
    files = [release] if APPS[app]["kind"] == "radarr" else episodes(app, release)
    copies = " && ".join(f"cp {VIDEO} {shlex.quote(f'{done}/{name}.mkv')}" for name in files)
    media(f"mkdir -p {shlex.quote(done)} && {copies} && rm {shlex.quote(f'{DOWNLOADS}/{app}/nzb/{release}.nzb')}")

    def imported():
        command = call(app, "POST", "command", {"name": "RefreshMonitoredDownloads"})
        while call(app, "GET", f"command/{command['id']}")["status"] not in ("completed", "failed"):
            time.sleep(1)
        time.sleep(2)
        return not media(f"find {shlex.quote(done)} -name '*.mkv' 2>/dev/null || true")

    wait_until(imported, f"{app} importing {release}")


def episodes(app, release):
    """A season's release has a video for each episode that has aired, named as the release is."""
    season = re.search(r"\.S(\d+)\.", release)
    if not season:
        return [release]
    title = re.sub(r"\W+", "", release[:season.start()]).lower()
    show = next(s for s in call(app, "GET", "series") if re.sub(r"\W+", "", s["title"]).lower().startswith(title))
    aired = [e for e in call(app, "GET", "episode", seriesId=show["id"]) if e["seasonNumber"] == int(season[1]) and e.get("airDateUtc", "9") < time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime())]
    return [release.replace(f".S{season[1]}.", f".S{season[1]}E{e['episodeNumber']:02d}.") for e in aired]


def releases():
    for app in APPS:
        for release in asked_for(app):
            print(f"{app}: {release}")


def down():
    for app in APPS:
        if not APPS[app].get("own") and docker("ps", "-q", "--filter", f"name=^{container(app)}$"):
            for resource in ("indexer", "downloadclient"):
                for ours in [r for r in call(app, "GET", resource) if r["name"] == NAME]:
                    call(app, "DELETE", f"{resource}/{ours['id']}")
    docker("rm", "-f", "-v", INDEXER, *[container(app) for app in APPS if APPS[app].get("own")], check=False)
    media(f"rm -rf {DOWNLOADS} {' '.join(a['library'] for a in APPS.values() if a.get('own'))}", user="0")


COMMANDS = {"up": up, "deliver": deliver, "releases": releases, "down": down}

if __name__ == "__main__":
    if not ALLOWED.fullmatch(PROJECT):
        fail(f"{PROJECT} isn't the local dev stack or one of its lanes.")
    if len(sys.argv) != 2 or sys.argv[1] not in COMMANDS:
        fail(f"use one of: {', '.join(COMMANDS)}")
    COMMANDS[sys.argv[1]]()
