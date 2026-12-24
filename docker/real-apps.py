"""What the real download test uses on dev: the owner's own Prowlarr for its indexers, and the stack's test SABnzbd.

Runs inside the dev stack's network (compose.yaml's real-apps service), for `dev.ps1 real-apps` and `dev.sh real-apps`:

    real-apps.py save-prowlarr   an address and an API key, one line each on standard input: checked, then kept
    real-apps.py forget-prowlarr
    real-apps.py prepare         SABnzbd's scratch folder, and its settings the first time
    real-apps.py link            the test Sonarr and Radarr given each Usenet indexer and SABnzbd, replacing earlier links
    real-apps.py unlink
    real-apps.py status
    real-apps.py --self-test

What the owner enters stays on Docker volumes no reset touches, and is never printed: not the address, the key or an
indexer's name. His Prowlarr is only ever read (every call to it goes through ask_prowlarr, which can only GET).
"""
import http.client
import json
import os
import secrets
import sys
import urllib.error
import urllib.parse
import urllib.request

PROWLARR_FILE = "/kept/prowlarr.json"
SABNZBD_KEY_FILE = "/kept/sabnzbd-api-key"
SABNZBD_SETTINGS = "/sabnzbd/sabnzbd.ini"
SABNZBD_HOST = "sabnzbd-test"
SABNZBD_PORT = 8080
SCRATCH = "/data/real-test"
# The user the test apps run as (compose.yaml's PUID and PGID).
APP_USER = 1000
# Everything this makes in the test Sonarr and Radarr starts with this, which is how unlink finds it.
LINK_NAME = "Real test: "
# How a container reaches this PC, where "localhost" would be the container itself.
THIS_PC = "host.docker.internal"
TIMEOUT_SECONDS = 60
# name, address, the variable with its key, its first Newznab category (they come in thousands), the field that holds its
# SABnzbd category, that category
APPS = (
    ("Sonarr", "http://sonarr-test:8989", "SONARR_TEST_API_KEY", 5000, "tvCategory", "tv"),
    ("Radarr", "http://radarr-test:7878", "RADARR_TEST_API_KEY", 2000, "movieCategory", "movies"),
)


class Problem(Exception):
    """Something to tell the person running the command, in words that hold nothing they entered."""


def call(url, key, method="GET", body=None):
    request = urllib.request.Request(url, method=method, headers={"X-Api-Key": key, "Content-Type": "application/json"},
                                     data=None if body is None else json.dumps(body).encode())
    with urllib.request.urlopen(request, timeout=TIMEOUT_SECONDS) as answer:
        text = answer.read().decode()
        return json.loads(text) if text else None


def ask_prowlarr(prowlarr, path):
    try:
        return call(prowlarr["address"] + path, prowlarr["key"])
    except urllib.error.HTTPError as error:
        if error.code in (401, 403):
            raise Problem("Prowlarr didn't take that API key. It's in Prowlarr under Settings, General.") from None
        raise Problem("Prowlarr answered with an error (HTTP %d)." % error.code) from None
    except json.JSONDecodeError:
        raise Problem("Something answers at that address, but it isn't Prowlarr.") from None
    except (OSError, ValueError, http.client.HTTPException):
        raise Problem("Nothing answers at that address. Use the one you open Prowlarr at, like http://192.168.1.10:9696.") from None


def container_address(typed):
    """The address as a container reaches it: http when no scheme was typed, this PC by the name containers have for it."""
    address = typed.strip().rstrip("/")
    if "://" not in address:
        address = "http://" + address
    try:
        parts = urllib.parse.urlsplit(address)
        host, port = parts.hostname, parts.port
    except ValueError:
        raise Problem("That isn't a web address. Use the one you open Prowlarr at, like http://192.168.1.10:9696.") from None
    if host in ("localhost", "127.0.0.1", "::1"):
        parts = parts._replace(netloc=THIS_PC + (":%d" % port if port else ""))
    return urllib.parse.urlunsplit(parts)


def keep(path, text):
    """Only this container's root may read it."""
    with open(os.open(path, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600), "w", encoding="utf-8") as handle:
        handle.write(text)


def kept_prowlarr():
    if not os.path.exists(PROWLARR_FILE):
        return None
    with open(PROWLARR_FILE, encoding="utf-8") as handle:
        return json.load(handle)


def usenet_indexers(prowlarr):
    return [i for i in ask_prowlarr(prowlarr, "/api/v1/indexer") if i["enable"] and i["protocol"] == "usenet"]


def save_prowlarr():
    # PowerShell puts a byte order mark in front of what it pipes when its console is on UTF-8.
    sys.stdin.reconfigure(encoding="utf-8-sig")
    address, key = sys.stdin.readline().strip(), sys.stdin.readline().strip()
    if not address or not key:
        raise Problem("Both the address and the API key are needed. Nothing was saved.")
    prowlarr = {"address": container_address(address), "key": key}
    status = ask_prowlarr(prowlarr, "/api/v1/system/status")
    if not isinstance(status, dict) or status.get("appName") != "Prowlarr":
        raise Problem("Something answers at that address, but it isn't Prowlarr.")
    count = len(usenet_indexers(prowlarr))
    keep(PROWLARR_FILE, json.dumps(prowlarr))
    print("Prowlarr is linked: %d Usenet indexer%s turned on there. It stays linked after resets and restarts."
          % (count, "" if count == 1 else "s"))


def forget_prowlarr():
    if os.path.exists(PROWLARR_FILE):
        os.remove(PROWLARR_FILE)
    # The links in the test apps hold the address and the key too.
    unlink()
    print("Prowlarr's address and key are forgotten.")


def sabnzbd_key():
    if not os.path.exists(SABNZBD_KEY_FILE):
        keep(SABNZBD_KEY_FILE, secrets.token_hex(16))
    with open(SABNZBD_KEY_FILE, encoding="utf-8") as handle:
        return handle.read()


def prepare():
    for folder in (SCRATCH, SCRATCH + "/incomplete", SCRATCH + "/complete"):
        os.makedirs(folder, exist_ok=True)
        os.chown(folder, APP_USER, APP_USER)
    if os.path.exists(SABNZBD_SETTINGS):
        return
    # The owner's servers go in this file too, so once it's there it's never opened again.
    lines = ["[misc]", "api_key = " + sabnzbd_key(), "host_whitelist = %s," % SABNZBD_HOST, "download_dir = %s/incomplete" % SCRATCH,
             "complete_dir = %s/complete" % SCRATCH, "check_new_rel = 0", "auto_browser = 0",
             "[categories]", "[[*]]", "name = *", "pp = 3", "script = None", "priority = 0"]
    for *_, category in APPS:
        lines += ["[[%s]]" % category, "name = %s" % category, "dir = %s" % category]
    keep(SABNZBD_SETTINGS, "\n".join(lines) + "\n")
    os.chown(SABNZBD_SETTINGS, APP_USER, APP_USER)


def filled(schema, name, values, **options):
    """A new indexer or download client from the app's own blank one."""
    fields = [dict(field, value=values.get(field["name"], field.get("value"))) for field in schema["fields"]]
    return dict(schema, name=LINK_NAME + name, fields=fields, **options)


def blank(address, key, kind, implementation):
    return next(s for s in call("%s/api/v3/%s/schema" % (address, kind), key) if s["implementation"] == implementation)


def categories(indexer, first):
    """Which of the thousand categories from FIRST the indexer has, its sub-categories included."""
    top = indexer.get("capabilities", {}).get("categories", [])
    every = [c for t in top for c in [t] + t.get("subCategories", [])]
    return sorted({c["id"] for c in every if first <= c["id"] < first + 1000})


def links(address, key):
    """What the real test added to an app: each one's kind and id."""
    return [(kind, item["id"]) for kind in ("indexer", "downloadclient")
            for item in call("%s/api/v3/%s" % (address, kind), key) if item["name"].startswith(LINK_NAME)]


def unlink_app(name, address, key):
    try:
        for kind, number in links(address, key):
            call("%s/api/v3/%s/%d" % (address, kind, number), key, "DELETE")
    except OSError:
        raise Problem("The test %s didn't answer, so its links are still there." % name) from None


def link_app(app, prowlarr, indexers):
    """SABnzbd and each of the owner's indexers in one test app; how many indexers it took. Only searches made by hand
    use them: RSS and automatic search stay off, so nothing but the real test ever grabs anything."""
    name, address, key_name, first_category, category_field, category = app
    key = os.environ[key_name]
    unlink_app(name, address, key)
    client = filled(blank(address, key, "downloadclient", "Sabnzbd"), "SABnzbd", {
        "host": SABNZBD_HOST, "port": SABNZBD_PORT, "apiKey": sabnzbd_key(), category_field: category}, enable=True)
    try:
        call(address + "/api/v3/downloadclient", key, "POST", client)
    except OSError:
        raise Problem("The test %s couldn't use the test SABnzbd." % name) from None
    newznab = blank(address, key, "indexer", "Newznab")
    taken = 0
    for indexer in indexers:
        wanted = categories(indexer, first_category)
        if not wanted:
            continue
        linked = filled(newznab, indexer["name"], {
            "baseUrl": "%s/%d/" % (prowlarr["address"], indexer["id"]), "apiPath": "/api", "apiKey": prowlarr["key"],
            "categories": wanted}, enableRss=False, enableAutomaticSearch=False, enableInteractiveSearch=True)
        try:
            call(address + "/api/v3/indexer?forceSave=true", key, "POST", linked)
            taken += 1
        except OSError:
            # Its answer can name the address, so it isn't shown.
            print("The test %s couldn't use one of the indexers: test it in Prowlarr." % name)
    return taken


def link():
    prowlarr = kept_prowlarr()
    if not prowlarr:
        raise Problem("Prowlarr isn't linked yet: run real-apps prowlarr first.")
    indexers = usenet_indexers(prowlarr)
    if not indexers:
        raise Problem("Prowlarr has no Usenet indexer turned on.")
    for app in APPS:
        taken = link_app(app, prowlarr, indexers)
        print("The test %s has the test SABnzbd and %d of %d indexers (searches by hand only)." % (app[0], taken, len(indexers)))
        if not taken:
            raise Problem("Without an indexer the test %s can't search." % app[0])


def unlink():
    problems = []
    for name, address, key_name, *_ in APPS:
        try:
            unlink_app(name, address, os.environ[key_name])
        except Problem as problem:
            problems.append(str(problem))
    if problems:
        raise Problem("\n".join(problems))
    print("The test Sonarr and Radarr are linked to neither Prowlarr nor SABnzbd.")


def status():
    print("Prowlarr: %s" % ("address and key saved" if kept_prowlarr() else "not linked"))
    for name, address, key_name, *_ in APPS:
        try:
            state = "linked for the real test" if links(address, os.environ[key_name]) else "not linked"
        except OSError:
            state = "not answering"
        print("Test %s: %s" % (name, state))


def self_test():
    indexer = {"capabilities": {"categories": [{"id": 5000, "subCategories": [{"id": 5040}, {"id": 5030}]}, {"id": 2000}, {"id": 100001}]}}
    checks = [
        ("no scheme typed", container_address("192.168.1.10:9696/") == "http://192.168.1.10:9696"),
        ("a path is kept", container_address("https://example.test/prowlarr/") == "https://example.test/prowlarr"),
        ("this PC", container_address("localhost:9696") == "http://%s:9696" % THIS_PC),
        ("show categories", categories(indexer, 5000) == [5000, 5030, 5040]),
        ("movie categories", categories(indexer, 2000) == [2000]),
        ("an indexer without categories", categories({}, 2000) == []),
        ("only the named fields change", filled({"fields": [{"name": "a", "value": 1}, {"name": "b"}]}, "x", {"b": 2})["fields"]
         == [{"name": "a", "value": 1}, {"name": "b", "value": 2}]),
    ]
    failed = [name for name, passed in checks if not passed]
    print("Self-test: %d of %d passed%s" % (len(checks) - len(failed), len(checks), "".join("\n  failed: " + f for f in failed)))
    return 1 if failed else 0


COMMANDS = {"save-prowlarr": save_prowlarr, "forget-prowlarr": forget_prowlarr, "prepare": prepare, "link": link,
            "unlink": unlink, "status": status}


def main():
    command = sys.argv[1] if len(sys.argv) == 2 else ""
    if command == "--self-test":
        return self_test()
    if command not in COMMANDS:
        print(__doc__)
        return 2
    try:
        COMMANDS[command]()
        return 0
    except Problem as problem:
        print(problem)
        return 1


if __name__ == "__main__":
    sys.exit(main())
