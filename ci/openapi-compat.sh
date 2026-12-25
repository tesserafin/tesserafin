#!/usr/bin/env bash
# Reports what a pull request changes in the API contract.
#
# Breaking changes are allowed (AGENTS.md): the server, the generated SDK and the clients
# move together, and nobody else calls this API. The report says which operations break, so
# the web SDK and the mobile contract are regenerated knowingly. What fails is a comparison
# that did not happen.
#
# Usage: ci/openapi-compat.sh <base-openapi.json> <head-openapi.json> <report.md>
# Exit:  0  the report is written, breaking changes or not
#        2  no answer: not a contract, or an engine that failed or answered nothing
#
# OASDIFF_IMAGE replaces the engine; ci/tests/openapi-compat.test.sh uses it to break it.
set -uo pipefail

OASDIFF_VERSION="v1.26.1"
OASDIFF_DIGEST="sha256:aae8cfcf7d18d3b0ebce6bdf407623bf8788ca318c7a0440627aaf583ed3e9f4"
OASDIFF_IMAGE="${OASDIFF_IMAGE:-tufin/oasdiff:${OASDIFF_VERSION}@${OASDIFF_DIGEST}}"

no_answer() {
    echo "RESULT: NO ANSWER: $*" >&2
    exit 2
}

[ $# -eq 3 ] || no_answer "usage: $0 <base-openapi.json> <head-openapi.json> <report.md>"

STAGE="$(mktemp -d)" || no_answer "no temporary directory"
trap 'rm -rf "$STAGE"' EXIT

# The engine reports a file with no paths as "no change".
for side in "base:$1" "head:$2"; do
    jq -e '(.openapi | startswith("3.")) and (.paths | length > 0)' "${side#*:}" >/dev/null 2>&1 \
        || no_answer "the ${side%%:*} file is not an OpenAPI 3 document with paths: ${side#*:}"
    cp -- "${side#*:}" "$STAGE/${side%%:*}.json" || no_answer "cannot read ${side#*:}"
done
chmod a+rx "$STAGE" && chmod a+r "$STAGE"/*.json

changelog() {
    timeout --kill-after=10 300 \
        docker run --rm --network none --read-only --cap-drop ALL --security-opt no-new-privileges \
            -v "$STAGE:/data:ro" "$OASDIFF_IMAGE" \
            changelog --allow-external-refs=false -f "$1" /data/base.json /data/head.json
}

findings="$(changelog json)" || no_answer "the engine failed"
breaking="$(jq -er 'if type == "array" then map(select(.level >= 3)) | length else error end' <<<"$findings")" \
    || no_answer "the engine did not answer with a list of changes"
text="$(changelog markup)" || no_answer "the engine failed while writing the changelog"

{
    echo "## API contract: ${breaking} breaking change(s)"
    echo
    echo "Breaking changes are allowed. Regenerate the clients that use these operations"
    echo "([OpenAPI contract](https://github.com/tesserafin/tesserafin/blob/master/docs/openapi-contract.md))."
    echo
    echo "$text"
} > "$3" || no_answer "cannot write $3"

echo "RESULT: ${breaking} breaking change(s), report in $3"
