#!/usr/bin/env bash
# Local test stacks for Requestarr: QA (the owner's manual QA, the default) and dev (automated
# testing), side by side. Add --stack dev to act on the dev stack; QA is used otherwise.
#
#   docker/dev.sh up [--ref <git ref>]            build Requestarr from the stack's branch (qa or dev; --ref for another
#                                                 commit), start everything, wait for health checks, run check
#   docker/dev.sh check                           health and status checks: Requestarr, its Discord bot, test backends
#   docker/dev.sh stacks                          both stacks side by side: branch and commit, version, ports, bot
#   docker/dev.sh down                            stop the stack (data kept)
#   docker/dev.sh reset-qa [--stopped]            clean slate for QA: remove Requestarr's channels and user roles from the
#                                                 QA server, wipe its database and test backends, then start it again from
#                                                 qa (fast votes off). --stopped leaves it stopped. reset-uat still works
#   docker/dev.sh reset-dev [--stopped]           the same for the dev stack and the dev server (for live tests: --stopped)
#   docker/dev.sh reset-test-backends             wipe the stack's Sonarr/Radarr/Lidarr test instances back to empty
#   docker/dev.sh init                            create docker/secrets.env from the template (run by `up`)
#   docker/dev.sh logs [service]                  follow logs
#   docker/dev.sh stop-backend sonarr|radarr|lidarr   stop only that test instance (Requestarr alerts after 3 minutes)
#   docker/dev.sh start-backend sonarr|radarr|lidarr  start it again (Requestarr says it's back)
#   docker/dev.sh fake-download movie "<title>"   make a title in the test Radarr look downloaded, like a real import
#   docker/dev.sh fake-download tv "<title>" <n>  the same for season n in the test Sonarr
#   docker/dev.sh fake-download music "<artist>" "<album>"  the same for an album in the test Lidarr (a quality after the title or album imports one of that quality over what is there)
#   docker/dev.sh fake-download blackhole on|off  folders in the test Sonarr for a Torrent Blackhole download client
#   docker/dev.sh fast-votes on|off|status        test timings for removal votes (vote 5 min, answer 5, reminder at 3)
#   docker/dev.sh qa-gate [--json]                 is the QA checklist complete (or without owner items), with no bug report from QA open? (exit 0: clear)
#   docker/dev.sh plex-sign-in [--owner-email <a> --member-email <a>]   sign in the two throwaway Plex test accounts
#                                                 (Plex's link and code, once each), then claim the stack's test Plex
#   docker/dev.sh plex-status                      which Plex test accounts are signed in (no values printed)
#   docker/dev.sh real-apps prowlarr              dev only: link your own Prowlarr for the real download test (asks for its
#                                                 address and API key, once; it's only read and searched)
#   docker/dev.sh real-apps sabnzbd               start the test SABnzbd, to add your servers in its page (kept after resets)
#   docker/dev.sh real-apps start|stop            the real test: link the test Sonarr and Radarr to both, or undo it and stop SABnzbd
#   docker/dev.sh real-apps status|unlink|forget-prowlarr   what's linked; only undo the links; forget the address and key
#   docker/dev.sh beta-server set-up              beta promotions update the beta server: asks for Portainer's address and the
#                                                 access token of a user that may only manage requestarr-beta, once
#   docker/dev.sh beta-server status|forget       which build the beta server runs; forget the address and token
#
# On Windows, docker/dev.ps1 does the same from PowerShell. Secret values are read from docker/secrets.env
# and never printed.
set -euo pipefail

# On Git Bash, pwd -W gives a Windows path that docker understands.
DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && (pwd -W 2>/dev/null || pwd))"
REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
SECRETS="$DIR/secrets.env"
TEMPLATE="$DIR/secrets.env.example"

# Git Bash on Windows rewrites container paths unless told not to.
export MSYS_NO_PATHCONV=1
# No "What's next" lines from Docker after a command that says what's wrong itself.
export DOCKER_CLI_HINTS=false

die() {
    echo "dev.sh: $*" >&2
    exit 1
}

# --stack and --ref can go anywhere; everything else is the command and its arguments.
STACK="${REQUESTARR_STACK:-qa}"
STACK_GIVEN=""
REF=""
ARGS=()
while [ $# -gt 0 ]; do
    case "$1" in
        --stack|-stack|-Stack) STACK="${2:-}"; STACK_GIVEN=1; shift 2 || die "--stack needs qa or dev" ;;
        --stack=*) STACK="${1#--stack=}"; STACK_GIVEN=1; shift ;;
        --ref|-ref|-Ref) REF="${2:-}"; shift 2 || die "--ref needs a branch or commit" ;;
        *) ARGS+=("$1"); shift ;;
    esac
done
set -- ${ARGS[@]+"${ARGS[@]}"}

random_hex() {
    od -An -tx1 -N16 /dev/urandom | tr -d ' \n'
}

# A generated key the template has and an older secrets.env doesn't (a test app added later) is added with a new value.
# Nothing already in the file changes, and no value is printed. Fails (status 1) when there was none to add.
add_missing_keys() {
    local missing=() line key
    while IFS= read -r line || [ -n "$line" ]; do
        if [[ "$line" =~ ^([A-Z0-9_]+)=GENERATE$ ]]; then
            key="${BASH_REMATCH[1]}"
            grep -q "^$key=" "$SECRETS" || missing+=("$key")
        fi
    done < "$TEMPLATE"

    if [ ${#missing[@]} -eq 0 ]; then
        return 1
    fi

    if [ -n "$(tail -c1 "$SECRETS")" ]; then echo >> "$SECRETS"; fi
    for key in "${missing[@]}"; do echo "$key=$(random_hex)" >> "$SECRETS"; done
    echo "Added to docker/secrets.env: ${missing[*]}"
}

init() {
    if [ -f "$SECRETS" ]; then
        add_missing_keys || echo "secrets.env already exists, leaving it as is"
        return
    fi

    while IFS= read -r line || [ -n "$line" ]; do
        if [[ "$line" == *=GENERATE ]]; then
            echo "${line%GENERATE}$(random_hex)"
        else
            echo "$line"
        fi
    done < "$TEMPLATE" > "$SECRETS"

    echo "Created docker/secrets.env with generated local test keys (gitignored)"
}

# Reads secrets.env and sets what the chosen stack uses: its Compose project, ports, and its own Discord bot.
prepare() {
    [ -f "$SECRETS" ] || die "docker/secrets.env is missing: run docker/dev.sh init (or up) first."
    # A secrets.env from before a new test app gets that app's key first, so every command can start the stack.
    add_missing_keys || true
    # Set in the environment, it wins over secrets.env (as in dev.ps1).
    local auth_required="${DEV_AUTH_REQUIRED:-}"
    set -a
    # shellcheck disable=SC1090
    . "$SECRETS"
    set +a

    case "$STACK" in
        qa)
            STACK_NAME="QA"
            STACK_REQUESTARR_PORT="${REQUESTARR_PORT:-29797}"
            STACK_SONARR_TEST_PORT="${SONARR_TEST_PORT:-28989}"
            STACK_RADARR_TEST_PORT="${RADARR_TEST_PORT:-27878}"
            STACK_LIDARR_TEST_PORT="${LIDARR_TEST_PORT:-28686}"
            STACK_DISCORD_BOT_TOKEN="${DISCORD_BOT_TOKEN:-}"
            STACK_DISCORD_APPLICATION_ID="${DISCORD_APPLICATION_ID:-}"
            STACK_DISCORD_GUILD_ID="${DISCORD_TEST_GUILD_ID:-}"
            STACK_DISCORD_ADMIN_ROLE_ID="${DISCORD_ADMIN_ROLE_ID:-}"
            STACK_GITHUB_ISSUES_TOKEN="${GITHUB_ISSUES_TOKEN:-}"
            STACK_AUTH_REQUIRED="enabled"
            # The test Plex (compose.yaml's plex profile), claimed by the test server owner; Requestarr uses real plex.tv.
            COMPOSE_PROFILES="plex"
            STACK_PLEX_TEST_PORT="${PLEX_TEST_PORT:-23400}"
            STACK_PLEX_NAME="Requestarr QA test Plex"
            ;;
        dev)
            STACK_NAME="Dev"
            STACK_REQUESTARR_PORT="${DEV_REQUESTARR_PORT:-39797}"
            STACK_SONARR_TEST_PORT="${DEV_SONARR_TEST_PORT:-38989}"
            STACK_RADARR_TEST_PORT="${DEV_RADARR_TEST_PORT:-37878}"
            STACK_LIDARR_TEST_PORT="${DEV_LIDARR_TEST_PORT:-38686}"
            STACK_DISCORD_BOT_TOKEN="${DEV_DISCORD_BOT_TOKEN:-}"
            STACK_DISCORD_APPLICATION_ID="${DEV_DISCORD_APPLICATION_ID:-}"
            STACK_DISCORD_GUILD_ID="${DEV_DISCORD_GUILD_ID:-}"
            STACK_DISCORD_ADMIN_ROLE_ID="${DEV_DISCORD_ADMIN_ROLE_ID:-}"
            STACK_GITHUB_ISSUES_TOKEN="${DEV_GITHUB_ISSUES_TOKEN:-}"
            # DEV_AUTH_REQUIRED=enabled tries signing in and out on dev.
            STACK_AUTH_REQUIRED="${auth_required:-${DEV_AUTH_REQUIRED:-disabledForLocalAddresses}}"
            # The test Plex, and (dev only) the plex.tv stand-in Requestarr signs in to (compose.yaml's plex profiles).
            COMPOSE_PROFILES="plex,plex-stand-in"
            STACK_PLEX_NAME="Requestarr Dev test Plex"
            STACK_PLEX_TEST_PORT="${DEV_PLEX_TEST_PORT:-33400}"
            STACK_PLEX_TV_TEST_PORT="${DEV_PLEX_TV_TEST_PORT:-33401}"
            STACK_PLEX_TV_URL="http://plex-tv-test:8080"
            STACK_PLEX_SIGN_IN_URL="http://localhost:$STACK_PLEX_TV_TEST_PORT"
            # The real download test's SABnzbd (compose.yaml's real-apps profile), off unless asked for.
            STACK_SABNZBD_TEST_PORT="${DEV_SABNZBD_TEST_PORT:-38080}"
            ;;
        *) die "--stack is qa or dev (got '$STACK')" ;;
    esac

    PROJECT="requestarr-$STACK"
    REQUESTARR_STACK="$STACK"
    # Set when the stack is built (build_image), the only time Requestarr's container is recreated.
    REQUESTARR_STAGED_VERSIONS=""
    export REQUESTARR_STACK STACK_REQUESTARR_PORT STACK_SONARR_TEST_PORT STACK_RADARR_TEST_PORT STACK_LIDARR_TEST_PORT \
        STACK_DISCORD_BOT_TOKEN STACK_DISCORD_APPLICATION_ID STACK_DISCORD_GUILD_ID STACK_DISCORD_ADMIN_ROLE_ID \
        STACK_GITHUB_ISSUES_TOKEN STACK_AUTH_REQUIRED REQUESTARR_STAGED_VERSIONS COMPOSE_PROFILES STACK_PLEX_TEST_PORT
    if [ "$STACK" = dev ]; then
        export STACK_PLEX_TV_TEST_PORT STACK_PLEX_TV_URL STACK_PLEX_SIGN_IN_URL STACK_SABNZBD_TEST_PORT
    fi
}

# QA only: the versions staging has (what was last published for it, staged-versions.py), which QA's what's-new
# posts leave out (docs/development.md#version-posts). Empty for dev, or before anything is published for staging.
staged_versions() {
    [ "$STACK" = qa ] || return 0
    python -I "$DIR/staged-versions.py" || true
}

# The stack's test Plex claimed by the throwaway test server owner, under the stack's name, with its test libraries
# (plex-test-accounts.py). Does nothing until that account is signed in (plex-sign-in); never stops the stack starting.
claim_plex() {
    PLEX_TEST_URL="http://localhost:$STACK_PLEX_TEST_PORT" PLEX_TEST_SERVER_NAME="$STACK_PLEX_NAME" SECRETS_FILE="$SECRETS" \
        python -I "$DIR/plex-test-accounts.py" claim || true
}

# The test member (DISCORD_TEST_MEMBERS' first) set up through Requestarr's own paths (test-member.py): onboarded, their
# Plex account the test member Plex account, shared; on dev, Pokemon (1997) requested as theirs. Says what it skipped
# and why; never stops the stack starting. status: one line for the stack check.
test_member() {
    SECRETS_FILE="$SECRETS" STACK_NAME="$STACK" PLEX_TEST_SERVER_NAME="$STACK_PLEX_NAME" \
        REQUESTARR_URL="http://localhost:$STACK_REQUESTARR_PORT" PLEX_TEST_PORT="$STACK_PLEX_TEST_PORT" \
        PLEX_TV_STAND_IN_URL="${STACK_PLEX_SIGN_IN_URL:-}" SONARR_TEST_URL="http://localhost:$STACK_SONARR_TEST_PORT" \
        python -I "$DIR/test-member.py" "$1" || true
}

compose() {
    docker compose -p "$PROJECT" -f "$DIR/compose.yaml" --env-file "$SECRETS" "$@"
}

# Builds requestarr:<stack> from the stack's branch as it is on GitHub (origin/qa or origin/dev), or from --ref:
# committed files only, so what runs is exactly that commit. The image is labelled with the commit and version.
build_image() {
    local ref="$REF" sha number version
    if [ -z "$ref" ]; then
        git -C "$REPO" fetch -q origin "$STACK" 2>/dev/null || echo "Couldn't fetch origin/$STACK; using the copy already here."
        ref="origin/$STACK"
    fi
    if [ "$STACK" = qa ]; then
        REQUESTARR_STAGED_VERSIONS=$(staged_versions)
        echo "Versions staging has (QA's what's new leaves them out): ${REQUESTARR_STAGED_VERSIONS:-none}"
    fi
    sha=$(git -C "$REPO" rev-parse --verify -q "$ref^{commit}") || die "no branch or commit '$ref' (git fetch first?)"
    # A numbered goal's build shows its number; one between goals the next and its commit (docs/development.md#versions).
    version=$( (cd "$REPO" && python -I .github/build_numbers.py label "$STACK" "$sha") 2>/dev/null) || version="0.0.0-$STACK.${sha:0:7}"
    number=${version%%-*}
    echo "Building requestarr:$STACK from $ref @ ${sha:0:7} (version $version)"
    if [ "$STACK" = qa ]; then
        # None in commits from before it.
        REQUESTARR_NEW_VERSION_STAND_IN=$(git -C "$REPO" show "$sha:docker/new-version.md" 2>/dev/null) || true
        export REQUESTARR_NEW_VERSION_STAND_IN
    fi
    # The stack's own provisioning file, as that commit has it (compose.yaml mounts it).
    mkdir -p "$DIR/.stacks"
    STACK_PROVISIONING_FILE="$DIR/.stacks/$STACK-provisioning.yml"
    git -C "$REPO" show "$sha:docker/provisioning.yml" > "$STACK_PROVISIONING_FILE" || die "couldn't read docker/provisioning.yml at $ref"
    export STACK_PROVISIONING_FILE
    git -C "$REPO" archive --format=tar "$sha" | docker build --quiet -t "requestarr:$STACK" -f docker/Dockerfile \
        --build-arg "BUILD_NUMBER=$number" --build-arg "RELEASE_VERSION=$version" \
        --label "org.opencontainers.image.revision=$sha" --label "org.opencontainers.image.ref.name=$ref" \
        --label "org.opencontainers.image.version=$version" - >/dev/null || die "the image build failed"
}

status_line() {
    # name, url, header value (API key); prints HTTP code and selected JSON fields
    local name="$1" url="$2" key="$3" fields="$4"
    local body code
    body=$(curl -s -w '\n%{http_code}' -H "X-Api-Key: $key" "$url") || true
    code="${body##*$'\n'}"
    body="${body%$'\n'*}"
    printf '%-26s HTTP %s  %s\n' "$name" "$code" "$(echo "$body" | python -I -c "
import json, sys
try:
    data = json.load(sys.stdin)
except Exception:
    print('(no JSON)'); sys.exit()
items = data if isinstance(data, list) else [data]
print('; '.join(', '.join(f'{f}={i.get(f)}' for f in sys.argv[1].split(',')) for i in items))
" "$fields")"
    [ "$code" = "200" ]
}

requestarr_name() {
    docker ps --filter "label=com.docker.compose.project=$PROJECT" --filter "label=com.docker.compose.service=requestarr" --format '{{.Names}}'
}

image_line() {
    local name
    name=$(requestarr_name)
    if [ -z "$name" ]; then echo "not running"; return; fi
    docker inspect --format '{{index .Config.Labels "org.opencontainers.image.ref.name"}} @ {{index .Config.Labels "org.opencontainers.image.revision"}} (version {{index .Config.Labels "org.opencontainers.image.version"}})' "$name" \
        | sed -E 's/@ ([0-9a-f]{7})[0-9a-f]+/@ \1/'
}

# Lines the published image once logged on every start, which its stack never may: Requestarr turning its update setting
# back to its own updater, and the bot's startup holding up Discord's connection (docker/image-as-installed.sh reads a
# fresh install's log; only a stack has a bot).
FORBIDDEN_LOG_LINES=("not supported in the current configuration" "A Ready handler is blocking the gateway task")

log_line() {
    local name log found=()
    name=$(requestarr_name)
    log=$([ -n "$name" ] && docker logs "$name" 2>&1 || true)
    for line in "${FORBIDDEN_LOG_LINES[@]}"; do
        if grep -qF "$line" <<<"$log"; then found+=("$line"); fi
    done
    if [ ${#found[@]} -eq 0 ]; then printf '%-26s %s\n' "log" "none of the forbidden lines"; return 0; fi
    printf '%-26s says: %s\n' "log" "$(IFS=';'; echo "${found[*]}")"
    return 1
}

check() {
    local rq="http://localhost:$STACK_REQUESTARR_PORT"
    local sonarr="http://localhost:$STACK_SONARR_TEST_PORT"
    local radarr="http://localhost:$STACK_RADARR_TEST_PORT"
    local lidarr="http://localhost:$STACK_LIDARR_TEST_PORT"
    local ok=0

    echo "== $STACK_NAME stack (Compose project $PROJECT)"
    printf '%-26s %s\n' "built from" "$(image_line)"
    echo
    echo "== Containers"
    compose ps --format 'table {{.Service}}\t{{.Status}}'
    echo
    echo "== Requestarr ($rq)"
    printf '%-26s %s\n' "ping" "$(curl -s "$rq/ping" | tr -d ' \n')"
    status_line "system/status" "$rq/api/v1/system/status" "$REQUESTARR_API_KEY" "appName,instanceName,version,authentication" || ok=1
    status_line "config/host (provisioned)" "$rq/api/v1/config/host" "$REQUESTARR_API_KEY" "instanceName,authenticationMethod,authenticationRequired,username,logLevel,analyticsEnabled" || ok=1
    status_line "health" "$rq/api/v1/health" "$REQUESTARR_API_KEY" "source,type,message" || ok=1
    printf '%-26s %s\n' "fast votes" "$(fast_votes_state)"
    echo
    echo "== Discord ($STACK_NAME bot and server)"
    python -I "$DIR/discord-status.py" "$PROJECT" || ok=1
    test_member status
    log_line || ok=1
    echo
    echo "== Test backends"
    status_line "sonarr-test system/status" "$sonarr/api/v3/system/status" "$SONARR_TEST_API_KEY" "appName,version,authentication" || ok=1
    status_line "sonarr-test rootfolder" "$sonarr/api/v3/rootfolder" "$SONARR_TEST_API_KEY" "path,accessible" || ok=1
    status_line "radarr-test system/status" "$radarr/api/v3/system/status" "$RADARR_TEST_API_KEY" "appName,version,authentication" || ok=1
    status_line "radarr-test rootfolder" "$radarr/api/v3/rootfolder" "$RADARR_TEST_API_KEY" "path,accessible" || ok=1
    status_line "lidarr-test system/status" "$lidarr/api/v1/system/status" "$LIDARR_TEST_API_KEY" "appName,version,authentication" || ok=1
    status_line "lidarr-test rootfolder" "$lidarr/api/v1/rootfolder" "$LIDARR_TEST_API_KEY" "path,accessible" || ok=1
    echo
    if [ "$ok" = 0 ]; then echo "CHECK PASSED ($STACK_NAME stack)"; else echo "CHECK FAILED ($STACK_NAME stack)"; fi
    return "$ok"
}

stacks() {
    local s
    printf '%-6s %-44s %-28s %s\n' "STACK" "BUILT FROM" "REQUESTARR" "DISCORD BOT"
    for s in qa dev; do
        STACK="$s"
        prepare
        local name bot
        name=$(requestarr_name)
        bot="-"
        if [ -n "$name" ]; then
            bot=$(docker logs "$name" 2>&1 | grep -o "Discord bot ready in server '[^']*'" | tail -1 | sed "s/Discord bot ready in server/online in/")
            bot="${bot:-not connected}"
        fi
        printf '%-6s %-44s %-28s %s\n' "$s" "$(image_line)" "http://localhost:$STACK_REQUESTARR_PORT" "$bot"
    done
}

# One real-apps.py command, inside the stack's network. What it's told is on standard input, never an argument.
real_apps_run() {
    compose --progress quiet run --rm -T --no-deps real-apps "$1"
}

sabnzbd_on() {
    [ -n "$(docker ps -q --filter "label=com.docker.compose.project=$PROJECT" --filter "label=com.docker.compose.service=sabnzbd-test")" ]
}

start_sabnzbd() {
    real_apps_run prepare < /dev/null
    compose up -d --wait sabnzbd-test
    echo "The test SABnzbd is on: http://localhost:$STACK_SABNZBD_TEST_PORT/config/server/. What you enter there stays after resets and restarts."
}

# The owner's Prowlarr address and key, typed once. The key is never shown, nor put on a command line.
save_prowlarr() {
    local address key
    read -r -p "Prowlarr address (the one you open it at): " address
    read -rs -p "Prowlarr API key (Settings, General; it stays hidden): " key
    echo
    printf '%s\n' "$address" "$key" | real_apps_run save-prowlarr
}

real_apps() {
    case "$1" in
        prowlarr) save_prowlarr ;;
        sabnzbd) start_sabnzbd ;;
        start) start_sabnzbd; real_apps_run link < /dev/null ;;
        stop)
            # SABnzbd first: it goes off even when a test app doesn't answer.
            compose --profile real-apps stop sabnzbd-test
            echo "The test SABnzbd is off. Its settings are kept."
            real_apps_run unlink < /dev/null
            ;;
        status)
            real_apps_run status < /dev/null
            if sabnzbd_on; then echo "Test SABnzbd: on"; else echo "Test SABnzbd: off"; fi
            ;;
        unlink|forget-prowlarr) real_apps_run "$1" < /dev/null ;;
        *) die "real-apps prowlarr, sabnzbd, start, stop, status, unlink or forget-prowlarr" ;;
    esac
}

# Portainer's address and access token, typed once. The token is never shown, nor put on a command line.
set_up_beta_server() {
    local address token
    read -r -p "Portainer address (the one you open it at): " address
    read -rs -p "Access token of the user that only manages requestarr-beta (it stays hidden): " token
    echo
    printf '%s\n' "$address" "$token" | python -I "$DIR/beta-server.py" set-up
}

beta_server() {
    case "$1" in
        set-up) set_up_beta_server ;;
        status|forget) python -I "$DIR/beta-server.py" "$1" ;;
        *) die "beta-server set-up, status or forget" ;;
    esac
}

reset_test_backends() {
    # The test SABnzbd downloads to the test media, so it stops too, and starts again if it was on. Its settings and the
    # Prowlarr link are on volumes of their own, which stay.
    local sabnzbd_was_on=""
    if sabnzbd_on; then sabnzbd_was_on=1; fi
    compose --profile real-apps rm -sf sabnzbd-test
    # The test Plex shares the test media, so it stops too while the media is emptied; it keeps its own settings.
    compose rm -sf sonarr-test radarr-test lidarr-test test-backends-init plex-test
    docker volume rm "${PROJECT}_sonarr-test-config" "${PROJECT}_radarr-test-config" "${PROJECT}_lidarr-test-config" "${PROJECT}_test-media" 2>/dev/null || true
    compose up -d --wait sonarr-test radarr-test lidarr-test test-backends-init plex-test
    if [ -n "$sabnzbd_was_on" ]; then start_sabnzbd; fi
    echo "Test backends reset to empty ($STACK_NAME stack)"
}

reset_stack() {
    compose rm -sf requestarr
    if [ -n "$STACK_DISCORD_BOT_TOKEN" ] && [ -n "$STACK_DISCORD_GUILD_ID" ]; then
        python -I "$DIR/reset-discord.py"
    fi
    docker volume rm "${PROJECT}_requestarr-config" 2>/dev/null || true
    reset_test_backends

    if [ "${1:-}" = "--stopped" ]; then
        echo "$STACK_NAME reset: everything is clean and Requestarr is stopped. Run docker/dev.sh --stack $STACK up when done."
        return
    fi

    build_image
    compose up -d --wait
    claim_plex
    test_member set-up
    check
    echo "$STACK_NAME reset: clean and ready (fast votes off). The bot recreates #requestarr-admin and its panel on start."
}

backend_service() {
    case "${1:-}" in
        sonarr) echo sonarr-test ;;
        radarr) echo radarr-test ;;
        lidarr) echo lidarr-test ;;
        *) die "say which test instance: sonarr, radarr or lidarr" ;;
    esac
}

# The stack's Requestarr container, and only if it is marked as a local test stack.
requestarr_container() {
    local name
    name=$(requestarr_name)
    [ -n "$name" ] || die "the $STACK_NAME stack's Requestarr isn't running (docker/dev.sh --stack $STACK up)"
    docker inspect --format '{{range .Config.Env}}{{println .}}{{end}}' "$name" | grep -qx 'REQUESTARR_DEV_STACK=true' \
        || die "$name isn't marked as a local test stack; fast votes stay off"
    echo "$name"
}

fast_votes_state() {
    local name
    name=$(requestarr_name)
    if [ -z "$name" ]; then echo "unknown (Requestarr not running)"; return; fi
    if docker exec "$name" test -e /config/dev-fast-votes 2>/dev/null; then echo "ON (test timings, minutes)"; else echo "off"; fi
}

fast_votes() {
    local name
    case "${1:-}" in
        on)
            name=$(requestarr_container)
            docker exec "$name" sh -c 'touch /config/dev-fast-votes'
            echo "Fast votes ON ($STACK_NAME stack): new removal votes close after 5 minutes; requesters have 5 minutes to answer, reminded at minute 3."
            echo "Requestarr picks it up within a minute and posts a \"Dev: fast votes\" notice in #requestarr-admin. Removals already open keep their times."
            echo "It stays on until fast-votes off, or a reset (which always starts with the real settings)."
            ;;
        off)
            name=$(requestarr_container)
            docker exec "$name" sh -c 'rm -f /config/dev-fast-votes'
            echo "Fast votes off: removal timings are back to the real settings. Requestarr posts a \"Dev: fast votes\" notice in #requestarr-admin within a minute."
            ;;
        status) echo "Fast votes ($STACK_NAME stack): $(fast_votes_state)" ;;
        *) die "fast-votes on, off or status" ;;
    esac
}

# reset-qa and reset-dev name their stack; refuse a --stack that says otherwise.
only_stack() {
    if [ -n "$STACK_GIVEN" ] && [ "$STACK" != "$1" ]; then die "$2 acts on the $1 stack (drop --stack $STACK)"; fi
    STACK="$1"
}

case "${1:-}" in
    init) init ;;
    up)
        init
        prepare
        build_image
        compose up -d --wait
        claim_plex
        test_member set-up
        check
        ;;
    check) prepare; check ;;
    stacks) stacks ;;
    down) prepare; compose --profile '*' down ;;
    reset-test-backends) prepare; reset_test_backends ;;
    reset-qa|reset-uat) only_stack qa "$1"; prepare; reset_stack "${2:-}" ;;
    reset-dev) only_stack dev "$1"; prepare; reset_stack "${2:-}" ;;
    logs) shift; prepare; compose logs -f "$@" ;;
    stop-backend)
        prepare
        service=$(backend_service "${2:-}")
        compose stop "$service"
        echo "Stopped $service ($STACK_NAME stack). Requestarr checks every minute: after 3 minutes down it posts an alert in #requestarr-admin, new requests of that type say they're paused, and the instance waits in /admin requests. After 30 minutes the alert offers Announce to users."
        ;;
    start-backend)
        prepare
        service=$(backend_service "${2:-}")
        compose start "$service"
        echo "Started $service ($STACK_NAME stack). Within a minute Requestarr posts that it's back (if it had alerted) and requests work again."
        ;;
    fake-download)
        shift
        prepare
        REQUESTARR_COMPOSE_PROJECT="$PROJECT" RADARR_TEST_PORT="$STACK_RADARR_TEST_PORT" SONARR_TEST_PORT="$STACK_SONARR_TEST_PORT" \
            LIDARR_TEST_PORT="$STACK_LIDARR_TEST_PORT" python -I "$DIR/fake-download.py" "$@"
        ;;
    real-apps) only_stack dev "$1"; prepare; real_apps "${2:-}" ;;
    beta-server) beta_server "${2:-}" ;;
    fast-votes) prepare; fast_votes "${2:-}" ;;
    plex-sign-in)
        shift
        prepare
        SECRETS_FILE="$SECRETS" python -I "$DIR/plex-test-accounts.py" sign-in "$@"
        claim_plex
        ;;
    plex-status) SECRETS_FILE="$SECRETS" python -I "$DIR/plex-test-accounts.py" status ;;
    qa-gate)
        shift
        prepare
        QA_GATE_URL="http://localhost:$STACK_REQUESTARR_PORT" python -I "$DIR/qa-gate.py" "$@"
        ;;
    *)
        sed -n '2,36p' "$0"
        exit 1
        ;;
esac
