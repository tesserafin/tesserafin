#!/usr/bin/env bash
# Checks ci/openapi-compat.sh on the committed contract: it reports a breaking change without
# failing, and fails when it has no answer. Needs docker and jq.
set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
SPEC="$ROOT/openapi/openapi.json"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

# expect <exit status> <text the report or the output contains> <what> <base> <head>
# The cases run at the same time; a failure leaves a file behind.
expect() {
    local got=0 out report
    report="$(mktemp "$WORK/report.XXXXXX")"
    out="$("$ROOT/ci/openapi-compat.sh" "$4" "$5" "$report" 2>&1)" || got=$?
    if [ "$got" -eq "$1" ] && grep -qF -- "$2" <<<"$out$(cat "$report")"; then
        echo "  PASS: $3"
    else
        echo "  FAIL: $3: exit $got, expected $1 and '$2'"$'\n'"$out" >&2
        touch "$WORK/failed"
    fi
}

jq 'del(.paths["/System/Ping"])' "$SPEC" > "$WORK/removed-route.json"
jq 'del(.components.schemas.UserDto.properties.Name)' "$SPEC" > "$WORK/removed-property.json"
jq '.components.schemas.UserDto.properties.Added = {"type": "string"}' "$SPEC" > "$WORK/added.json"
jq '.paths = {}' "$SPEC" > "$WORK/no-paths.json"
head -c 1000 "$SPEC" > "$WORK/truncated.json"

expect 0 "API contract: 0 breaking" "the same contract" "$SPEC" "$SPEC" &
expect 0 "API contract: 0 breaking" "an added property" "$SPEC" "$WORK/added.json" &
expect 0 "GET /System/Ping" "a removed route is reported, not refused" "$SPEC" "$WORK/removed-route.json" &
expect 0 "UserDto" "a removed property is reported, not refused" "$SPEC" "$WORK/removed-property.json" &
expect 2 "NO ANSWER" "a truncated file" "$SPEC" "$WORK/truncated.json" &
expect 2 "NO ANSWER" "a contract without paths" "$SPEC" "$WORK/no-paths.json" &
expect 2 "NO ANSWER" "a missing file" "$WORK/none.json" "$SPEC" &

# The engine's own image with another entry point: one fails, the other says nothing.
# shellcheck source=/dev/null
engine="$(. <(grep -E '^OASDIFF_(VERSION|DIGEST)=' "$ROOT/ci/openapi-compat.sh") && echo "tufin/oasdiff:$OASDIFF_VERSION@$OASDIFF_DIGEST")"
for stub in false true; do
    export OASDIFF_IMAGE="tesserafin-openapi-stub-$stub"
    printf 'FROM %s\nENTRYPOINT ["/bin/%s"]\n' "$engine" "$stub" | docker build -q -t "$OASDIFF_IMAGE" - >/dev/null
    expect 2 "NO ANSWER" "an engine that runs /bin/$stub" "$SPEC" "$SPEC" &
done

wait
docker image rm -f tesserafin-openapi-stub-false tesserafin-openapi-stub-true >/dev/null
[ ! -e "$WORK/failed" ]
