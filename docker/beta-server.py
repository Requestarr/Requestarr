"""Updates the beta server through Portainer after a beta promotion, with a Portainer user that may only manage its container.

    beta-server.py set-up       Portainer's address and that user's access token, one line each on standard input
                                (dev.ps1 beta-server and dev.sh beta-server ask for them): checked, then kept
    beta-server.py status       whether that's set up, and which build the beta server runs
    beta-server.py forget
    beta-server.py update <build number>
                                only for ./release.sh, once that build is published: recreates requestarr-beta with its
                                image downloaded again, waits until it's healthy and reads its build number back
    beta-server.py configured   says nothing: exit code 0 when it's set up, 1 when it isn't
    beta-server.py --self-test

What was entered is kept in this PC user's own folder, outside the repository and the stacks, so no reset deletes it, and
is never printed: not the address, not the token. Only the container named requestarr-beta is ever acted on, and only when
there is exactly one.
"""
import contextlib
import http.client
import http.server
import io
import json
import os
import ssl
import sys
import tempfile
import threading
import time
import urllib.error
import urllib.parse
import urllib.request

KEPT = os.path.join(os.path.expanduser("~"), ".requestarr", "beta-server.json")
CONTAINER = "requestarr-beta"
VERSION_LABEL = "org.opencontainers.image.version"
ADMINISTRATOR = 1
ANSWER_SECONDS = 60
# Recreating answers once the new image is downloaded and the container made, on a home server's connection.
RECREATE_SECONDS = 1800
# The image allows itself about two minutes to become healthy; a first start on a new build also backs up its data.
HEALTHY_SECONDS = 600
POLL_SECONDS = 5


class Problem(Exception):
    """Something to tell the person running the command, in words that hold nothing they entered."""


class NoRedirects(urllib.request.HTTPRedirectHandler):
    """A redirect would send the token on to another address."""

    def redirect_request(self, *_):
        raise Problem("Portainer sends that address on to another one. Use the one your browser ends up at.")


class Portainer:
    def __init__(self, kept):
        self.address = kept["address"]
        self.token = kept["token"]
        handlers = [NoRedirects()]
        if kept.get("certificate"):
            handlers.append(urllib.request.HTTPSHandler(context=trusting_only(kept["certificate"])))
        self.opener = urllib.request.build_opener(*handlers)

    def ask(self, path, method="GET", body=None, seconds=ANSWER_SECONDS):
        request = urllib.request.Request(self.address + "/api" + path, method=method,
                                         headers={"X-API-Key": self.token, "Content-Type": "application/json"},
                                         data=None if body is None else json.dumps(body).encode())
        try:
            with self.opener.open(request, timeout=seconds) as answer:
                return json.loads(answer.read())
        except urllib.error.HTTPError as error:
            if error.code == 401:
                raise Problem("Portainer didn't take that access token.") from None
            if error.code == 403:
                raise Problem("Portainer says that user may not do this.") from None
            raise Problem("Portainer answered with an error (HTTP %d)." % error.code) from None
        except ValueError:
            raise Problem("Something answers at that address, but it isn't Portainer.") from None
        except (OSError, http.client.HTTPException):
            raise Problem("Portainer doesn't answer at that address.") from None


def trusting_only(certificate):
    """Portainer's own certificate isn't signed by anyone, so the one it showed at set-up is the only one accepted."""
    context = ssl.create_default_context(cadata=certificate)
    context.check_hostname = False
    context.verify_flags |= ssl.VERIFY_X509_PARTIAL_CHAIN
    return context


def web_address(typed):
    """The address without a trailing slash or a page of Portainer's; https when no scheme was typed."""
    address = typed.strip()
    if "://" not in address:
        address = "https://" + address
    try:
        parts = urllib.parse.urlsplit(address)
        usable = parts.scheme in ("http", "https") and parts.hostname and (parts.port or True)
    except ValueError:
        usable = False
    if not usable:
        raise Problem("That isn't a web address. Use the one you open Portainer at, like https://192.168.1.10:9443.")
    return urllib.parse.urlunsplit((parts.scheme, parts.netloc, parts.path.rstrip("/"), "", ""))


def own_certificate(address):
    """The certificate Portainer shows, when it's one this PC can't check (Portainer makes its own); otherwise nothing."""
    parts = urllib.parse.urlsplit(address)
    if parts.scheme != "https":
        return None
    try:
        if can_be_checked(address):
            return None
        return ssl.get_server_certificate((parts.hostname, parts.port or 443), timeout=ANSWER_SECONDS)
    except (OSError, ValueError, http.client.HTTPException):
        raise Problem("Nothing answers at that address. Use the one you open Portainer at, like https://192.168.1.10:9443.") from None


def can_be_checked(address):
    """Whether this PC accepts the certificate shown at the address."""
    try:
        urllib.request.build_opener(NoRedirects()).open(address, timeout=ANSWER_SECONDS).close()
    except urllib.error.HTTPError:
        return True
    except urllib.error.URLError as error:
        if isinstance(error.reason, ssl.SSLCertVerificationError):
            return False
        raise
    return True


def read_kept():
    if not os.path.exists(KEPT):
        return None
    with open(KEPT, encoding="utf-8") as handle:
        return json.load(handle)


def keep(kept):
    """Only this PC's user may read it."""
    os.makedirs(os.path.dirname(KEPT), mode=0o700, exist_ok=True)
    with open(os.open(KEPT, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600), "w", encoding="utf-8") as handle:
        json.dump(kept, handle)


def visible_containers(portainer):
    """Every container the user may see, each as (its environment's id, that environment's Docker path, the container)."""
    found = []
    for environment in portainer.ask("/endpoints?excludeSnapshots=true"):
        path = "/endpoints/%d/docker" % environment["Id"]
        found += [(environment["Id"], path, container) for container in portainer.ask(path + "/containers/json?all=1")]
    return found


def beta_container(portainer):
    """The one container named exactly requestarr-beta, as (environment id, environment path, container id)."""
    matches = [(environment, path, container["Id"]) for environment, path, container in visible_containers(portainer)
               if "/" + CONTAINER in container["Names"]]
    if not matches:
        raise Problem("That Portainer user sees no container named %s." % CONTAINER)
    if len(matches) > 1:
        raise Problem("Portainer has %d containers named %s, so none was touched." % (len(matches), CONTAINER))
    return matches[0]


def running_build(portainer):
    """(the container's health, its build number). The number is the image's own: Portainer copies the old container's
    labels onto the new one."""
    _, path, container_id = beta_container(portainer)
    container = portainer.ask("%s/containers/%s/json" % (path, container_id))
    image = portainer.ask("%s/images/%s/json" % (path, container["Image"]))
    state = container["State"]
    health = state.get("Health", {}).get("Status") if state["Running"] else "stopped"
    return health, (image["Config"].get("Labels") or {}).get(VERSION_LABEL, "unknown")


def set_up():
    # PowerShell puts a byte order mark in front of what it pipes when its console is on UTF-8.
    sys.stdin.reconfigure(encoding="utf-8-sig")
    typed, token = sys.stdin.readline().strip(), sys.stdin.readline().strip()
    if not typed or not token:
        raise Problem("Both the address and the access token are needed. Nothing was saved.")
    address = web_address(typed)
    kept = {"address": address, "token": token, "certificate": own_certificate(address)}
    portainer = Portainer(kept)
    if portainer.ask("/users/me").get("Role") == ADMINISTRATOR:
        raise Problem("That token is an administrator's. Use the one of the user that may only manage %s. Nothing was saved." % CONTAINER)
    _, build = running_build(portainer)
    others = len(visible_containers(portainer)) - 1
    keep(kept)
    print("Portainer is set up. The beta server runs build %s and is updated after each beta promotion." % build)
    if others:
        print("That user can also see %d other container%s. Only %s is ever touched." % (others, "" if others == 1 else "s", CONTAINER))


def forget():
    if os.path.exists(KEPT):
        os.remove(KEPT)
    print("Portainer's address and access token are forgotten. Beta promotions no longer update the beta server.")


def status():
    kept = read_kept()
    if not kept:
        print("Not set up: beta promotions leave the beta server to be updated by hand.")
        return
    health, build = running_build(Portainer(kept))
    print("Set up. The beta server runs build %s (%s)." % (build, health))


def settled(portainer):
    """(health, build) once the new container is healthy, or as it is when its time is up. A long first start shows as
    unhealthy for a while before it's healthy, and a home server busy starting it may miss an answer."""
    deadline = time.monotonic() + HEALTHY_SECONDS
    while True:
        try:
            health, build = running_build(portainer)
            if health == "healthy" or time.monotonic() >= deadline:
                return health, build
        except Problem as problem:
            if time.monotonic() >= deadline:
                raise Problem("The beta server was recreated, but how it is now can't be read. %s" % problem) from None
        time.sleep(POLL_SECONDS)


def update(number):
    kept = read_kept()
    if not kept:
        raise Problem("Portainer isn't set up yet: run beta-server set-up first.")
    portainer = Portainer(kept)
    environment, _, container_id = beta_container(portainer)
    print("Recreating %s with its image downloaded again." % CONTAINER, flush=True)
    portainer.ask("/docker/%d/containers/%s/recreate" % (environment, container_id), "POST", {"PullImage": True}, RECREATE_SECONDS)
    health, build = settled(portainer)
    if health != "healthy":
        raise Problem("The beta server was recreated on build %s but is %s, not healthy." % (build, health))
    if build != number:
        raise Problem("The beta server is healthy but runs build %s, not %s." % (build, number))
    print("The beta server runs build %s and is healthy." % build)


# ---- self-test: a stand-in Portainer in this process ----------------------------------------------------------------

class StandIn(http.server.BaseHTTPRequestHandler):
    """Portainer's answers for the containers in names; what it was asked to recreate is noted in recreated.
    health lists one answer after another, the last one repeated; None is an error instead of an answer."""
    names, role, health, build, recreated = [], 2, ["healthy"], "0.7.0055", []

    def answer(self, body, code=200):
        self.send_response(code)
        self.end_headers()
        self.wfile.write(json.dumps(body).encode())

    def do_GET(self):
        if self.headers["X-API-Key"] != "right":
            self.answer({}, 401)
        elif self.path == "/api/users/me":
            self.answer({"Role": self.role})
        elif self.path.startswith("/api/endpoints?"):
            self.answer([{"Id": 1}])
        elif "/containers/json" in self.path:
            self.answer([{"Id": str(i), "Names": ["/" + name]} for i, name in enumerate(self.names)])
        elif "/images/" in self.path:
            self.answer({"Config": {"Labels": {VERSION_LABEL: self.build}}})
        else:
            health = self.health.pop(0) if len(self.health) > 1 else self.health[0]
            self.answer({"Image": "sha256:new", "State": {"Running": True, "Health": {"Status": health}}}, 200 if health else 500)

    def do_POST(self):
        length = int(self.headers["Content-Length"])
        self.recreated.append((self.path, json.loads(self.rfile.read(length))))
        self.answer({"Id": "new"})

    def log_message(self, *_):
        """Quiet."""


def problem_of(action, *arguments):
    """What a command says when it stops, or nothing when it finished."""
    try:
        with contextlib.redirect_stdout(io.StringIO()):
            action(*arguments)
        return ""
    except Problem as problem:
        return str(problem)


def updated(**answers):
    """An update to 0.7.0055 against a stand-in answering like this: (what it said on stopping, what it recreated)."""
    for name, value in dict({"names": [CONTAINER], "health": ["healthy"], "build": "0.7.0055", "recreated": []}, **answers).items():
        setattr(StandIn, name, value)
    return problem_of(update, "0.7.0055"), StandIn.recreated


def self_test():
    global KEPT, HEALTHY_SECONDS, POLL_SECONDS
    HEALTHY_SECONDS, POLL_SECONDS = 1, 0.05
    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), StandIn)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    with tempfile.TemporaryDirectory() as folder:
        KEPT = os.path.join(folder, "beta-server.json")
        local = {"address": "http://127.0.0.1:%d" % server.server_port, "token": "right", "certificate": None}
        keep(local)
        recreate = [("/api/docker/1/containers/1/recreate", {"PullImage": True})]
        checks = [
            ("the beta container is recreated with its image pulled, and no other", updated(names=["sonarr", CONTAINER]) == ("", recreate)),
            ("a name that only looks alike isn't it", updated(names=[CONTAINER + "-old", "my-" + CONTAINER])
             == ("That Portainer user sees no container named requestarr-beta.", [])),
            ("two of the name: none is touched", updated(names=[CONTAINER, CONTAINER])[1] == []),
            ("unhealthy is a failure", "is unhealthy" in updated(health=["unhealthy"])[0]),
            ("a slow first start is waited for", updated(health=["starting", "unhealthy", None, "healthy"])[0] == ""),
            ("an error to the end says it was recreated", "was recreated, but" in updated(health=[None])[0]),
            ("another build is a failure", "runs build 0.7.0054, not 0.7.0055" in updated(build="0.7.0054")[0]),
            ("a wrong token says so", problem_of(Portainer(dict(local, token="wrong")).ask, "/users/me") == "Portainer didn't take that access token."),
            ("no scheme typed", web_address("192.168.1.10:9443/") == "https://192.168.1.10:9443"),
            ("a page's address is cut to Portainer's", web_address("http://nas:9000/#!/home") == "http://nas:9000"),
            ("a path is kept", web_address("https://nas.test/portainer/") == "https://nas.test/portainer"),
            ("an impossible name says nothing answers", "Nothing answers" in problem_of(own_certificate, "https://nas..lan")),
            ("not an address", "isn't a web address" in problem_of(web_address, "ftp://nas")),
        ]
    server.shutdown()
    failed = [name for name, passed in checks if not passed]
    print("Self-test: %d of %d passed%s" % (len(checks) - len(failed), len(checks), "".join("\n  failed: " + f for f in failed)))
    return 1 if failed else 0


COMMANDS = {"set-up": set_up, "status": status, "forget": forget, "update": update}


def main():
    command, *arguments = sys.argv[1:] or [""]
    if command == "--self-test":
        return self_test()
    if command == "configured":
        return 0 if read_kept() else 1
    expected_arguments = 1 if command == "update" else 0
    if command not in COMMANDS or len(arguments) != expected_arguments:
        print(__doc__)
        return 2
    try:
        COMMANDS[command](*arguments)
        return 0
    except Problem as problem:
        print(problem)
        return 1


if __name__ == "__main__":
    sys.exit(main())
