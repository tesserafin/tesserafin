#!/usr/bin/env bash
# RFC-0010 S2 evidence: capture and plan against real, disposable Jellyfin containers.
#
# For each version (default: 10.11.0 10.11.11 12.0 12.4, the two ends of each supported line),
# this pulls the official image, records its digest, writes three small fixture films, runs the
# startup wizard, creates a member account and two libraries, creates an API key, seeds per-user
# state through Jellyfin's own API, then runs JellyfinRehearsalTests against it.
#
# Never point this at a household server: it only ever talks to the containers it started.
# Needs docker, ffmpeg, curl, jq and the .NET SDK.
#
# Usage: ci/adoption/rehearse-jellyfin-capture.sh [version...]
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
TEST_PROJECT="$REPO_ROOT/tests/Tesserafin.Adoption.Tests/Tesserafin.Adoption.Tests.csproj"
VERSIONS=("$@")
[ "${#VERSIONS[@]}" -gt 0 ] || VERSIONS=(10.11.0 10.11.11 12.0 12.4)

WORK="$(mktemp -d)"
chmod 700 "$WORK"
CONTAINER=""
cleanup() {
    if [ -n "$CONTAINER" ]; then docker rm -f "$CONTAINER" >/dev/null 2>&1 || true; fi
    rm -rf "$WORK"
}
trap cleanup EXIT

# Three 30-second films; the archive holds a second copy of A.
for film in "films/A (2020)/A (2020).mp4" "films/B (2021)/B (2021).mp4" "archive/A (2020)/A (2020).mp4"; do
    mkdir -p "$WORK/media/$(dirname "$film")"
    ffmpeg -loglevel error -y -f lavfi -i testsrc=duration=30:size=160x120:rate=2 -pix_fmt yuv420p "$WORK/media/$film"
done
chmod -R a+rX "$WORK/media"

echo "== building the test project"
dotnet build "$TEST_PROJECT" -v q -nologo -clp:ErrorsOnly

AUTH_CLIENT='MediaBrowser Client="tesserafin-rehearsal", Device="fixture", DeviceId="adoption-rehearsal", Version="1.0"'
call() { # method path [json] -- uses $PORT and $TOKEN
    local auth="$AUTH_CLIENT"
    [ -n "${TOKEN:-}" ] && auth="$auth, Token=\"$TOKEN\""
    curl -fsS --max-time 20 -X "$1" "http://127.0.0.1:$PORT$2" \
        -H "Authorization: $auth" -H "Content-Type: application/json" ${3:+--data "$3"}
}

FAILED=()
for VERSION in "${VERSIONS[@]}"; do
    echo "== Jellyfin $VERSION"
    IMAGE="jellyfin/jellyfin:$VERSION"
    docker pull -q "$IMAGE" >/dev/null
    DIGEST="$(docker image inspect "$IMAGE" --format '{{range .RepoDigests}}{{println .}}{{end}}' | grep '^jellyfin/jellyfin@sha256:' | head -1)"
    echo "   image $DIGEST"

    CONTAINER="adoption-rehearsal-$(od -An -N6 -tx1 /dev/urandom | tr -d ' \n')"
    docker run -d --name "$CONTAINER" -p 127.0.0.1::8096 -v "$WORK/media:/srv:ro" "$IMAGE" >/dev/null
    PORT="$(docker port "$CONTAINER" 8096/tcp | head -1 | sed 's/.*://')"
    TOKEN=""

    stable=0
    for _ in $(seq 1 150); do
        if call GET /System/Info/Public >/dev/null 2>&1; then
            stable=$((stable + 1)); [ "$stable" -ge 5 ] && break
        else
            stable=0
        fi
        sleep 2
    done
    [ "$stable" -ge 5 ] || { echo "   startup timeout"; FAILED+=("$VERSION"); docker rm -f "$CONTAINER" >/dev/null; CONTAINER=""; continue; }

    call GET /Startup/User >/dev/null
    call POST /Startup/User '{"Name":"rehearsal-admin","Password":"rehearsal-admin-pass"}' >/dev/null
    call POST /Startup/Complete >/dev/null
    AUTH="$(call POST /Users/AuthenticateByName '{"Username":"rehearsal-admin","Pw":"rehearsal-admin-pass"}')"
    TOKEN="$(jq -r .AccessToken <<<"$AUTH")"
    ADMIN_ID="$(jq -r .User.Id <<<"$AUTH")"
    MEMBER_ID="$(call POST /Users/New '{"Name":"rehearsal-member","Password":"rehearsal-member-pass"}' | jq -r .Id)"

    OPTIONS='{"LibraryOptions":{"EnableRealtimeMonitor":false,"EnableInternetProviders":false,"MetadataSavers":[],"TypeOptions":[{"Type":"Movie","MetadataFetchers":[],"ImageFetchers":[]}]}}'
    call POST "/Library/VirtualFolders?name=Films&collectionType=movies&paths=%2Fsrv%2Ffilms&refreshLibrary=false" "$OPTIONS" >/dev/null
    call POST "/Library/VirtualFolders?name=Archive&collectionType=movies&paths=%2Fsrv%2Farchive&refreshLibrary=true" "$OPTIONS" >/dev/null

    ITEMS=""
    for _ in $(seq 1 90); do
        ITEMS="$(call GET "/Items?userId=$ADMIN_ID&recursive=true&includeItemTypes=Movie&fields=Path")"
        [ "$(jq '[.Items[] | select((.RunTimeTicks // 0) > 200000000)] | length' <<<"$ITEMS")" = 3 ] && break
        sleep 2
    done
    A="$(jq -r '.Items[] | select(.Path == "/srv/films/A (2020)/A (2020).mp4") | .Id' <<<"$ITEMS")"
    B="$(jq -r '.Items[] | select(.Path == "/srv/films/B (2021)/B (2021).mp4") | .Id' <<<"$ITEMS")"
    if [ -z "$A" ] || [ -z "$B" ]; then
        echo "   library scan timeout"; FAILED+=("$VERSION"); docker rm -f "$CONTAINER" >/dev/null; CONTAINER=""; continue
    fi

    # A watched film in a collection: Jellyfin then lists the collection in the place of its films.
    call POST "/Collections?name=Rehearsal&ids=$A,$B" >/dev/null
    call POST "/UserPlayedItems/$A?userId=$ADMIN_ID" >/dev/null
    call POST "/UserFavoriteItems/$B?userId=$ADMIN_ID" >/dev/null
    call POST "/UserItems/$A/UserData?userId=$MEMBER_ID" '{"PlaybackPositionTicks":200000000}' >/dev/null

    call POST "/Auth/Keys?app=tesserafin-rehearsal" >/dev/null
    (umask 077; call GET /Auth/Keys | jq -r '.Items[] | select(.AppName == "tesserafin-rehearsal") | .AccessToken' > "$WORK/key")

    if ADOPTION_REHEARSAL_URL="http://127.0.0.1:$PORT" \
        ADOPTION_REHEARSAL_KEY_FILE="$WORK/key" \
        ADOPTION_REHEARSAL_VERSION="$VERSION" \
        ADOPTION_REHEARSAL_ADMIN_ID="$ADMIN_ID" \
        ADOPTION_REHEARSAL_MEMBER_ID="$MEMBER_ID" \
        dotnet test --project "$TEST_PROJECT" --no-build --no-progress \
            --filter "FullyQualifiedName~JellyfinRehearsalTests" > "$WORK/test.log" 2>&1; then
        echo "   PASS ($(grep -E 'réussie|succeeded|Passed' "$WORK/test.log" | tr -s ' ' | head -1))"
    else
        echo "   FAIL"; grep -vE '^\s*$' "$WORK/test.log" | tail -25; FAILED+=("$VERSION")
    fi

    rm -f "$WORK/key"
    docker rm -f "$CONTAINER" >/dev/null
    CONTAINER=""
done

if [ "${#FAILED[@]}" -gt 0 ]; then
    echo "FAILED: ${FAILED[*]}"
    exit 1
fi
echo "ALL PASSED: ${VERSIONS[*]}"
