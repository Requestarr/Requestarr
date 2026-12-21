#!/bin/sh
# Runs inside the test-backends-init container. Idempotent: safe after a restart or reset.
set -eu

# anime: the dev stack's test Plex has an Anime library there.
mkdir -p /data/tv /data/movies /data/music /data/anime /data/photos
chown 1000:1000 /data/tv /data/movies /data/music /data/anime /data/photos

# api: the app's API version (Lidarr's is v1). extra: more of the new root folder's fields, which Lidarr needs (a name
# and the profiles new artists get there).
ensure_root_folder() {
    name="$1"; url="$2"; key="$3"; path="$4"; api="${5:-v3}"; extra="${6:-}"

    for attempt in $(seq 1 30); do
        if existing=$(curl -fsS -H "X-Api-Key: $key" "$url/api/$api/rootfolder"); then
            break
        fi
        echo "$name API not ready (attempt $attempt), retrying"
        sleep 2
    done

    if echo "$existing" | grep -q "\"$path\""; then
        echo "$name root folder $path already present"
    else
        curl -fsS -X POST -H "X-Api-Key: $key" -H "Content-Type: application/json" \
            -d "{\"path\":\"$path\"$extra}" "$url/api/$api/rootfolder" > /dev/null
        echo "$name root folder $path created"
    fi
}

ensure_root_folder Sonarr http://sonarr-test:8989 "$SONARR_TEST_API_KEY" /data/tv
ensure_root_folder Radarr http://radarr-test:7878 "$RADARR_TEST_API_KEY" /data/movies
ensure_root_folder Lidarr http://lidarr-test:8686 "$LIDARR_TEST_API_KEY" /data/music v1 \
    ',"name":"Music","defaultQualityProfileId":1,"defaultMetadataProfileId":1,"defaultMonitorOption":"all","defaultNewItemMonitorOption":"all","defaultTags":[]'

touch /tmp/ready
echo "Test backends ready"
exec tail -f /dev/null
