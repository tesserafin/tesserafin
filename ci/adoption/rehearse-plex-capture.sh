#!/usr/bin/env bash
# Reads real, disposable Plex Media Servers with the importer.
#
# For each version (default: the oldest supported one and the latest), this pulls the official image, writes
# three small fixture films and an episode, creates the libraries, marks what the owner watched with the
# routes of Plex, writes a second account into the database, then runs PlexRehearsalTests against it.
#
# The servers have no Plex account, so that a wrong token cannot be tried here: such a server takes any.
# Never point this at a household server: it only ever talks to the containers it started.
# Needs docker, ffmpeg, curl, jq and the .NET SDK.
#
# Usage: ci/adoption/rehearse-plex-capture.sh [image tag...]
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
TEST_PROJECT="$REPO_ROOT/tests/Tesserafin.Adoption.Tests/Tesserafin.Adoption.Tests.csproj"
VERSIONS=("$@")
[ "${#VERSIONS[@]}" -gt 0 ] || VERSIONS=(1.40.0.7998-c29d4c0c8 latest)

WORK="$(mktemp -d)"
chmod 700 "$WORK"
CONTAINER=""
cleanup() {
    if [ -n "$CONTAINER" ]; then docker rm -fv "$CONTAINER" >/dev/null 2>&1 || true; fi
    rm -rf "$WORK"
}
trap cleanup EXIT

# Ten minutes each; the film A has a second, longer version.
write() { # path seconds
    mkdir -p "$WORK/media/$(dirname "$1")"
    ffmpeg -loglevel error -y -f lavfi -i "testsrc=duration=$2:size=160x120:rate=1" -pix_fmt yuv420p "$WORK/media/$1"
}
write "films/A (2020)/A (2020) - 1080p.mp4" 600
write "films/A (2020)/A (2020) - long.mp4" 660
write "films/B (2021)/B (2021).mp4" 600
write "series/S/Season 01/S - S01E01.mp4" 600
chmod -R a+rX "$WORK/media"

echo "== building the test project"
dotnet build "$TEST_PROJECT" -v q -nologo -clp:ErrorsOnly

call() { # method path -- uses $PORT
    curl -fsS --max-time 40 -X "$1" "http://127.0.0.1:$PORT$2" \
        -H "Accept: application/json" -H "X-Plex-Client-Identifier: tesserafin-rehearsal"
}
database() { # sql
    docker exec "$CONTAINER" "/usr/lib/plexmediaserver/Plex SQLite" \
        "/config/Library/Application Support/Plex Media Server/Plug-in Support/Databases/com.plexapp.plugins.library.db" "$1"
}

FAILED=()
for VERSION in "${VERSIONS[@]}"; do
    echo "== Plex $VERSION"
    IMAGE="plexinc/pms-docker:$VERSION"
    docker pull -q "$IMAGE" >/dev/null
    echo "   image $(docker image inspect "$IMAGE" --format '{{index .RepoDigests 0}}')"

    CONTAINER="adoption-rehearsal-$(od -An -N6 -tx1 /dev/urandom | tr -d ' \n')"
    docker run -d --name "$CONTAINER" -p 127.0.0.1::32400 -e ALLOWED_NETWORKS=172.16.0.0/12 \
        -v "$WORK/media:/data:ro" "$IMAGE" >/dev/null
    PORT="$(docker port "$CONTAINER" 32400/tcp | head -1 | sed 's/.*://')"

    for _ in $(seq 1 90); do
        call GET /library/sections >/dev/null 2>&1 && break
        sleep 2
    done

    # The agent without a provider: nothing about these files is asked on the internet. An older Plex names
    # it, and its scanners, in another way, and first says for a while that it is still starting.
    add() { # name type folder scanner legacy-scanner
        local query="/library/sections?name=$1&type=$2&location=%2Fdata%2F$3&language=xn"
        for _ in $(seq 1 20); do
            if call POST "$query&agent=tv.plex.agents.none&scanner=$4" >/dev/null 2>&1 ||
                call POST "$query&agent=com.plexapp.agents.none&scanner=$5" >/dev/null 2>&1; then
                return
            fi
            sleep 3
        done
        echo "   the library $1 was refused"
    }
    add Films movie films Plex%20Video%20Files Plex%20Video%20Files%20Scanner
    add Series show series Plex%20TV%20Series Plex%20Series%20Scanner
    for _ in $(seq 1 90); do
        FOUND="$( (call GET "/library/sections/1/all?type=1"; call GET "/library/sections/2/all?type=4") 2>/dev/null |
            jq -s '[.[].MediaContainer.Metadata[]? | .Media[]? | select((.duration // 0) > 0)] | length' || true)"
        [ "$FOUND" = 4 ] && break
        sleep 2
    done
    if [ "$FOUND" != 4 ]; then
        echo "   library scan timeout ($FOUND files)"; FAILED+=("$VERSION"); docker rm -fv "$CONTAINER" >/dev/null; CONTAINER=""; continue
    fi

    LIBRARY="identifier=com.plexapp.plugins.library"
    A="$(call GET "/library/sections/1/all?type=1" | jq -r '.MediaContainer.Metadata[] | select(any(.Media[].Part[]; .file | contains("A (2020)"))) | .ratingKey' | head -1)"
    B="$(call GET "/library/sections/1/all?type=1" | jq -r '.MediaContainer.Metadata[] | select(any(.Media[].Part[]; .file | contains("B (2021)"))) | .ratingKey')"
    E="$(call GET "/library/sections/2/all?type=4" | jq -r '.MediaContainer.Metadata[0].ratingKey')"
    call GET "/:/scrobble?key=$A&$LIBRARY" >/dev/null
    call GET "/:/progress?key=$B&$LIBRARY&time=120000&state=stopped" >/dev/null
    database "INSERT INTO accounts (id, name) VALUES (4242, 'Rehearsal member');
        INSERT INTO metadata_item_settings (account_id, guid, view_count, view_offset, last_viewed_at)
        SELECT 4242, guid, 0, 180000, 1767200000 FROM metadata_items WHERE id = $E;"

    if ADOPTION_REHEARSAL_PLEX_URL="http://127.0.0.1:$PORT" \
        dotnet test --project "$TEST_PROJECT" --no-build --no-progress \
            --filter "FullyQualifiedName~PlexRehearsalTests" > "$WORK/test.log" 2>&1; then
        echo "   PASS ($(call GET /identity | jq -r .MediaContainer.version))"
    else
        echo "   FAIL"; grep -vE '^\s*$' "$WORK/test.log" | tail -25; FAILED+=("$VERSION")
    fi
    docker rm -fv "$CONTAINER" >/dev/null
    CONTAINER=""
done

if [ "${#FAILED[@]}" -gt 0 ]; then
    echo "FAILED: ${FAILED[*]}"
    exit 1
fi
