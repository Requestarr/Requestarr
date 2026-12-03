"""A stand-in for Plex's account service (plex.tv) on the dev stack, beside its test Plex Media Server.

Requestarr's dev stack points its plex.tv calls here (REQUESTARR_PLEX_TV_URL) and the browser's sign-in page too
(REQUESTARR_PLEX_SIGN_IN_URL), so connecting Plex and sharing its libraries can be checked without a Plex account. It
answers only the calls Requestarr makes, in plex.tv's shapes:

    POST /api/v2/pins              a sign-in PIN for an app
    GET  /api/v2/pins/<id>         the PIN, with its token once the sign-in page approved it
    GET  /auth#?code=..&forwardUrl=..   the sign-in page: approves the PIN and sends the browser back
    GET  /api/v2/resources         the signed-in account's servers: the test Plex, at its address on the stack

/stand-in/ready answers once the test Plex is up and has its libraries. At start it gives the test Plex (never claimed,
so it lets the stack's containers in by address) its libraries, one per test media folder, unless they're there.

Only for the dev stack: it signs anyone in, and every token it hands out is its own.
"""
import json
import os
import secrets
import socket
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

PORT = 8080
PLEX_HOST = os.environ.get("PLEX_TEST_HOST", "plex-test")
PLEX_PORT = 32400
SERVER_NAME = "Requestarr test Plex"
# The test Plex's libraries: name, Plex's kind, agent, scanner, folder (test-backends-init.sh makes the folders).
LIBRARIES = [
    ("Movies", "movie", "tv.plex.agents.movie", "Plex Movie", "/data/movies"),
    ("TV Shows", "show", "tv.plex.agents.series", "Plex TV Series", "/data/tv"),
    ("Anime", "show", "tv.plex.agents.series", "Plex TV Series", "/data/anime"),
    ("Music", "artist", "tv.plex.agents.music", "Plex Music", "/data/music"),
]
START_TRIES = 60
START_WAIT_SECONDS = 3

pins = {}
tokens = set()
state = {"ready": False, "machine": None}
lock = threading.Lock()


def plex_address():
    # By address, not name: an unclaimed Plex refuses a request that names it by host name (its guard against DNS
    # rebinding), and plex.tv gives addresses too.
    return "http://%s:%d" % (socket.gethostbyname(PLEX_HOST), PLEX_PORT)


def plex(path, method="GET"):
    request = urllib.request.Request(plex_address() + path, method=method, headers={"Accept": "application/json"})
    with urllib.request.urlopen(request, timeout=10) as answer:
        body = answer.read()
    return json.loads(body) if body else None


def set_up_plex():
    for _ in range(START_TRIES):
        try:
            state["machine"] = plex("/identity")["MediaContainer"]["machineIdentifier"]
            break
        except (OSError, urllib.error.URLError, KeyError, ValueError):
            time.sleep(START_WAIT_SECONDS)
    else:
        raise SystemExit("The test Plex didn't answer.")

    present = {d["title"] for d in plex("/library/sections")["MediaContainer"].get("Directory", [])}
    for name, kind, agent, scanner, folder in LIBRARIES:
        if name not in present:
            query = urllib.parse.urlencode({"name": name, "type": kind, "agent": agent, "scanner": scanner,
                                            "language": "en-US", "location": folder})
            plex("/library/sections?" + query, "POST")
            print("Test Plex library %s created" % name, flush=True)
    state["ready"] = True
    print("plex.tv stand-in ready", flush=True)


SIGN_IN_PAGE = """<!DOCTYPE html>
<html><head><meta charset="utf-8"><title>Plex sign-in (dev stand-in)</title></head>
<body><p>Signing in to the dev stack's test Plex...</p>
<script>
  const params = new URLSearchParams(location.hash.replace(/^#\\??/, ''));
  fetch('/stand-in/approve?code=' + encodeURIComponent(params.get('code') || ''), { method: 'POST' })
    .then(() => { location.href = params.get('forwardUrl'); });
</script></body></html>"""


class StandIn(BaseHTTPRequestHandler):
    def log_message(self, fmt, *args):
        print("%s %s" % (self.command, self.path), flush=True)

    def answer(self, status, body=None, content_type="application/json"):
        data = (json.dumps(body) if content_type == "application/json" else body or "").encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def signed_in(self):
        return self.headers.get("X-Plex-Token") in tokens

    def do_POST(self):
        path = urllib.parse.urlparse(self.path)
        if path.path == "/api/v2/pins":
            with lock:
                pin = {"id": len(pins) + 1, "code": secrets.token_hex(4), "authToken": None}
                pins[pin["id"]] = pin
            return self.answer(201, pin)
        if path.path == "/stand-in/approve":
            code = urllib.parse.parse_qs(path.query).get("code", [""])[0]
            with lock:
                pin = next((p for p in pins.values() if p["code"] == code), None)
                if pin:
                    pin["authToken"] = "stand-in-" + secrets.token_hex(8)
                    tokens.add(pin["authToken"])
            return self.answer(204 if pin else 404, {})
        return self.answer(404, {})

    def do_GET(self):
        path = urllib.parse.urlparse(self.path).path
        if path == "/stand-in/ready":
            return self.answer(200 if state["ready"] else 503, {"ready": state["ready"]})
        if path == "/auth":
            return self.answer(200, SIGN_IN_PAGE, "text/html")
        if path.startswith("/api/v2/pins/"):
            pin = pins.get(int(path.rsplit("/", 1)[1]) if path.rsplit("/", 1)[1].isdigit() else -1)
            return self.answer(200, pin) if pin else self.answer(404, {})
        if path == "/api/v2/resources":
            if not self.signed_in():
                return self.answer(401, {})
            return self.answer(200, [{
                "name": SERVER_NAME, "clientIdentifier": state["machine"], "provides": "server", "owned": True,
                "connections": [{"uri": plex_address(), "local": True, "relay": False}],
            }])
        return self.answer(404, {})


if __name__ == "__main__":
    server = ThreadingHTTPServer(("0.0.0.0", PORT), StandIn)
    threading.Thread(target=set_up_plex, daemon=True).start()
    server.serve_forever()
