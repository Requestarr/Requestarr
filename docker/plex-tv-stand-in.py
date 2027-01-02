"""A stand-in for Plex's account service (plex.tv) on the dev stack, beside its test Plex Media Server.

Requestarr's dev stack points its plex.tv calls here (REQUESTARR_PLEX_TV_URL) and the browser's sign-in page too
(REQUESTARR_PLEX_SIGN_IN_URL), so connecting Plex and sharing its libraries can be checked without a Plex account. It
answers only the calls Requestarr makes, in plex.tv's shapes:

    POST /api/v2/pins              a sign-in PIN for an app
    GET  /api/v2/pins/<id>         the PIN, with its token once the sign-in page approved it
    GET  /auth#?code=..&forwardUrl=..   the sign-in page: approves the PIN and sends the browser back
    GET  /api/v2/user              the signed-in account (OWNER): its names and whether it has Plex Pass
    GET  /api/users                the names of the accounts with none of their own, such as a child's in a Plex Home (XML)
    GET  /api/v2/resources         the signed-in account's servers: the test Plex, at its address on the stack
    GET  /api/servers/<id>         the test Plex's libraries, numbered for sharing (XML, as plex.tv answers)
    GET  /api/servers/<id>/shared_servers          who the test Plex is shared with, and which libraries (XML)
    POST /api/servers/<id>/shared_servers          invites an account to libraries; answers with the new share (XML),
                                                   or 400 when it's shared with already, by either of its names
    GET  /api/v2/shared_servers/owned/pending      the invites to an email with no account, waiting
    POST /api/v2/sharing_settings  changes one account's settings, such as downloads, and nothing else about its share
    PUT/DELETE /api/servers/<id>/shared_servers/<share>   changes or ends a share (its settings, such as downloads,
                                                          only when the call sends them)

/stand-in/shares reads back what's shared ({"shares": [{"id", "username", "libraries": [titles], "allowSync"}]}), so checks see
what Requestarr did; DELETE on it ends one account's shares (?username=), one share (?id=), or with neither every share.
The dev stack's own setup shares the test Plex with the test member (test-member.py), so a check ends only its own.
Shares are kept in SHARES_FILE (on the stand-in's own volume), so a restart doesn't lose the share Requestarr made.
POST /stand-in/nameless shares the test Plex with an account plex.tv gives no name or email for: ?title=Kids as one in a
Plex Home, without it as an invite nobody accepted. It answers with the share ({"id"}); end it with DELETE ?id=.
POST /stand-in/accept?username=alice accepts that account's invites, as its owner would in Plex. alice@example.com is the
email alice's account goes by: an invite sent to it waits under the email alone, and is listed by both names once accepted.
POST /stand-in/refuse-downloads?username=alice refuses to change that account's downloads, until called without a name.
POST /stand-in/plex-pass?active=true|false says whether the account has Plex Pass; it does after every start.
/stand-in/ready answers once the test Plex is up and has its libraries. At start it gives the test Plex its libraries,
one per test media folder, unless they're there (the test Plex lets the stack's containers in by address, claimed or
not), and answers with the test Plex's own name.

The live plex.tv stand-in check (LivePlexTvStandInFixture) makes each of these calls to real plex.tv too, as the
throwaway test server owner, and fails when an answer here has a field plex.tv's doesn't, so the stand-in can't drift.

Only for the dev stack: it signs anyone in, and every token it hands out is its own. It knows its tokens by their
start, so a connection saved before the stand-in restarted still works.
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
from xml.etree import ElementTree
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

PORT = 8080
PLEX_HOST = os.environ.get("PLEX_TEST_HOST", "plex-test")
PLEX_PORT = 32400
# The test Plex's name until it answers with its own (the one the test server owner's claim gave it, plex-test-accounts.py).
SERVER_NAME = "Requestarr test Plex"
# The test Plex's libraries: name, Plex's kind, agent, scanner, folder (test-backends-init.sh makes the folders).
LIBRARIES = [
    ("Movies", "movie", "tv.plex.agents.movie", "Plex Movie", "/data/movies"),
    ("TV Shows", "show", "tv.plex.agents.series", "Plex TV Series", "/data/tv"),
    ("Anime", "show", "tv.plex.agents.series", "Plex TV Series", "/data/anime"),
    ("Music", "artist", "tv.plex.agents.music", "Plex Music", "/data/music"),
    # A library Requestarr never maps, as a friend may be shared one before Requestarr.
    ("Photos", "photo", "tv.plex.agents.none", "Plex Photo Scanner", "/data/photos"),
]
START_TRIES = 60
START_WAIT_SECONDS = 3

# plex.tv numbers a server's libraries for sharing apart from the server's own keys; the stand-in does too.
SECTION_ID_BASE = 1000

TOKEN_START = "stand-in-"

# An email here is the one the account named before the @ goes by.
EMAIL_DOMAIN = "@example.com"

# The made-up account everyone here signs in as, which owns the test Plex.
OWNER = {"id": 7000001, "username": "stand-in-owner", "email": "owner@stand-in.invalid"}

# Where the shares are kept between starts (compose.yaml's plex-tv-test-shares volume).
SHARES_FILE = os.environ.get("PLEX_TV_STAND_IN_SHARES", "/data/shares.json")

pins = {}
shares = {}
# The accounts connected to the owner, as plex.tv keeps them once an invite was accepted, its share ended or not.
connected = set()
state = {"ready": False, "machine": None, "name": SERVER_NAME, "shares_made": 0, "plex_pass": True, "refuses_downloads": []}
lock = threading.Lock()


def load_shares():
    try:
        with open(SHARES_FILE) as kept:
            saved = json.load(kept)
    except (OSError, ValueError):
        return
    shares.update(saved.get("shares", {}))
    connected.update(saved.get("connected", []))
    state["shares_made"] = saved.get("shares_made", 0)


def save_shares():
    """Called with the lock held, after every change to a share."""
    try:
        with open(SHARES_FILE, "w") as kept:
            json.dump({"shares": shares, "shares_made": state["shares_made"], "connected": sorted(connected)}, kept)
    except OSError as e:
        print("Couldn't keep the shares: %s" % e, flush=True)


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
            state["name"] = plex("/")["MediaContainer"].get("friendlyName") or SERVER_NAME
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


def sections():
    directories = plex("/library/sections")["MediaContainer"].get("Directory", [])
    return [(SECTION_ID_BASE + int(d["key"]), d["key"], d["title"], d["type"]) for d in directories]


def section_titles(ids):
    titles = {section_id: title for section_id, _, title, _ in sections()}
    return [titles[i] for i in ids if i in titles]


def shared_sections(ids):
    """The libraries a call shares, as plex.tv reads it: none named is every one. None when the server lacks any of them."""
    known = [section_id for section_id, _, _, _ in sections()]
    asked = [int(i) for i in ids] or known
    return asked if set(asked) <= set(known) else None


def xml_answer(element):
    return ElementTree.tostring(element, encoding="unicode")


def server_xml():
    container = ElementTree.Element("MediaContainer")
    server = ElementTree.SubElement(container, "Server", name=state["name"], machineIdentifier=state["machine"])
    for section_id, key, title, kind in sections():
        ElementTree.SubElement(server, "Section", id=str(section_id), key=key, title=title, type=kind)
    return xml_answer(container)


def ending(share, asked):
    """Whether DELETE /stand-in/shares with these query values ends this share."""
    usernames, ids = asked.get("username"), asked.get("id")
    if usernames is None and ids is None:
        return True
    return (share["username"] or share["email"]) in (usernames or []) or share["id"] in (ids or [])


def account_of(name):
    """The account a username or an email stands for."""
    return name.lower().removesuffix(EMAIL_DOMAIN)


def is_waiting_email(share):
    return bool(share["email"]) and not share.get("accepted")


def allows_downloads(share):
    # An invite sends "0" or "1", a change true or false.
    return share.get("settings", {}).get("allowSync") in (True, "1")


def share_xml(container, share):
    # As plex.tv lists a share: when it was invited, when it was accepted (0 while it waits), and each library it shares.
    shared = ElementTree.SubElement(container, "SharedServer", id=share["id"], username=share["username"],
                                    email=share["email"], invitedAt=str(share["invited"]),
                                    acceptedAt=str(share.get("accepted", 0)), userID=share["id"],
                                    allowSync="1" if allows_downloads(share) else "0")
    for section_id in share["sections"]:
        ElementTree.SubElement(shared, "Section", id=str(section_id), shared="1")


def shares_xml():
    container = ElementTree.Element("MediaContainer")
    for share in shares.values():
        # As on plex.tv, an invite to an email with no account is only among the waiting ones.
        if not is_waiting_email(share):
            share_xml(container, share)
    return xml_answer(container)


def waiting_emails():
    return [{"id": int(share["id"]), "invitedId": None, "invitedEmail": share["email"], "accepted": False,
             "machineIdentifier": state["machine"], "sharingSettings": {"allowSync": allows_downloads(share)},
             "libraries": [{"id": i} for i in share["sections"]]} for share in shares.values() if is_waiting_email(share)]


def users_xml():
    container = ElementTree.Element("MediaContainer")
    for share in shares.values():
        if share.get("title"):
            ElementTree.SubElement(container, "User", id=share["id"], title=share["title"], username="", email="")
    return xml_answer(container)


def add_share(**fields):
    """A new share, kept; called with the lock held."""
    state["shares_made"] += 1
    share = {"id": str(state["shares_made"]), "username": "", "email": "", "invited": int(time.time()), "sections": [], **fields}
    shares[share["id"]] = share
    save_shares()
    return share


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
        # An answer with no content has none, and each connection is for one call: a client that kept it for its next call
        # would lose that one.
        text = json.dumps(body) if content_type == "application/json" else body or ""
        data = b"" if status == 204 else text.encode("utf-8")
        self.send_response(status)
        self.send_header("Connection", "close")
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def signed_in(self):
        return (self.headers.get("X-Plex-Token") or "").startswith(TOKEN_START)

    def body(self):
        length = int(self.headers.get("Content-Length") or 0)
        return json.loads(self.rfile.read(length) or b"{}")

    def sharing_path(self):
        # /api/servers/<machine>[/shared_servers[/<share>]], for the test Plex only: its parts after the machine id.
        parts = urllib.parse.urlparse(self.path).path.strip("/").split("/")
        if parts[:2] != ["api", "servers"] or len(parts) < 3 or parts[2] != state["machine"]:
            return None
        return parts[3:]

    def share_call(self, update):
        # PUT and DELETE on one share: 404 when it's gone, as plex.tv answers.
        rest = self.sharing_path()
        if not self.signed_in():
            return self.answer(401, {})
        if rest is None or len(rest) != 2 or rest[0] != "shared_servers":
            return self.answer(404, {})
        with lock:
            share = shares.get(rest[1])
            if share is None:
                return self.answer(404, {})
            update(share)
            save_shares()
        return self.answer(200, {})

    def do_PUT(self):
        # Libraries change; the share's settings (downloads) change only when the call sends them, as on plex.tv.
        body = self.body()
        shared = shared_sections(body.get("shared_server", {}).get("library_section_ids", []))
        if shared is None:
            return self.answer(404, {})

        def update(share):
            share.update(sections=shared)
            share.setdefault("settings", {}).update(body.get("sharing_settings") or {})

        return self.share_call(update)

    def do_DELETE(self):
        path = urllib.parse.urlparse(self.path)
        if path.path == "/stand-in/shares":
            asked = urllib.parse.parse_qs(path.query)
            with lock:
                for share_id in [i for i, share in shares.items() if ending(share, asked)]:
                    shares.pop(share_id)
                # As if the two never were connected: the next check's invite waits again.
                connected.difference_update(account_of(name) for name in asked.get("username", []))
                save_shares()
            return self.answer(204, {})
        return self.share_call(lambda share: shares.pop(share["id"]))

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
                    pin["authToken"] = TOKEN_START + secrets.token_hex(8)
            return self.answer(204 if pin else 404, {})
        if path.path == "/stand-in/nameless":
            title = urllib.parse.parse_qs(path.query).get("title", [""])[0]
            with lock:
                share = add_share(title=title, accepted=int(time.time()) if title else 0)
            return self.answer(201, {"id": share["id"]})
        if path.path == "/stand-in/accept":
            accepting = {account_of(name) for name in urllib.parse.parse_qs(path.query).get("username", [])}
            with lock:
                for share in shares.values():
                    account = account_of(share["username"] or share["email"])
                    if account in accepting:
                        share.update(username=share["username"] or account, accepted=int(time.time()))
                        connected.add(account)
                save_shares()
            return self.answer(204, {})
        if path.path == "/stand-in/plex-pass":
            state["plex_pass"] = urllib.parse.parse_qs(path.query).get("active") == ["true"]
            return self.answer(204, {})
        if path.path == "/stand-in/refuse-downloads":
            state["refuses_downloads"] = urllib.parse.parse_qs(path.query).get("username", [])
            return self.answer(204, {})
        if path.path == "/api/v2/sharing_settings":
            return self.change_settings()
        if self.sharing_path() == ["shared_servers"]:
            return self.invite()
        return self.answer(404, {})

    def change_settings(self):
        # One account's settings, by its id or the email invited: only those sent change.
        if not self.signed_in():
            return self.answer(401, {})
        body = self.body()
        with lock:
            share = next((s for s in shares.values() if s["id"] == str(body.get("invitedId"))
                          or (s["email"] and s["email"] == body.get("invitedEmail"))), None)
            if share is None:
                return self.answer(404, {})
            if share["username"] in state["refuses_downloads"]:
                return self.answer(500, {})
            share.setdefault("settings", {}).update(body.get("settings") or {})
            save_shares()
        return self.answer(201, {})

    def invite(self):
        if not self.signed_in():
            return self.answer(401, {})
        body = self.body()
        shared = body.get("shared_server", {})
        settings = body.get("sharing_settings") or {}
        invited = shared.get("invited_email", "")
        account = account_of(invited)
        libraries = shared_sections(shared.get("library_section_ids", []))
        if libraries is None:
            return self.answer(404, {})
        with lock:
            if any(account == account_of(s["username"] or s["email"]) for s in shares.values()):
                refusal = ElementTree.Element("Response", code="400", status="You're already sharing this server with %s. "
                                              "Please edit your existing share." % invited)
                return self.answer(400, xml_answer(refusal), "application/xml")
            share = add_share(username="" if "@" in invited else invited, email=invited if "@" in invited else "",
                              sections=libraries, settings=dict(settings))
            if account in connected:
                # Someone connected already has nothing to accept.
                share.update(username=account, accepted=int(time.time()))
                save_shares()
        print("Shared the test Plex with %s" % invited, flush=True)
        # plex.tv answers an invite with the new share.
        container = ElementTree.Element("MediaContainer")
        share_xml(container, share)
        return self.answer(200, xml_answer(container), "application/xml")

    def do_GET(self):
        path = urllib.parse.urlparse(self.path).path
        if path == "/stand-in/ready":
            return self.answer(200 if state["ready"] else 503, {"ready": state["ready"]})
        if path == "/auth":
            return self.answer(200, SIGN_IN_PAGE, "text/html")
        if path.startswith("/api/v2/pins/"):
            pin = pins.get(int(path.rsplit("/", 1)[1]) if path.rsplit("/", 1)[1].isdigit() else -1)
            return self.answer(200, pin) if pin else self.answer(404, {})
        if path == "/stand-in/shares":
            with lock:
                listed = [{"id": s["id"], "username": s["username"] or s["email"],
                           "libraries": section_titles(s["sections"]),
                           "allowSync": "1" if allows_downloads(s) else "0"} for s in shares.values()]
            return self.answer(200, {"shares": listed})
        rest = self.sharing_path()
        if rest is not None:
            if not self.signed_in():
                return self.answer(401, {})
            if rest == []:
                return self.answer(200, server_xml(), "application/xml")
            if rest == ["shared_servers"]:
                with lock:
                    return self.answer(200, shares_xml(), "application/xml")
        if path == "/api/v2/shared_servers/owned/pending":
            if not self.signed_in():
                return self.answer(401, {})
            with lock:
                return self.answer(200, waiting_emails())
        if path == "/api/v2/user":
            return self.answer(200, {**OWNER, "subscription": {"active": state["plex_pass"]}}) if self.signed_in() else self.answer(401, {})
        if path == "/api/users":
            if not self.signed_in():
                return self.answer(401, {})
            with lock:
                return self.answer(200, users_xml(), "application/xml")
        if path == "/api/v2/resources":
            if not self.signed_in():
                return self.answer(401, {})
            return self.answer(200, [{
                "name": state["name"], "clientIdentifier": state["machine"], "provides": "server", "owned": True,
                "connections": [{"uri": plex_address(), "local": True, "relay": False}],
            }])
        return self.answer(404, {})


if __name__ == "__main__":
    load_shares()
    server = ThreadingHTTPServer(("0.0.0.0", PORT), StandIn)
    threading.Thread(target=set_up_plex, daemon=True).start()
    server.serve_forever()
