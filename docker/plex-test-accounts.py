"""The two throwaway Plex accounts the live Plex check uses against real plex.tv, and the stacks' test Plex claimed by one.

    plex-test-accounts.py sign-in [--owner-email <address>] [--member-email <address>] [--wait-minutes <n>]
    plex-test-accounts.py claim
    plex-test-accounts.py status

sign-in signs in the test server owner, then the test member, with Plex's own PIN sign-in: it shows a link and a code,
waits while a person opens the link signed in as that account and enters the code, then writes the account's token
to docker/secrets.env (PLEX_TEST_OWNER_TOKEN, PLEX_TEST_MEMBER_TOKEN). An account whose stored token still works is
skipped. The first sign-in records each account's email (--owner-email, --member-email), and a later sign-in as
any other Plex account is refused, so a real Plex account is never stored by mistake. Nobody types a token or a
password here.

claim claims the stack's test Plex (PLEX_TEST_URL) for the test owner, names it (PLEX_TEST_SERVER_NAME) and gives
it its test libraries. It does nothing when the owner has no token yet, and nothing but the name and libraries when
the server is already the owner's. dev.ps1 and dev.sh run it after every up and reset.

status says which accounts are signed in, without a value.

Reads and writes docker/secrets.env (SECRETS_FILE) and never prints a token. Only plex.tv and the stack's test Plex
on localhost are called, a few times a minute at most (Plex limits how often an app may ask).
"""
import json
import os
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid

HERE = os.path.dirname(os.path.abspath(__file__))
SECRETS = os.environ.get("SECRETS_FILE", os.path.join(HERE, "secrets.env"))
PLEX_TV = "https://plex.tv"
LINK = "https://plex.tv/link"
PRODUCT = "Requestarr automated checks"
# How often a waiting sign-in asks plex.tv whether it's done, and for how long by default (each code lasts as long as
# plex.tv says, about 15 minutes; a new one is made when it runs out).
POLL_SECONDS = 5
SIGN_IN_MINUTES = 15
# How long a just-started test Plex is given to answer before claim gives up: this many tries, this far apart.
START_TRIES = 30
START_WAIT_SECONDS = 2
ACCOUNTS = (
    ("owner", "test server owner", "PLEX_TEST_OWNER_TOKEN", "PLEX_TEST_OWNER_EMAIL"),
    ("member", "test member", "PLEX_TEST_MEMBER_TOKEN", "PLEX_TEST_MEMBER_EMAIL"),
)
# The test libraries every stack's test Plex has: name, Plex's kind, agent, scanner, folder (test-backends-init.sh
# makes the folders and puts a small test file in each).
LIBRARIES = (
    ("Movies", "movie", "tv.plex.agents.movie", "Plex Movie", "/data/movies"),
    ("TV Shows", "show", "tv.plex.agents.series", "Plex TV Series", "/data/tv"),
    ("Anime", "show", "tv.plex.agents.series", "Plex TV Series", "/data/anime"),
    ("Music", "artist", "tv.plex.agents.music", "Plex Music", "/data/music"),
)


def read_secrets():
    values = {}
    if os.path.exists(SECRETS):
        with open(SECRETS, encoding="utf-8") as f:
            for line in f:
                name, sep, value = line.rstrip("\r\n").partition("=")
                if sep and name.strip().isupper() and not name.lstrip().startswith("#"):
                    values[name.strip()] = value
    return values


def write_secret(name, value):
    """Sets one value in secrets.env, in place, keeping every other line as it is."""
    with open(SECRETS, encoding="utf-8") as f:
        lines = f.read().splitlines()
    for i, line in enumerate(lines):
        if line.startswith(name + "="):
            lines[i] = "%s=%s" % (name, value)
            break
    else:
        lines.append("%s=%s" % (name, value))
    with open(SECRETS, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")


def client_id():
    known = read_secrets().get("PLEX_TEST_CLIENT_ID")
    if known:
        return known
    made = "requestarr-checks-" + uuid.uuid4().hex
    write_secret("PLEX_TEST_CLIENT_ID", made)
    return made


def call(url, method="GET", token=None, data=None):
    """plex.tv or the test Plex, answering JSON; (status, body or None). Status 0: it couldn't be reached, which a
    waiting sign-in rides out."""
    headers = {
        "Accept": "application/json",
        "X-Plex-Product": PRODUCT,
        "X-Plex-Client-Identifier": client_id(),
        "X-Plex-Device-Name": PRODUCT,
    }
    if token:
        headers["X-Plex-Token"] = token
    body = None
    if data is not None:
        body = urllib.parse.urlencode(data).encode()
        headers["Content-Type"] = "application/x-www-form-urlencoded"
    request = urllib.request.Request(url, data=body, method=method, headers=headers)
    try:
        with urllib.request.urlopen(request, timeout=30) as answer:
            text = answer.read().decode()
            return answer.status, json.loads(text) if text.lstrip().startswith(("{", "[")) else None
    except urllib.error.HTTPError as e:
        return e.code, None
    except OSError:
        return 0, None


def account(token):
    """The Plex account a token signs in as, or None when it no longer works."""
    if not token:
        return None
    status, user = call(PLEX_TV + "/api/v2/user", token=token)
    return user if status == 200 else None


def sign_in(label, token_key, email_key, expected):
    secrets = read_secrets()
    if account(secrets.get(token_key)):
        print("The %s is already signed in." % label, flush=True)
        return True

    minutes = int(option("--wait-minutes") or SIGN_IN_MINUTES)
    deadline = time.time() + minutes * 60
    print("", flush=True)
    print("Sign in the %s (waiting up to %d minutes; a new code comes when one expires):" % (label, minutes), flush=True)
    while time.time() < deadline:
        outcome = wait_for_pin(label, token_key, email_key, expected or secrets.get(email_key), secrets, deadline)
        if outcome is not None:
            return outcome
    print("Nobody entered a code for the %s in time. Run this again for a new one." % label, flush=True)
    return False


def wait_for_pin(label, token_key, email_key, want, secrets, deadline):
    """One code: True or False once it's used, None when it expired unused."""
    status, pin = call(PLEX_TV + "/api/v2/pins", method="POST")
    if status not in (200, 201) or not pin:
        print("plex.tv didn't start a sign-in (HTTP %s)." % status, flush=True)
        return False
    print("  1. Open %s, signed in to Plex as the %s (a private window helps)." % (LINK, label), flush=True)
    print("  2. Enter the code %s" % pin["code"], flush=True)

    expires = time.time() + int(pin.get("expiresIn") or 900) - POLL_SECONDS
    while time.time() < min(expires, deadline):
        time.sleep(POLL_SECONDS)
        status, answer = call("%s/api/v2/pins/%s" % (PLEX_TV, pin["id"]))
        if status == 404:
            break
        token = (answer or {}).get("authToken")
        if token:
            return store(label, token_key, email_key, want, secrets, token)
    print("That code expired.", flush=True)
    return None


def store(label, token_key, email_key, want, secrets, token):
    user = account(token)
    email = (user or {}).get("email", "")
    if not user or (want and email.lower() != want.lower()):
        print("That sign-in was another Plex account, not the %s: nothing stored. Sign in as the %s and run this again." % (label, label), flush=True)
        return False
    write_secret(token_key, token)
    if not secrets.get(email_key):
        write_secret(email_key, email)
    print("Signed in the %s; its token is in docker/secrets.env." % label, flush=True)
    return True


def plex(path, method="GET", token=None):
    return call(os.environ["PLEX_TEST_URL"].rstrip("/") + path, method=method, token=token)


def claim():
    secrets = read_secrets()
    token = secrets.get("PLEX_TEST_OWNER_TOKEN")
    name = os.environ.get("PLEX_TEST_SERVER_NAME", "Requestarr test Plex")
    owner = account(token)
    if not owner:
        print("Test Plex: not claimed (the test server owner isn't signed in: plex-sign-in).", flush=True)
        return True

    if not plex_answers():
        print("Test Plex: didn't answer, so it isn't claimed yet.", flush=True)
        return False

    status, linked = plex("/myplex/account", token=token)
    # The test Plex names the account it's claimed by by its username or its email, depending on its version.
    signed_in = ((linked or {}).get("MyPlex", {}).get("username") or "").lower() if status == 200 else ""
    if signed_in not in {(owner.get(key) or "").lower() for key in ("username", "email")} - {""}:
        status, claim_token = call(PLEX_TV + "/api/claim/token.json", token=token)
        code = (claim_token or {}).get("token")
        if not code:
            print("Test Plex: plex.tv gave no claim code (HTTP %s)." % status, flush=True)
            return False
        status, _ = plex("/myplex/claim?token=" + urllib.parse.quote(code), method="POST")
        if status != 200:
            print("Test Plex: claiming it failed (HTTP %s)." % status, flush=True)
            return False
        print("Test Plex: claimed for the test server owner.", flush=True)

    status, _ = plex("/:/prefs?" + urllib.parse.urlencode({"FriendlyName": name}), method="PUT", token=token)
    if status != 200:
        print("Test Plex: naming it failed (HTTP %s)." % status, flush=True)
        return False
    add_libraries(token)
    print("Test Plex: %s, claimed by the test server owner." % name, flush=True)
    return True


def plex_answers():
    """Whether the test Plex answers, given up to a minute after a start."""
    for _ in range(START_TRIES):
        if plex("/identity")[0] == 200:
            return True
        time.sleep(START_WAIT_SECONDS)
    return False


def add_libraries(token):
    status, sections = plex("/library/sections", token=token)
    present = {d["title"] for d in (sections or {}).get("MediaContainer", {}).get("Directory", [])}
    for name, kind, agent, scanner, folder in LIBRARIES:
        if name not in present:
            query = urllib.parse.urlencode({"name": name, "type": kind, "agent": agent, "scanner": scanner, "language": "en-US", "location": folder})
            plex("/library/sections?" + query, method="POST", token=token)
            print("Test Plex: library %s created." % name, flush=True)


def status():
    secrets = read_secrets()
    for _, label, token_key, _ in ACCOUNTS:
        print("The %s: %s" % (label, "signed in" if account(secrets.get(token_key)) else "not signed in"), flush=True)


def option(name):
    """The value after a command-line option, or None when it isn't given."""
    args = sys.argv[2:]
    if name not in args:
        return None
    at = args.index(name) + 1
    return args[at] if at < len(args) else None


def main():
    command = sys.argv[1] if len(sys.argv) > 1 else ""
    if command == "sign-in":
        expected = {"owner": option("--owner-email"), "member": option("--member-email")}
        ok = all(sign_in(label, token_key, email_key, expected[role]) for role, label, token_key, email_key in ACCOUNTS)
        return 0 if ok else 1
    if command == "claim":
        return 0 if claim() else 1
    if command == "status":
        status()
        return 0
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main())
