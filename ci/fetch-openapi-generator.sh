#!/usr/bin/env bash
#
# Put the OpenAPI generator used by the web SDK at PATH, verified against a pinned digest.
#
# Left to itself, the generator's npm wrapper downloads this jar from Maven Central on every run.
# Maven Central rate-limits by address (HTTP 429), and hosted runners share addresses, so SDK
# Provenance failed on commits that had nothing wrong. A file already at PATH, for instance from a
# CI cache, is kept only if its digest matches.
#
# Usage: ci/fetch-openapi-generator.sh PATH
set -euo pipefail

# Must match "generator-cli".version in the web repository's openapitools.json.
VERSION="7.11.0"
SHA256="113c25df5a781d5a1fc2b883f12fe8f263db285ab12e15854d5b15306e1bf7fc"
ARTIFACT="org/openapitools/openapi-generator-cli/${VERSION}/openapi-generator-cli-${VERSION}.jar"

dest="${1:?destination path required}"

verified() { printf '%s  %s\n' "$SHA256" "$1" | sha256sum --check --status 2>/dev/null; }

if [ -f "$dest" ] && verified "$dest"; then
    echo "openapi-generator ${VERSION}: already present and verified"
    exit 0
fi

mkdir -p "$(dirname "$dest")"
part="${dest}.part"
trap 'rm -f "$part"' EXIT

# The second source is Google's mirror of Maven Central. The digest decides, not the host.
for base in https://repo1.maven.org/maven2 https://maven-central.storage-download.googleapis.com/maven2; do
    if ! curl --fail --silent --show-error --location --retry 2 --max-time 300 --output "$part" "${base}/${ARTIFACT}"; then
        echo "openapi-generator ${VERSION}: not available from ${base}" >&2
    elif ! verified "$part"; then
        echo "openapi-generator ${VERSION}: ${base} served a file that does not match the pinned sha256" >&2
    else
        mv "$part" "$dest"
        echo "openapi-generator ${VERSION}: downloaded from ${base} and verified"
        exit 0
    fi
done

echo "openapi-generator ${VERSION}: no source served the pinned file" >&2
exit 1
