"""The test member on a local test stack, set up through Requestarr's own paths after every up and reset.

    test-member.py set-up
    test-member.py status

set-up, on the dev and QA stacks, leaves the first of DISCORD_TEST_MEMBERS (the Discord test member) an active member
whose Plex account is the test member Plex account (plex-test-accounts.py), shared the libraries their access allows,
as a real member's would be:

    1. Plex connected, when the stack's Requestarr has none: signed in at dev's plex.tv stand-in, or on QA (which uses
       real plex.tv) as the test server owner, the stack's test Plex picked and its libraries mapped as Requestarr
       first guesses them. A connection already there is left as it is.
    2. The test member onboarded from the web app's Add member, or brought back when suspended or removed.
    3. Their Plex account linked from their member page, by the username plex.tv gives the member account's stored
       sign-in (never a written address); Requestarr then shares the test Plex with it. On QA the invite is accepted
       as the member, as their Plex app would.
    4. Dev only: Pokemon (1997) requested as the test member (the dev stack's request path, which only a local test stack
       has) and approved when it waits, so its page shows the shipped series fix and the test Sonarr holds it with the
       fix's tag. When the test Sonarr has lost it (reset-test-backends on its own) it says so: Requestarr can't send
       an approved request again, and reset-dev makes it afresh.

Each step is skipped, saying why, when what it needs isn't there (the bot isn't connected, the member isn't in the
server, the Plex test accounts aren't signed in). Nothing is changed that's already as it should be, so it's safe to
run any number of times. status says, in one line, how the test member stands now (dev.ps1's stack check).

Reads docker/secrets.env (SECRETS_FILE) and never prints a token, an email or an API key. Calls only the stack's
Requestarr, test Plex, test Sonarr and plex.tv stand-in on localhost, and plex.tv for the two Plex test accounts.
"""
import importlib.util
import json
import os
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
from xml.etree import ElementTree

HERE = os.path.dirname(os.path.abspath(__file__))
REQUESTARR = os.environ.get("REQUESTARR_URL", "http://localhost:39797").rstrip("/")
STACK = os.environ.get("STACK_NAME", "dev")
SERVER_NAME = os.environ.get("PLEX_TEST_SERVER_NAME", "Requestarr Dev test Plex")
# Dev only: the plex.tv stand-in the dev stack's Requestarr signs in at, as this PC reaches it.
STAND_IN = os.environ.get("PLEX_TV_STAND_IN_URL", "").rstrip("/")
SONARR = os.environ.get("SONARR_TEST_URL", "").rstrip("/")

# Pokemon (1997) on TheTVDB: the title the shipped series fix is for.
POKEMON = 76703
TV = "tv"
OPEN = ("pending", "approved", "available")

# How long the bot is given to connect after a start, and a share to show after a link, asked this often.
READY_TRIES = 60
SHARE_TRIES = 15
ONBOARD_TRIES = 60
ASK_EVERY_SECONDS = 2


def plex_accounts():
    """plex-test-accounts.py, for the secrets file and plex.tv calls it already makes."""
    spec = importlib.util.spec_from_file_location("plex_test_accounts", os.path.join(HERE, "plex-test-accounts.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


PLEX = plex_accounts()
SECRETS = PLEX.read_secrets()


def say(line):
    # Never a value from the secrets file, the test member's name included: the code scan treats all of it as secret.
    print("Test member: " + line, flush=True)


def call(url, method="GET", body=None, headers=None):
    """(status, answer): JSON in and out. Status 0 when it couldn't be reached."""
    data = None if body is None else json.dumps(body).encode()
    request = urllib.request.Request(url, data=data, method=method, headers=dict(headers or {}, Accept="application/json"))
    if data is not None:
        request.add_header("Content-Type", "application/json")
    try:
        with urllib.request.urlopen(request, timeout=60) as answer:
            text = answer.read().decode()
            return answer.status, json.loads(text) if text.strip() else None
    except urllib.error.HTTPError as e:
        text = e.read().decode(errors="replace")
        return e.code, json.loads(text) if text.strip().startswith(("{", "[")) else None
    except OSError:
        return 0, None


def api(path, method="GET", body=None):
    return call(REQUESTARR + path, method, body, {"X-Api-Key": SECRETS.get("REQUESTARR_API_KEY", "")})


def message(answer):
    """What Requestarr said: its message, or each field it refused (a list of validation failures)."""
    if isinstance(answer, dict):
        return answer.get("message", "no answer")
    if isinstance(answer, list):
        return "; ".join("%s: %s" % (f.get("propertyName"), f.get("errorMessage")) for f in answer if isinstance(f, dict)) or "no answer"
    return "no answer"


def wait_for_bot():
    """The server's people once the bot is connected, or None when it never is."""
    for _ in range(READY_TRIES):
        status, people = api("/api/v1/portal/server-members")
        if status == 200:
            return people
        time.sleep(ASK_EVERY_SECONDS)
    return None


def test_member_name():
    return (SECRETS.get("DISCORD_TEST_MEMBERS") or os.environ.get("DISCORD_TEST_MEMBERS") or "").split(",")[0].strip()


# 1. Plex connected.

def plex_token():
    """A token for the stack's Requestarr to sign in to Plex with: the stand-in's on dev, the test server owner's on QA."""
    if not STAND_IN:
        return SECRETS.get("PLEX_TEST_OWNER_TOKEN")
    headers = {"X-Plex-Client-Identifier": "requestarr-stack-setup", "X-Plex-Product": PLEX.PRODUCT}
    status, pin = call(STAND_IN + "/api/v2/pins", "POST", {}, headers)
    if status not in (200, 201) or not pin:
        return None
    call(STAND_IN + "/stand-in/approve?code=" + urllib.parse.quote(pin["code"]), "POST", {})
    return (call("%s/api/v2/pins/%s" % (STAND_IN, pin["id"]), headers=headers)[1] or {}).get("authToken")


def field(resource, name, value):
    for item in resource["fields"]:
        if item["name"] == name:
            item["value"] = value


def options(resource, action):
    status, answer = api("/api/v1/mediaserver/action/" + action, "POST", resource)  # Plex's getServers, getLibraries
    return (answer or {}).get("options", []) if status == 200 else []


def connect_plex():
    status, servers = api("/api/v1/mediaserver")
    if status != 200:
        return say("Plex: couldn't read the connections (HTTP %s)." % status)
    if servers:
        return True
    token = plex_token()
    if not token:
        return say("Plex isn't connected, and the test server owner isn't signed in to connect it (plex-sign-in).")
    _, schema = api("/api/v1/mediaserver/schema")
    resource = next((s for s in schema or [] if s.get("implementation") == "Plex"), None)
    if not resource:
        return say("Plex: couldn't read how to connect it.")
    resource.update(name="Plex", enable=True)
    field(resource, "authToken", token)
    # Only the stack's own test Plex, by name: on QA the test server owner's account also lists dev's.
    picked = [o for o in options(resource, "getServers") if o.get("name") == SERVER_NAME]
    if not picked:
        return say("Plex: %s isn't among the signed-in account's servers." % SERVER_NAME)
    field(resource, "serverId", picked[0]["value"])
    # The address stays empty, as the web app leaves it: Requestarr uses the one plex.tv gives for the server.
    field(resource, "libraries", options(resource, "getLibraries"))
    status, answer = api("/api/v1/mediaserver", "POST", resource)
    if status not in (200, 201):
        return say("Plex: connecting %s failed (HTTP %s): %s" % (SERVER_NAME, status, message(answer)))
    say("Plex connected: %s." % SERVER_NAME)
    return True


# 2. The test member onboarded and active.

def find_member(discord_name):
    status, members = api("/api/v1/portal/members")
    if status != 200:
        return None
    return next((m for m in members or [] if (m.get("discordName") or "").lower() == discord_name.lower()), None)


def onboard(person):
    status, started = api("/api/v1/portal/members/onboard", "POST", {"people": [{"discordId": person["id"], "name": person["name"]}], "access": [], "postHistory": False})
    if status != 200:
        return say("onboarding them failed: %s." % message(started))
    for _ in range(ONBOARD_TRIES):
        run = api("/api/v1/portal/members/onboard/" + started["id"])[1] or {}
        if run.get("isDone"):
            result = run["people"][0]
            if result["state"] == "added":
                return True
            return say("onboarding them failed: %s." % result.get("message"))
        time.sleep(ASK_EVERY_SECONDS)
    return say("onboarding them didn't finish in time.")


def active_member(people, name):
    """The test member, active: onboarded, unsuspended or onboarded again. None, having said why, when they can't be."""
    member = find_member(name)
    if member and member["status"] == "active":
        return member
    if member and member["status"] == "suspended":
        _, answer = api("/api/v1/portal/members/%d/unsuspend" % member["id"], "POST")
        say("unsuspended: %s" % message(answer))
        return find_member(name)
    person = next((p for p in people if (p.get("username") or "").lower() == name.lower()), None)
    if not person:
        return say("they aren't in the %s Discord server, so they aren't set up." % STACK)
    if onboard({"id": person["discordId"], "name": person.get("name") or name}):
        say("onboarded.")
    return find_member(name)


# 3. Their Plex account linked and shared.

def plex_username():
    user = PLEX.account(SECRETS.get("PLEX_TEST_MEMBER_TOKEN"))
    return (user or {}).get("username")


def link(member, username):
    status, detail = api("/api/v1/portal/members/%d" % member["id"])
    if status == 200 and detail["member"].get("mediaAccount") == username:
        return True
    if STAND_IN:
        # A share the stand-in kept from before a reset of Requestarr's data, so the new link's is the only one.
        call(STAND_IN + "/stand-in/shares?username=" + urllib.parse.quote(username), "DELETE")
    status, answer = api("/api/v1/portal/members/%d/media-link" % member["id"], "POST", {"username": username})
    if status != 200:
        return say("linking their Plex account failed: %s" % message(answer))
    say("linked to the test member Plex account.")
    return True


def shared_libraries(username):
    """What the stack's test Plex is shared with the member account as, read where the stack's Requestarr shares it:
    the stand-in on dev, plex.tv on QA (the member's waiting invite accepted as they would)."""
    if STAND_IN:
        shares = (call(STAND_IN + "/stand-in/shares")[1] or {}).get("shares", [])
        return [title for s in shares if s["username"] == username for title in s["libraries"]] or None
    return plex_tv_libraries()


def accept_invites(member):
    """The member's waiting invites to the stack's test Plex accepted, as their Plex app would (plex.tv answers in XML)."""
    request = urllib.request.Request(PLEX.PLEX_TV + "/api/invites/requests", headers={
        "Accept": "application/xml", "X-Plex-Token": member, "X-Plex-Client-Identifier": PLEX.client_id(), "X-Plex-Product": PLEX.PRODUCT})
    try:
        with urllib.request.urlopen(request, timeout=30) as answer:
            invites = ElementTree.fromstring(answer.read()).iter("Invite")
    except (OSError, ElementTree.ParseError):
        return
    for invite in invites:
        if any(s.get("name") == SERVER_NAME for s in invite.iter("Server")):
            query = urllib.parse.urlencode({"friend": invite.get("friend"), "server": invite.get("server"), "home": invite.get("home")})
            PLEX.call("%s/api/invites/requests/%s?%s" % (PLEX.PLEX_TV, invite.get("id"), query), method="PUT", token=member)


def plex_tv_libraries():
    member = SECRETS.get("PLEX_TEST_MEMBER_TOKEN")
    accept_invites(member)
    _, resources = PLEX.call(PLEX.PLEX_TV + "/api/v2/resources?includeHttps=1", token=member)
    server = next((r for r in resources or [] if r.get("name") == SERVER_NAME and r.get("accessToken")), None)
    if not server:
        return None
    port = os.environ.get("PLEX_TEST_PORT", "")
    _, sections = PLEX.call("http://localhost:%s/library/sections" % port, token=server["accessToken"])
    return [d["title"] for d in (sections or {}).get("MediaContainer", {}).get("Directory", [])] or None


def wait_for_share(username):
    for _ in range(SHARE_TRIES):
        libraries = shared_libraries(username)
        if libraries:
            say("shared %s." % ", ".join(sorted(libraries)))
            return True
        time.sleep(ASK_EVERY_SECONDS)
    return say("their Plex share didn't show in time; the stack check says how it stands.")


# 4. Dev only: Pokemon requested.

def sonarr_series():
    key = SECRETS.get("SONARR_TEST_API_KEY", "")
    status, found = call("%s/api/v3/series?tvdbId=%d" % (SONARR, POKEMON), headers={"X-Api-Key": key})
    return next((s for s in found or [] if s.get("tvdbId") == POKEMON), None) if status == 200 else None


def pokemon_request(member):
    status, detail = api("/api/v1/portal/members/%d" % member["id"])
    requests = (detail or {}).get("requests", []) if status == 200 else []
    return next((r for r in requests if r["contentType"] == TV and r["status"] in OPEN and r["title"].startswith("Pok") and r.get("year") == 1997), None)


def request_pokemon(member):
    open_request = pokemon_request(member)
    if open_request and open_request["status"] != "pending" and not sonarr_series():
        return say("Pokemon is requested, but the test Sonarr no longer has it: reset-dev requests it again.")
    if not open_request:
        status, answer = api("/api/v1/dev/requests", "POST", {"discordId": member["discordId"], "contentType": TV, "externalId": POKEMON})
        if status != 200:
            return say("requesting Pokemon failed: %s" % message(answer))
        open_request = pokemon_request(member)
        say("requested Pokemon (1997).")
    if open_request and open_request["status"] == "pending":
        _, answer = api("/api/v1/portal/requests/%d/approve" % open_request["id"], "POST")
        say("approved Pokemon: %s" % message(answer))
    series = sonarr_series()
    say("Pokemon is %s." % ("in the test Sonarr" if series else "not in the test Sonarr yet"))
    return bool(series)


def set_up():
    people = wait_for_bot()
    if people is None:
        return say("not set up: the %s stack's bot isn't connected." % STACK)
    name = test_member_name()
    if not name:
        return say("not set up: no DISCORD_TEST_MEMBERS.")
    connect_plex()
    member = active_member(people, name)
    if not member:
        return None
    username = plex_username()
    if not username:
        say("not linked to Plex: the test member Plex account isn't signed in (plex-sign-in).")
    elif link(member, username):
        wait_for_share(username)
    if STACK == "dev" and SONARR:
        request_pokemon(member)
    return True


def status():
    name = test_member_name()
    member = find_member(name) if name else None
    if not member:
        return say("not a member here." if name else "no DISCORD_TEST_MEMBERS.")
    detail = api("/api/v1/portal/members/%d" % member["id"])[1] or {}
    linked = (detail.get("member") or {}).get("mediaAccount")
    username = plex_username()
    libraries = shared_libraries(username) if username else None
    if not linked:
        plex_line = "not linked to Plex"
    elif username and linked == username:
        plex_line = "linked to the test member Plex account"
    else:
        plex_line = "linked to another Plex account"
    if libraries:
        share_line = ", shared %s" % ", ".join(sorted(libraries))
    elif linked:
        share_line = ", not shared"
    else:
        share_line = ""
    pokemon = ""
    if STACK == "dev" and SONARR:
        pokemon = "; Pokemon %s" % ("requested and in the test Sonarr" if pokemon_request(member) and sonarr_series() else "missing (up sets it up again)")
    return say("%s, %s%s%s." % (member["status"], plex_line, share_line, pokemon))


def main():
    command = sys.argv[1] if len(sys.argv) > 1 else ""
    if command == "set-up":
        set_up()
        return 0
    if command == "status":
        status()
        return 0
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main())
