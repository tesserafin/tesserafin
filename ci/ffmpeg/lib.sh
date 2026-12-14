#!/usr/bin/env bash
# Shared helpers for the Tesserafin FFmpeg runtime build (F0 / #229).
#
# Sourced by ci/ffmpeg/*.sh. Nothing here fetches, builds or publishes; it
# resolves the pinned inputs and provides the deterministic primitives, so
# "reproducible" has exactly one definition in this tree.

set -euo pipefail

FF_REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
# Overridable so a negative control can aim a gate at a doctored manifest.
# Nothing in CI sets these; if a gate could not be pointed at hostile input,
# the control would silently test the real input and always pass.
FF_COMPONENTS="${FF_COMPONENTS:-${FF_REPO_ROOT}/ci/ffmpeg/components.json}"
FF_FLAGS_FILE="${FF_FLAGS_FILE:-${FF_REPO_ROOT}/ci/ffmpeg/ffmpeg-configure.txt}"

# The builder environment, pinned by digest. Debian 11 carries glibc 2.31, which
# is below the Rocky 9 floor of 2.34, and a toolchain (gcc 10, meson 0.56,
# cmake 3.18, nasm 2.15) new enough for every pinned component. The compiler is
# an INPUT here — this build never produces its own toolchain, which is what
# makes bit-for-bit reproducibility reachable.
# shellcheck disable=SC2034  # read by the scripts that source this file
FF_BUILDER_IMAGE='debian@sha256:99cdf7792e25416bd801861ccd8e2fb27fb527b25e8d9a8704ebc3ead2015675'

# The highest GLIBC symbol version the produced binaries may reference.
# Measured: Rocky 9 = 2.34, Debian 12 = 2.36, Ubuntu 24.04 = 2.39, Fedora 42 = 2.41.
FF_GLIBC_FLOOR="${FF_GLIBC_FLOOR:-2.34}"

# A fixed job count, not $(nproc): parallelism must not be an input to the
# artifact, and two runners with different core counts must agree byte for byte.
FF_JOBS="${FF_JOBS:-4}"

ff_die() { echo "ffmpeg-runtime: $*" >&2; exit 1; }
ff_log() { echo "== $*" >&2; }

ff_arch_triplet() {
    case "$1" in
        linux-x64)   printf 'x86_64\n' ;;
        linux-arm64) printf 'aarch64\n' ;;
        *) ff_die "unsupported architecture: $1" ;;
    esac
}

# The build revision and the FFmpeg baseline have exactly one definition.
ff_load_manifest() {
    [[ -f "${FF_COMPONENTS}" ]] || ff_die "missing ${FF_COMPONENTS}"
    FF_BUILD_REVISION="$(python3 -c 'import json,sys;print(json.load(open(sys.argv[1]))["buildRevision"])' "${FF_COMPONENTS}")"
    FF_FFMPEG_COMMIT="$(python3 -c 'import json,sys;print(json.load(open(sys.argv[1]))["ffmpeg"]["commit"])' "${FF_COMPONENTS}")"
    FF_FFMPEG_REPO="$(python3 -c 'import json,sys;print(json.load(open(sys.argv[1]))["ffmpeg"]["repository"])' "${FF_COMPONENTS}")"
    FF_FFMPEG_BASELINE="$(python3 -c 'import json,sys;print(json.load(open(sys.argv[1]))["ffmpeg"]["baseline"])' "${FF_COMPONENTS}")"
    FF_FFMPEG_TREE="$(python3 -c 'import json,sys;print(json.load(open(sys.argv[1]))["ffmpeg"]["tree"])' "${FF_COMPONENTS}")"
    export FF_BUILD_REVISION FF_FFMPEG_COMMIT FF_FFMPEG_REPO FF_FFMPEG_BASELINE FF_FFMPEG_TREE
}

# SOURCE_DATE_EPOCH is the committer time of the pinned FFmpeg fork commit,
# never the clock and never the server repository: the runtime's timestamps must
# not move when an unrelated server commit lands. fetch-sources.sh refuses a pin
# whose committer time differs, so this value moves with the pin and only then.
#
#   a268d3c5aa602dbdc252efe802b9519cb0ac83ce, committed 2026-12-04T11:27:00Z
ff_source_date_epoch() { printf '1796383620\n'; }

# One definition of "a reproducible tar of this directory". It archives what it
# is given: callers remove .git metadata themselves. It does not drop VCS-named
# files, because .gitignore and .gitattributes belong to the FFmpeg tree whose
# git tree id verify-closure.sh recomputes from the corresponding source.
ff_deterministic_tar() { # <dir> <dest> <compressor...>
    local dir="$1" dest="$2"; shift 2
    tar --create \
        --directory "${dir}" \
        --sort=name \
        --owner=0 --group=0 --numeric-owner \
        --mtime="@$(ff_source_date_epoch)" \
        --format=gnu \
        . | "$@" > "${dest}"
}

# Modes, like owner and mtime, must come from policy rather than from whoever
# ran the packaging. A tree assembled with `cp -a` carries the modes the source
# checkout was created with, so a workstation at umask 002 emits 664/775 where a
# hosted runner at 022 emits 644/755 and the two archives differ for a reason
# unrelated to their contents.
#
# Applied with find rather than tar --mode because tar would rewrite SYMLINK
# modes too. Those are meaningless on Linux but tar records them, so `go-w`
# turned lrwxrwxrwx into lrwxr-xr-x and simply moved the divergence.
ff_normalize_modes() { # <dir>
    find "$1" -type d -exec chmod 755 {} +
    find "$1" -type f -perm -u+x -exec chmod 755 {} +
    find "$1" -type f ! -perm -u+x -exec chmod 644 {} +
}

ff_sha256() { sha256sum "$1" | cut -d' ' -f1; }

ff_clamp_mtimes() { find "$1" -exec touch --no-dereference --date="@$(ff_source_date_epoch)" {} +; }

# The highest GLIBC_2.x symbol version an ELF object references.
ff_glibc_high() { # <elf>
    readelf --dyn-syms -W "$1" 2>/dev/null \
        | grep -oE 'GLIBC_2\.[0-9]+' | sort -uV | tail -1
}

ff_version_le() { [[ "$(printf '%s\n%s\n' "$1" "$2" | sort -V | head -1)" == "$1" ]]; }

# The source is the Tesserafin fork (components.json "ffmpeg"): upstream FFmpeg
# plus one commit per kept change, already applied. Nothing is patched at build
# time. These are the capabilities the fork exists for, asserted on the tree
# before configure so a pin that moved to plain upstream fails the build on
# every platform instead of shipping without them.
ff_assert_fork_tree() { # <ffmpeg source dir>
    local dir="$1"
    [[ ! -e "${dir}/.git" ]] \
        || ff_die "${dir} still has .git: FFmpeg would take its version from git describe"
    grep -q 'ff_vf_tonemapx;' "${dir}/libavfilter/allfilters.c" \
        || ff_die "tonemapx is absent: the pinned commit is not the Tesserafin fork"
    grep -q 'ff_vsrc_alphasrc;' "${dir}/libavfilter/allfilters.c" \
        || ff_die "alphasrc is absent: the pinned commit is not the Tesserafin fork"
    grep -q '"remove_dovi"' "${dir}/libavcodec/bsf/h265_metadata.c" \
        || ff_die "hevc_metadata has no remove_dovi option: the pinned commit is not the Tesserafin fork"
    # a327bc0561 (upstream since n9.1, #305): hlsenc keeps its start time in
    # AV_TIME_BASE_Q, so a remux after a seek in MPEG-TS keeps its segment lengths.
    grep -q 'vs->start_pts = av_rescale_q(pkt->pts, st->time_base, AV_TIME_BASE_Q);' "${dir}/libavformat/hlsenc.c" \
        || ff_die "the hlsenc start time fix (a327bc0561) is absent from the tree"
    # libfdk_aac must stay in FFmpeg's own nonfree list: the fork never carries a
    # change that moves it out (jellyfin-ffmpeg's 0029 is not ported).
    awk '/^EXTERNAL_LIBRARY_NONFREE_LIST=/,/^"/' "${dir}/configure" | grep -q 'libfdk_aac' \
        || ff_die "libfdk_aac is no longer in FFmpeg's nonfree list"
}

# Without .git FFmpeg's version.sh reads RELEASE, so the version is
# "<baseline>-<revision suffix>", e.g. 9.1-tesserafin.1: the shape the server's
# EncoderValidator parses. A git-describe hash there makes the server refuse the
# runtime at startup.
ff_assert_ffmpeg_version() { # <configured ffmpeg source dir>
    local dir="$1" expected="${FF_FFMPEG_BASELINE#n}-${FF_BUILD_REVISION#*-}" got
    got="$(sed -n 's/^#define FFMPEG_VERSION "\(.*\)"$/\1/p' "${dir}/libavutil/ffversion.h")"
    [[ "${got}" == "${expected}" ]] \
        || ff_die "FFmpeg reports version '${got}', expected '${expected}'"
}
