#!/usr/bin/env bash
# Starts an image the way the setup guide installs the beta (docs/setup-guide.md, B.2): the beta variant of it, port
# 9797, an empty folder at /config, TZ and the bug-report key's variable, nothing else. Then reads what an admin would
# see: the log, the version, and where updates come from. Dev and QA run with their own settings, so a problem only the
# published image's settings cause shows up here first (docs/development.md#published-images).
#
#   docker/image-as-installed.sh IMAGE EXPECTED_VERSION
#
# IMAGE is a built image (requestarr:ci, ghcr.io/requestarr/requestarr:0.7.0046); EXPECTED_VERSION is how it must show
# its version (0.7.0046). A fresh install has no Discord bot, so the bot's own startup is read from the dev stack's log
# instead. Fails (exit 1) naming each problem; removes what it started either way.
set -euo pipefail

image=$1
expected=$2
name="requestarr-image-check-$$"
beta="requestarr-image-check:beta-$$"
here=$(cd "$(dirname "$0")" && pwd)
python=python3
[ "$("$python" -c "print(1)" 2>/dev/null)" = 1 ] || python=python  # a python3 that isn't one (a version shim) falls back

# Lines that must never be in the log of an installed image.
forbidden=(
  "not supported in the current configuration"
  "A Ready handler is blocking the gateway task"
)
tries=60
wait_seconds=2

cleanup() {
  docker rm -f "$name" >/dev/null 2>&1 || true
  docker volume rm "$name-config" >/dev/null 2>&1 || true
  docker rmi "$beta" >/dev/null 2>&1 || true
}
trap cleanup EXIT

docker build -q -t "$beta" --build-arg BASE="$image" -f "$here/beta.Dockerfile" "$here" >/dev/null
docker run -d --name "$name" -p 9797 -v "$name-config:/config" -e TZ=Europe/London -e REQUESTARR_GITHUB_ISSUES_TOKEN= "$beta" >/dev/null
port=$(docker port "$name" 9797/tcp | head -1 | sed 's/.*://')

for i in $(seq 1 "$tries"); do
  if curl -fsS "http://localhost:$port/ping" >/dev/null 2>&1 && docker logs "$name" 2>&1 | grep -q "Application started"; then
    break
  fi
  if [ "$i" = "$tries" ]; then
    docker logs "$name" 2>&1 | tail -40
    echo "FAILED: the image didn't start"
    exit 1
  fi
  sleep "$wait_seconds"
done

key=$(docker exec "$name" sh -c 'sed -n "s:.*<ApiKey>\(.*\)</ApiKey>.*:\1:p" /config/config.xml')
api() { curl -fsS -H "X-Api-Key: $key" "http://localhost:$port/api/v1/$1"; }
field() { "$python" -c 'import json,sys; print(json.load(sys.stdin).get(sys.argv[1]))' "$1"; }

log=$(docker logs "$name" 2>&1)
problems=()
for line in "${forbidden[@]}"; do
  if grep -qF "$line" <<<"$log"; then problems+=("the log says \"$line\""); fi
done

started=$(grep -o "Starting Requestarr - .* - Version [^ ]*" <<<"$log" | sed 's/.* - Version //' | head -1)
status=$(api system/status)
shown=$(field version <<<"$status")
mechanism=$(api config/host | field updateMechanism)
package=$(field packageUpdateMechanism <<<"$status")
message=$(field packageUpdateMechanismMessage <<<"$status")

[ "$started" = "$expected" ] || problems+=("the log's startup line says version $started, not $expected")
[ "$shown" = "$expected" ] || problems+=("System, Status says version $shown, not $expected")
[ "$mechanism" = docker ] || problems+=("updates are set to $mechanism, not the container's (docker)")
[ "$package" = docker ] || problems+=("the image says its updates come from $package, not docker")
grep -q "Container Manager" <<<"$message" || problems+=("the Updates page's message doesn't name Container Manager: $message")

echo "Started as B.2 does: version $started in the log and $shown in System, Status; updates: $mechanism ($message)"
if [ ${#problems[@]} -gt 0 ]; then
  printf 'FAILED: %s\n' "${problems[@]}"
  exit 1
fi
echo "PASSED: none of the forbidden lines in the log; the version reads $expected; updates come from the container."
