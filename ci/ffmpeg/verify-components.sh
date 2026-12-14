#!/usr/bin/env bash
# Licence and source-pin gate for the Tesserafin FFmpeg runtime (F0 / #229).
#
# Usage:
#   ci/ffmpeg/verify-components.sh                     # policy only
#   ci/ffmpeg/verify-components.sh --binary PATH       # also inspect a built ffmpeg
#   ci/ffmpeg/verify-components.sh --platform win-x64  # also name one declared
#                                                      # platform the report is for
#
# The policy lives in ci/ffmpeg/components.json and ci/ffmpeg/ffmpeg-configure.txt.
# This script is the only thing that decides whether that policy holds, so the
# build and the gate read the same two files and cannot drift apart.
#
# What it refuses to accept:
#   * a component with no licence, or a licence outside the permitted set;
#   * a component that is not pinned to a SHA-256 or a 40-character commit;
#   * an excluded component reappearing in the configure flags;
#   * --enable-nonfree or --enable-libfdk-aac anywhere in the flags;
#   * a built binary that reports nonfree/unredistributable, or that carries
#     libfdk_aac in any encoder, decoder or its build configuration.

set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
COMPONENTS="${ROOT}/ci/ffmpeg/components.json"
FLAGS_FILE="${ROOT}/ci/ffmpeg/ffmpeg-configure.txt"
BINARY=""
# A declared platform the report is for. Every platform builds the same fork
# commit, so this only checks that the name is a declared platform and says so.
PLATFORM=""

while [[ $# -gt 0 ]]; do
    case "$1" in
        --binary)     BINARY="$2"; shift 2 ;;
        --components) COMPONENTS="$2"; shift 2 ;;
        --flags)      FLAGS_FILE="$2"; shift 2 ;;
        --platform)   PLATFORM="$2"; shift 2 ;;
        *) echo "unknown argument: $1" >&2; exit 2 ;;
    esac
done

FAILURES=0
fail() { echo "  FAIL: $*" >&2; FAILURES=$((FAILURES + 1)); }
pass() { echo "  ok  : $*"; }

[[ -f "${COMPONENTS}" ]]  || { echo "missing ${COMPONENTS}" >&2; exit 2; }
[[ -f "${FLAGS_FILE}" ]]  || { echo "missing ${FLAGS_FILE}" >&2; exit 2; }

# Licences Tesserafin will redistribute inside a GPL runtime. A licence outside
# this set is not "probably fine" — it stops the build until it is classified.
PERMITTED=(
    "Apache-2.0"
    # glslang: per-file terms. Its LICENSE.txt also carries GPL-3.0 with the Bison
    # exception for a generated parser the project has since removed.
    "BSD-3-Clause AND BSD-2-Clause AND MIT AND Apache-2.0"
    "BSD-2-Clause"
    "BSD-3-Clause"
    "BSD-3-Clause AND AOM-Patent-License-1.0"
    "FTL OR GPL-2.0-or-later"
    "GPL-2.0-or-later"
    "ISC"
    "LGPL-2.0-or-later"
    "LGPL-2.1-or-later"
    "MIT"
    "WTFPL"
    "Zlib"
)

echo "== component policy"
mapfile -t COMPONENT_LINES < <(python3 - "${COMPONENTS}" <<'PY'
import json, sys
d = json.load(open(sys.argv[1]))
for c in d["components"]:
    pin = c.get("sha256") or c.get("commit") or ""
    print("\t".join([c["name"], c.get("license", ""), c.get("sourceType", ""),
                     pin, c.get("url", c.get("repository", "")), c.get("requiredBy", ""),
                     ",".join(c.get("mirrors", []))]))
PY
)

[[ "${#COMPONENT_LINES[@]}" -gt 0 ]] || fail "components.json declares no component"

declare -A SEEN_NAMES=()
for line in "${COMPONENT_LINES[@]}"; do
    IFS=$'\t' read -r name lic kind pin src why mirrors <<<"${line}"
    SEEN_NAMES["${name}"]=1

    if [[ -z "${lic}" ]]; then
        fail "${name} has no licence classification"
    else
        permitted=0
        for p in "${PERMITTED[@]}"; do [[ "${lic}" == "${p}" ]] && { permitted=1; break; }; done
        [[ "${permitted}" -eq 1 ]] || fail "${name} carries unclassified licence '${lic}'"
    fi

    case "${kind}" in
        tar)
            [[ "${pin}" =~ ^[0-9a-f]{64}$ ]] || fail "${name} has no SHA-256 pin"
            [[ "${src}" == https://* ]]      || fail "${name} source URL is not https: '${src}'"
            # A URL that names a branch or a moving tag is not a pin even when a
            # digest accompanies it, because the bytes behind it can be replaced.
            case "${src}" in
                */master*|*/main*|*/HEAD*|*latest*)
                    fail "${name} source URL points at a moving reference: ${src}" ;;
            esac
            # A mirror is an alternative HOST for the same pinned bytes, never a
            # second pin and never a looser one. It answers to the same rules as
            # the primary URL, because the digest below is the only thing that
            # makes either of them safe and a mirror naming a moving reference
            # would be just as wrong there.
            for m in ${mirrors//,/ }; do
                [[ "${m}" == https://* ]] \
                    || fail "${name} mirror is not https: '${m}'"
                case "${m}" in
                    */master*|*/main*|*/HEAD*|*latest*)
                        fail "${name} mirror points at a moving reference: ${m}" ;;
                esac
            done
            ;;
        git)
            [[ "${pin}" =~ ^[0-9a-f]{40}$ ]] || fail "${name} is not pinned to a full commit (got '${pin}')"
            [[ "${src}" == https://* ]]      || fail "${name} repository is not https: '${src}'"
            ;;
        *) fail "${name} has unknown sourceType '${kind}'" ;;
    esac

    [[ -n "${why}" ]] || fail "${name} does not record which Tesserafin capability requires it"
done
[[ "${FAILURES}" -eq 0 ]] && pass "${#COMPONENT_LINES[@]} components: licensed, pinned and justified"

echo "== the FFmpeg baseline is pinned"
python3 - "${COMPONENTS}" <<'PY' || exit 1
import json, re, sys
f = json.load(open(sys.argv[1]))["ffmpeg"]
assert re.fullmatch(r"[0-9a-f]{40}", f["commit"]), "ffmpeg.commit is not a full commit SHA"
assert re.fullmatch(r"[0-9a-f]{40}", f.get("tree", "")), "ffmpeg.tree is not a full git tree id"
assert f["repository"] == f"https://github.com/{f['project']}.git", \
    "ffmpeg.repository is not the fork project's https repository"
assert re.fullmatch(r"n\d+\.\d+(\.\d+)?", f["baseline"]), "ffmpeg.baseline is not an upstream FFmpeg tag"
print(f"  ok  : {f['project']} ({f['baseline']} + the fork's commits) @ {f['commit']}, tree {f['tree']}")
PY

echo "== the platform dimension"
# A component with no 'architectures' key is applicable everywhere, so the set of
# declared platforms is load-bearing: adding one widens every unrestricted
# component at once. This refuses an architecture value that is not a declared
# platform, which is what stops a typo ('win-x86', 'windows-x64') from reading as
# "restricted to nothing" and silently dropping a component from a build.
python3 - "${COMPONENTS}" <<'PY' || exit 1
import json, sys

d = json.load(open(sys.argv[1]))
platforms = d.get("platforms")
failures = 0
if not platforms:
    print("  FAIL: components.json declares no 'platforms'")
    sys.exit(1)
if len(set(platforms)) != len(platforms):
    print("  FAIL: 'platforms' lists a runtime identifier twice")
    failures += 1

unrestricted = []
for c in d["components"]:
    arches = c.get("architectures")
    if arches is None:
        unrestricted.append(c["name"])
        continue
    if not arches:
        print(f"  FAIL: {c['name']} declares an empty 'architectures' list")
        failures += 1
        continue
    for a in arches:
        if a not in platforms:
            print(f"  FAIL: {c['name']} is restricted to '{a}', which is not a declared platform")
            failures += 1
    if not c.get("architectureComment") and set(arches) != set(platforms):
        print(f"  FAIL: {c['name']} is architecture-restricted with no architectureComment")
        failures += 1

if failures:
    sys.exit(1)
print(f"  ok  : platforms {', '.join(platforms)}")
print(f"  ok  : {len(unrestricted)} portable components, "
      f"{len(d['components']) - len(unrestricted)} restricted and justified")
PY

echo "== configure flags"
# Every architecture's flags, not just the common file: a flag that only applies
# to linux-x64 is still a flag this policy has to accept or refuse. When --flags
# points somewhere else (a negative control aiming the gate at a doctored file)
# only that file is read, because the control's whole point is a single input.
ARCH_FLAG_FILES=()
if [[ "${FLAGS_FILE}" == "${ROOT}/ci/ffmpeg/ffmpeg-configure.txt" ]]; then
    for f in "${ROOT}"/ci/ffmpeg/ffmpeg-configure.*.txt; do
        [[ -f "${f}" ]] && ARCH_FLAG_FILES+=("${f}")
    done
fi
FLAGS="$(grep -hvE '^\s*(#|$)' "${FLAGS_FILE}" "${ARCH_FLAG_FILES[@]+"${ARCH_FLAG_FILES[@]}"}" || true)"
[[ -n "${FLAGS}" ]] || fail "${FLAGS_FILE} declares no flags"

if grep -qE -- '--enable-nonfree' <<<"${FLAGS}"; then
    fail "--enable-nonfree is present in ${FLAGS_FILE}"
else
    pass "no --enable-nonfree"
fi
if grep -qE -- '--enable-libfdk-aac' <<<"${FLAGS}"; then
    fail "--enable-libfdk-aac is present in ${FLAGS_FILE}"
else
    pass "no --enable-libfdk-aac"
fi
for required in -- --disable-nonfree --disable-libfdk-aac; do
    [[ "${required}" == "--" ]] && continue
    grep -qE -- "^${required}\$" <<<"${FLAGS}" \
        || fail "${FLAGS_FILE} does not state ${required} explicitly"
done
if grep -qE -- '--enable-lto' <<<"${FLAGS}"; then
    fail "--enable-lto is present; LTO is excluded because it breaks bit-for-bit reproducibility"
else
    pass "no --enable-lto"
fi

# Every --enable-lib* flag must name a component the policy actually pins, and
# no excluded component may be enabled. This is what stops the flags and the
# manifest drifting into different builds.
while read -r flag; do
    [[ "${flag}" =~ ^--enable-(lib)?([a-z0-9_-]+)$ ]] || continue
    feature="${BASH_REMATCH[2]//-/_}"
    case "${feature}" in
        gpl|version3|shared|static|pic|small|cross_compile) continue ;;
    esac
    matched=0
    for name in "${!SEEN_NAMES[@]}"; do
        normalised="${name//-/}"
        [[ "${normalised}" == *"${feature}"* || "${feature}" == *"${normalised}"* ]] && { matched=1; break; }
    done
    # Header-only and kernel-interface features have no source component of the
    # same name; they are named here so the exception is visible, not implicit.
    case "${feature}" in
        vaapi|cuda|cuvid|nvdec|nvenc|ffnvcodec|amf|opencl|openssl|zlib|fontconfig) matched=1 ;;
        # win-x64 only. None of these is a source component either: DXVA2, Direct3D
        # and Schannel are operating-system interfaces reached through the mingw-w64
        # headers and import libraries inside the digest-pinned MSYS2 package set
        # that W1-R retained. Named here so the exception stays visible.
        dxva2|d3d11va|d3d12va|schannel|w32threads) matched=1 ;;
        # Not a component either: it selects clang-as-NVPTX-compiler in the
        # pinned builder image, which is how the *_cuda filter kernels get built.
        cuda_llvm) matched=1 ;;
    esac
    [[ "${matched}" -eq 1 ]] || fail "flag --enable-${BASH_REMATCH[1]}${feature} names no pinned component"
done <<<"${FLAGS}"

mapfile -t EXCLUDED < <(python3 -c '
import json,sys
for k in json.load(open(sys.argv[1]))["excluded"]:
    print(k)' "${COMPONENTS}")
for ex in "${EXCLUDED[@]}"; do
    first="${ex%% *}"
    [[ -n "${first}" ]] || continue
    if grep -qE -- "^--enable-(lib)?${first//-/[-_]}\$" <<<"${FLAGS}"; then
        fail "excluded component '${first}' is enabled in ${FLAGS_FILE}"
    fi
done
pass "no excluded component is enabled"

if [[ -n "${PLATFORM}" ]]; then
    echo "== platform"
    python3 - "${COMPONENTS}" "${PLATFORM}" <<'PY' || exit 1
import json, sys
declared = json.load(open(sys.argv[1])).get("platforms") or []
if sys.argv[2] not in declared:
    print(f"  FAIL: --platform '{sys.argv[2]}' is not a declared platform ({', '.join(declared)})")
    sys.exit(1)
print(f"  ok  : {sys.argv[2]} builds the same fork commit as every platform")
PY
fi

# --- optional: inspect a real binary -----------------------------------------
if [[ -n "${BINARY}" ]]; then
    echo "== built binary"
    [[ -x "${BINARY}" ]] || { echo "not executable: ${BINARY}" >&2; exit 2; }

    license_text="$("${BINARY}" -hide_banner -L 2>/dev/null || true)"
    buildconf="$("${BINARY}" -hide_banner -buildconf 2>/dev/null || true)"

    if grep -qiE 'nonfree|unredistributable' <<<"${license_text}"; then
        fail "the binary reports a nonfree/unredistributable licence"
    else
        pass "the binary reports a redistributable licence"
    fi
    # Match the ENABLING form only: `--disable-libfdk-aac` is the desired state
    # and contains the same substring.
    if grep -qiE -- '--enable-libfdk[-_]aac' <<<"${buildconf}"; then
        fail "the binary was configured with --enable-libfdk-aac"
    else
        pass "libfdk-aac is not enabled in the build configuration"
    fi
    if grep -qiE -- '--enable-nonfree' <<<"${buildconf}"; then
        fail "the binary was configured with --enable-nonfree"
    else
        pass "--enable-nonfree is absent from the build configuration"
    fi
    for listing in encoders decoders; do
        if "${BINARY}" -hide_banner "-${listing}" 2>/dev/null | grep -qi 'fdk'; then
            fail "libfdk_aac appears in -${listing}"
        else
            pass "no fdk codec in -${listing}"
        fi
    done
    printf '  note: %s\n' "$("${BINARY}" -hide_banner -version 2>/dev/null | head -1)"
fi

echo
if [[ "${FAILURES}" -gt 0 ]]; then
    echo "COMPONENTS: FAIL — ${FAILURES} check(s) failed" >&2
    exit 1
fi
echo "COMPONENTS: PASS"
