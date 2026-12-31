#!/usr/bin/env bash
# Starts a real Tesserafin server for browser tests: bound to a TCP port, serving a web build, with
# an administrator, a restricted user and five small libraries. Everything lives in a temporary
# folder that is removed on exit. See docs/e2e-real-server.md.
#
# The integration tests cannot stand in for it: they run the server in process, with no socket a
# browser could reach.
#
# USAGE:
#
#   # Hold the server up until Ctrl-C.
#   ./ci/serve-e2e.sh --webdir ../tesserafin-web/dist
#
#   # Run a command with TESSERAFIN_E2E_* exported, then stop the server.
#   ./ci/serve-e2e.sh --webdir ../tesserafin-web/dist \
#       --exec 'cd ../tesserafin-web && npx playwright test'
#
# OPTIONS:
#   --webdir PATH     web build to serve, from `npm run build:production` (default: ../tesserafin-web/dist)
#   --port N          TCP port to bind (default: a free port)
#   --exec CMD        run CMD once the server is ready, then stop; exit with its status
#   --user NAME       administrator to create    (default: $TESSERAFIN_E2E_USER or smokeadmin)
#   --password PW     password of that user      (default: $TESSERAFIN_E2E_PASSWORD or smokepass123)
#   --datadir PATH    use PATH instead of a temporary folder (implies --keep)
#   --no-build        skip `dotnet build`, reuse the existing Tesserafin.Server binary
#   --keep            keep the temporary folder on exit (prints its path)
#   --timeout N       seconds to wait for the server, and again for its libraries (default: 180)
#   -h, --help        show this text
#
# FIXTURES. The web specs find them by title: change both repositories together.
#
#   library "Movies" (movies): exactly these two items, the only library of its kind
#     Smoke Test Movie (2020).mp4 + .en.srt   H264 + AAC in MP4            direct play, external subtitle
#     Transcode Probe (2021).mp4              MPEG-4 Part 2 + AC-3 in MP4  transcode
#
#   library "Codec Probes" (homevideos): withheld from the restricted user
#     Remux Probe (2022).ts                   H264 + AAC in MPEG-TS        remux
#
#   library "Film Probes" (mixed content, so that its items are films without joining "Movies")
#     Container Film (2023).ts + .en.srt      H264 + AAC in MPEG-TS        remux
#     Dubbed Film (2024).mkv + .en.srt        H264 + 2 x AC-3 in Matroska  audio transcode; video too, below 1.2 Mbps
#
#   library "Series Probes" (tvshows): two episodes in a row, for the play queue
#     Probe Series S01E01.mkv                 H264 + AC-3 in Matroska      audio transcode
#     Probe Series S01E02.ts                  H264 + AAC in MPEG-TS        remux
#
#   library "Series Marathon" (tvshows): 110 episodes, for what follows an episode, a season and a device
#     Long Series S01E01-S01E105.mp4          H264 + AAC English, French   direct play, remux for French
#     Long Series S02E01-S02E05.mp4           H264 + AAC French, English   the same, in the other order
#                                             (S02E04: English only)
#     Vanishing Series S01E01-S01E05.mp4      H264 + AAC English, French   deleted while it plays
#
#   library "Saga Probes" (mixed content): three films of one saga, "Chase Collection"
#     The Chase (2014).mp4                    H264 + AAC English, French   direct play, remux for French
#     Another Chase (2017).mp4                H264 + AAC French, English   the same, in the other order
#     Chase of the Toys (2019).mp4            H264 + AAC English, French
#
#   library "Book Probes" (books): "Low Tide" as EPUB, MOBI and AZW3, one page long; "The Slow Bell"
#     (FB2, a novel), "Harbour Plans" (PDF) and "Gulls" (CBZ), 12 pages each
#   library "Music Probes" (music): three albums of one song, by two artists, in two genres
#
#   library "Photo Probes" (homevideos): 24 photos of four shapes
#
# Chromium decodes neither MPEG-4 Part 2 nor AC-3, and the web client declares no MPEG-TS, which is
# what makes the remux and transcode cases certain (docs/playback-remux-rig.md).
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$REPO_ROOT"

SERVER_PROJECT="Tesserafin.Server/Tesserafin.Server.csproj"
SERVER_DLL="Tesserafin.Server/bin/Debug/net10.0/tesserafin.dll"

# The Authorization header every request needs; api() adds the token to it.
AUTH_CLIENT='MediaBrowser Client="Tesserafin E2E Harness", Device="ci/serve-e2e.sh", DeviceId="tesserafin-ci-serve-e2e", Version="0.0.0"'

PORT=""
WEBDIR=""
EXEC_CMD=""
DATADIR=""
DO_BUILD=1
KEEP=0
READY_TIMEOUT=180
E2E_USER="${TESSERAFIN_E2E_USER:-smokeadmin}"
E2E_PASSWORD="${TESSERAFIN_E2E_PASSWORD:-smokepass123}"
# See "Restricted user" below.
RESTRICTED_USER="${TESSERAFIN_E2E_RESTRICTED_USER:-smokerestricted}"
RESTRICTED_PASSWORD="${TESSERAFIN_E2E_RESTRICTED_PASSWORD:-restrictedpass123}"

banner() {
    echo ""
    echo "======================================================================"
    echo "== $*"
    echo "======================================================================"
}

log() { echo "[serve-e2e] $*"; }
fail_usage() { echo "ERROR: $*" >&2; exit 2; }
json_string() { python3 -c 'import json,sys; print(json.dumps(sys.argv[1]))' "$1"; }
urlenc() { python3 -c 'import sys,urllib.parse; print(urllib.parse.quote(sys.argv[1], safe=""))' "$1"; }

# ---------------------------------------------------------------------------
# Argument parsing
# ---------------------------------------------------------------------------
while [ $# -gt 0 ]; do
    case "$1" in
        --port)     [ $# -ge 2 ] || fail_usage "--port requires a value";     PORT="$2"; shift 2 ;;
        --webdir)   [ $# -ge 2 ] || fail_usage "--webdir requires a PATH";    WEBDIR="$2"; shift 2 ;;
        --exec)     [ $# -ge 2 ] || fail_usage "--exec requires a command";   EXEC_CMD="$2"; shift 2 ;;
        --user)     [ $# -ge 2 ] || fail_usage "--user requires a value";     E2E_USER="$2"; shift 2 ;;
        --password) [ $# -ge 2 ] || fail_usage "--password requires a value"; E2E_PASSWORD="$2"; shift 2 ;;
        --datadir)  [ $# -ge 2 ] || fail_usage "--datadir requires a PATH";   DATADIR="$2"; KEEP=1; shift 2 ;;
        --timeout)  [ $# -ge 2 ] || fail_usage "--timeout requires seconds";  READY_TIMEOUT="$2"; shift 2 ;;
        --no-build) DO_BUILD=0; shift ;;
        --keep)     KEEP=1; shift ;;
        -h|--help)  awk 'NR > 1 { if (!/^#/) exit; sub(/^# ?/, ""); print }' "${BASH_SOURCE[0]}"; exit 0 ;;
        *)          fail_usage "unexpected argument: $1" ;;
    esac
done

command -v curl >/dev/null 2>&1 || fail_usage "curl is required but not on PATH"
command -v ffmpeg >/dev/null 2>&1 || fail_usage "ffmpeg is required to synthesize media fixtures but is not on PATH"
command -v dotnet >/dev/null 2>&1 || fail_usage "dotnet is required but not on PATH"

# ---------------------------------------------------------------------------
# The web build
# ---------------------------------------------------------------------------
[ -n "$WEBDIR" ] || WEBDIR="$REPO_ROOT/../tesserafin-web/dist"
WEBDIR_ABS="$(cd "$WEBDIR" 2>/dev/null && pwd || true)"
[ -n "$WEBDIR_ABS" ] || fail_usage "--webdir path does not exist: $WEBDIR (build it with: npm run build:production)"
[ -f "$WEBDIR_ABS/index.html" ] || fail_usage \
    "'$WEBDIR_ABS' has no index.html: not a web build (build it with: npm run build:production)"

# ---------------------------------------------------------------------------
# A free port, as the kernel gives it. The address is 127.0.0.1 and not "localhost", which may
# resolve to IPv6 while the server listens on IPv4.
# ---------------------------------------------------------------------------
if [ -z "$PORT" ]; then
    PORT="$(python3 -c 'import socket; s=socket.socket(); s.bind(("127.0.0.1",0)); print(s.getsockname()[1]); s.close()' 2>/dev/null || true)"
    [ -n "$PORT" ] || fail_usage "could not auto-detect a free port (python3 unavailable?) — pass --port N explicitly"
fi
BASE_URL="http://127.0.0.1:${PORT}"

# ---------------------------------------------------------------------------
# Throwaway data tree. Never the user's real Tesserafin installation.
# ---------------------------------------------------------------------------
CREATED_TMP=0
if [ -z "$DATADIR" ]; then
    DATADIR="$(mktemp -d -t tesserafin-e2e-XXXXXXXX)"
    CREATED_TMP=1
fi
mkdir -p "$DATADIR"
DATADIR="$(cd "$DATADIR" && pwd)"
CONFIG_DIR="$DATADIR/config"
MEDIA_DIR="$DATADIR/media/movies"
PROBE_DIR="$DATADIR/media/probes"
FILM_ROOT="$DATADIR/media/films"
SERIES_ROOT="$DATADIR/media/series"
LONG_SERIES_ROOT="$DATADIR/media/long-series"
SAGA_ROOT="$DATADIR/media/saga"
BOOK_ROOT="$DATADIR/media/books"
MUSIC_ROOT="$DATADIR/media/music"
PHOTO_ROOT="$DATADIR/media/photos"
LOG_FILE="$DATADIR/server.log"
mkdir -p "$CONFIG_DIR" "$MEDIA_DIR" "$PROBE_DIR"

SERVER_PID=""
# Populated after AuthenticateByName; api() folds it into the Authorization header once set.
TOKEN=""

cleanup() {
    local status=$?
    trap - EXIT INT TERM

    if [ -n "$SERVER_PID" ] && kill -0 "$SERVER_PID" 2>/dev/null; then
        log "stopping server (pid $SERVER_PID)"
        # SIGINT: the server stops at once, where SIGTERM took more than 10 s
        kill -INT "$SERVER_PID" 2>/dev/null || true
        for _ in $(seq 1 20); do
            kill -0 "$SERVER_PID" 2>/dev/null || break
            sleep 0.5
        done
        if kill -0 "$SERVER_PID" 2>/dev/null; then
            log "server still up after SIGINT — sending SIGKILL"
            kill -KILL "$SERVER_PID" 2>/dev/null || true
        fi
        wait "$SERVER_PID" 2>/dev/null || true
    fi

    if [ "$KEEP" -eq 1 ] || [ "$CREATED_TMP" -eq 0 ]; then
        log "data directory retained at: $DATADIR"
        log "server log: $LOG_FILE"
    else
        rm -rf "$DATADIR"
        log "removed throwaway data directory"
    fi

    exit "$status"
}
trap cleanup EXIT INT TERM

# ---------------------------------------------------------------------------
# Build
# ---------------------------------------------------------------------------
if [ "$DO_BUILD" -eq 1 ]; then
    banner "Building Tesserafin.Server (host dotnet SDK)"
    dotnet build "$SERVER_PROJECT" -c Debug --nologo -clp:ErrorsOnly
fi
[ -f "$SERVER_DLL" ] || fail_usage "server binary not found at $SERVER_DLL (drop --no-build, or run: dotnet build $SERVER_PROJECT)"

# ---------------------------------------------------------------------------
# Media fixtures, made with ffmpeg and named "<Title> (<Year>).<ext>" in a folder
# of the same name, as the server expects of a film. ffprobe checks each one: the
# playback case it stands for depends on its codecs and container.
# ---------------------------------------------------------------------------
command -v ffprobe >/dev/null 2>&1 || fail_usage "ffprobe is required to verify the media fixtures but is not on PATH"

# Single scalar stream property, or empty if the stream does not exist.
# SELECTOR is an ffprobe -select_streams value: v:0 (first video), a:0, s:0.
probe_stream() {
    ffprobe -v error -select_streams "$2" -show_entries "stream=$3" \
        -of default=noprint_wrappers=1:nokey=1 "$1" 2>/dev/null | head -1
}

# The demuxer's format_name, which ffprobe reports as a comma-joined family list
# ("mov,mp4,m4a,3gp,3g2,mj2" for MP4, "matroska,webm" for MKV) — never a single name.
probe_format() {
    ffprobe -v error -show_entries format=format_name \
        -of default=noprint_wrappers=1:nokey=1 "$1" 2>/dev/null
}

# Compare container-independent stream metadata. Read the top-level streams so
# ffprobe does not count the MPEG-TS program's streams a second time.
probe_fingerprint() {
    ffprobe -v error -show_entries stream=codec_name,profile,width,height,sample_rate,channels \
        -of json "$1" | python3 -c 'import json,sys; print(json.dumps(json.load(sys.stdin)["streams"], sort_keys=True))'
}

fixture_fail() { echo "ERROR: fixture assertion failed: $*" >&2; exit 1; }

assert_codec() {
    # assert_codec FILE SELECTOR EXPECTED_CODEC_NAME
    local actual
    actual="$(probe_stream "$1" "$2" codec_name)"
    [ "$actual" = "$3" ] || fixture_fail "$1: stream $2 is codec_name='${actual:-<absent>}', expected '$3'"
    log "    ffprobe ok: stream $2 codec_name=$actual"
}

assert_container() {
    # assert_container FILE EXPECTED_DEMUXER — membership test against the family list.
    local actual
    actual="$(probe_format "$1")"
    case ",${actual}," in
        *",$2,"*) ;;
        *) fixture_fail "$1: format_name='${actual:-<absent>}' does not contain '$2'" ;;
    esac
    log "    ffprobe ok: format_name=$actual (contains '$2')"
}

assert_under_mib() {
    # assert_under_mib FILE N — for a fixture whose purpose needs more bytes than the 1 MiB rule.
    local bytes
    bytes="$(stat -c %s "$1" 2>/dev/null || echo 0)"
    [ "$bytes" -gt 0 ] || fixture_fail "$1: file is empty or missing"
    [ "$bytes" -lt $(( $2 * 1048576 )) ] || fixture_fail "$1: ${bytes} bytes — this fixture must stay under $2 MiB"
    log "    size ok: ${bytes} bytes (cap $2 MiB)"
}

assert_under_1mib() {
    local bytes
    bytes="$(stat -c %s "$1" 2>/dev/null || echo 0)"
    [ "$bytes" -gt 0 ] || fixture_fail "$1: file is empty or missing"
    [ "$bytes" -lt 1048576 ] || fixture_fail "$1: ${bytes} bytes — fixtures must stay under 1 MiB"
    log "    size ok: ${bytes} bytes"
}

DIRECTPLAY_DIR="$MEDIA_DIR/Smoke Test Movie (2020)"
DIRECTPLAY_FILE="$DIRECTPLAY_DIR/Smoke Test Movie (2020).mp4"
# The name of the film, then the language: how the server recognises an external subtitle
SUBTITLE_FILE="$DIRECTPLAY_DIR/Smoke Test Movie (2020).en.srt"
TRANSCODE_DIR="$MEDIA_DIR/Transcode Probe (2021)"
TRANSCODE_FILE="$TRANSCODE_DIR/Transcode Probe (2021).mp4"
REMUX_DIR="$PROBE_DIR/Remux Probe (2022)"
REMUX_FILE="$REMUX_DIR/Remux Probe (2022).ts"
FILM_DIR="$FILM_ROOT/Container Film (2023)"
FILM_FILE="$FILM_DIR/Container Film (2023).ts"
FILM_SUBTITLE_FILE="$FILM_DIR/Container Film (2023).en.srt"
DUBBED_DIR="$FILM_ROOT/Dubbed Film (2024)"
DUBBED_FILE="$DUBBED_DIR/Dubbed Film (2024).mkv"
DUBBED_SUBTITLE_FILE="$DUBBED_DIR/Dubbed Film (2024).en.srt"
SEASON_DIR="$SERIES_ROOT/Probe Series/Season 01"
EPISODE1_FILE="$SEASON_DIR/Probe Series S01E01.mkv"
EPISODE2_FILE="$SEASON_DIR/Probe Series S01E02.ts"
mkdir -p "$DIRECTPLAY_DIR" "$TRANSCODE_DIR" "$REMUX_DIR" "$FILM_DIR" "$DUBBED_DIR" "$SEASON_DIR"

banner "Synthesizing media fixtures with ffmpeg (each one ffprobe-verified)"

# --- 1. DIRECT PLAY: H264 + AAC in MP4 -------------------------------------
log "fixture: $DIRECTPLAY_FILE (direct play — H264 + AAC in MP4)"
ffmpeg -hide_banner -loglevel error -y \
    -f lavfi -i "testsrc=size=320x240:rate=15:duration=2" \
    -f lavfi -i "sine=frequency=1000:duration=2" \
    -c:v libx264 -preset ultrafast -pix_fmt yuv420p \
    -c:a aac -movflags +faststart \
    "$DIRECTPLAY_FILE"
assert_container "$DIRECTPLAY_FILE" mp4
assert_codec     "$DIRECTPLAY_FILE" v:0 h264
assert_codec     "$DIRECTPLAY_FILE" a:0 aac
assert_under_1mib "$DIRECTPLAY_FILE"

# --- 2. EXTERNAL SUBTITLE: SubRip sidecar next to fixture 1 ----------------
log "fixture: $SUBTITLE_FILE (external subtitle — SubRip sidecar)"
cat > "$SUBTITLE_FILE" <<'SRT'
1
00:00:00,200 --> 00:00:01,000
Tesserafin E2E external subtitle, cue one.

2
00:00:01,000 --> 00:00:01,900
Tesserafin E2E external subtitle, cue two.
SRT
assert_container "$SUBTITLE_FILE" srt
assert_codec     "$SUBTITLE_FILE" s:0 subrip
assert_under_1mib "$SUBTITLE_FILE"

# --- 3. TRANSCODE: MPEG-4 Part 2 + AC-3 in MP4 -----------------------------
log "fixture: $TRANSCODE_FILE (transcode — MPEG-4 Part 2 + AC-3 in MP4)"
ffmpeg -hide_banner -loglevel error -y \
    -f lavfi -i "testsrc=size=320x240:rate=15:duration=2" \
    -f lavfi -i "sine=frequency=1000:duration=2" \
    -c:v mpeg4 -pix_fmt yuv420p \
    -c:a ac3 -b:a 96k -movflags +faststart \
    "$TRANSCODE_FILE"
assert_container "$TRANSCODE_FILE" mp4
assert_codec     "$TRANSCODE_FILE" v:0 mpeg4
assert_codec     "$TRANSCODE_FILE" a:0 ac3
assert_under_1mib "$TRANSCODE_FILE"

# --- 4. REMUX: copy the H264 + AAC streams from fixture 1 to MPEG-TS ------
log "fixture: $REMUX_FILE (remux — H264 + AAC in MPEG-TS)"
ffmpeg -hide_banner -loglevel error -y -i "$DIRECTPLAY_FILE" -c copy -f mpegts "$REMUX_FILE"
assert_container "$REMUX_FILE" mpegts
assert_codec     "$REMUX_FILE" v:0 h264
assert_codec     "$REMUX_FILE" a:0 aac
assert_under_1mib "$REMUX_FILE"
DIRECTPLAY_FP="$(probe_fingerprint "$DIRECTPLAY_FILE")"
REMUX_FP="$(probe_fingerprint "$REMUX_FILE")"
[ "$DIRECTPLAY_FP" != '[]' ] || fixture_fail "$DIRECTPLAY_FILE: ffprobe returned no streams"
[ "$DIRECTPLAY_FP" = "$REMUX_FP" ] || fixture_fail \
    "remux fixture is not a remux — stream fingerprints differ.
    $DIRECTPLAY_FILE: $DIRECTPLAY_FP
    $REMUX_FILE: $REMUX_FP"
log "    remux ok: stream fingerprints identical to the direct-play MP4 ($(printf '%s' "$DIRECTPLAY_FP" | tr '\n' ' '))"

# --- 5. REMUX, AS A MOVIE: H264 + AAC in MPEG-TS, 30 s, a keyframe every second -----------
log "fixture: $FILM_FILE (remux film — H264 + AAC in MPEG-TS, 30 s)"
# -g/-keyint_min 15 at 15 fps: one keyframe per second, so a stream copy can be cut into
# several HLS segments and a seek lands inside the film rather than at its only keyframe.
ffmpeg -hide_banner -loglevel error -y \
    -f lavfi -i "testsrc=size=320x240:rate=15:duration=30" \
    -f lavfi -i "sine=frequency=1000:duration=30" \
    -c:v libx264 -preset ultrafast -crf 36 -pix_fmt yuv420p \
    -g 15 -keyint_min 15 -sc_threshold 0 \
    -c:a aac -b:a 64k -f mpegts \
    "$FILM_FILE"
assert_container "$FILM_FILE" mpegts
assert_codec     "$FILM_FILE" v:0 h264
assert_codec     "$FILM_FILE" a:0 aac
assert_under_1mib "$FILM_FILE"
log "fixture: $FILM_SUBTITLE_FILE (external subtitle — SubRip sidecar of the remux film)"
cat > "$FILM_SUBTITLE_FILE" <<'SRT'
1
00:00:00,500 --> 00:00:10,000
Tesserafin E2E remux film subtitle, cue one.

2
00:00:10,000 --> 00:00:29,000
Tesserafin E2E remux film subtitle, cue two.
SRT
assert_container "$FILM_SUBTITLE_FILE" srt

# --- 6. TRANSCODE, AS A MOVIE: H264 + two AC-3 tracks in Matroska, 30 s ---------------------
log "fixture: $DUBBED_FILE (transcode film — H264 + 2 x AC-3 in Matroska, 30 s)"
# The second track is the default one, so the track the server selects for a user with no
# preference is not simply the first; the two tones tell the tracks apart.
# The video is a constant 1.2 Mbps, not the near-empty CRF stream of the other fixtures: the
# player's quality menu only offers ceilings BELOW the source bitrate, and the browser proof needs
# one that forces the video to be encoded. That is why this fixture is allowed 8 MiB.
ffmpeg -hide_banner -loglevel error -y \
    -f lavfi -i "testsrc2=size=320x240:rate=15:duration=30" \
    -f lavfi -i "sine=frequency=1000:duration=30" \
    -f lavfi -i "sine=frequency=440:duration=30" \
    -map 0:v -map 1:a -map 2:a \
    -c:v libx264 -preset ultrafast -pix_fmt yuv420p \
    -b:v 1200k -minrate 1200k -maxrate 1200k -bufsize 1200k -x264-params nal-hrd=cbr \
    -g 15 -keyint_min 15 -sc_threshold 0 \
    -c:a ac3 -b:a 64k -ac 2 \
    -metadata:s:a:0 language=fre -metadata:s:a:1 language=eng \
    -disposition:a:0 0 -disposition:a:1 default \
    -f matroska \
    "$DUBBED_FILE"
assert_container "$DUBBED_FILE" matroska
assert_codec     "$DUBBED_FILE" v:0 h264
assert_codec     "$DUBBED_FILE" a:0 ac3
assert_codec     "$DUBBED_FILE" a:1 ac3
assert_under_mib "$DUBBED_FILE" 8
log "fixture: $DUBBED_SUBTITLE_FILE (external subtitle — SubRip sidecar of the transcode film)"
cat > "$DUBBED_SUBTITLE_FILE" <<'SRT'
1
00:00:00,500 --> 00:00:10,000
Tesserafin E2E transcode film subtitle, cue one.

2
00:00:10,000 --> 00:00:29,000
Tesserafin E2E transcode film subtitle, cue two.
SRT
assert_container "$DUBBED_SUBTITLE_FILE" srt
assert_codec     "$FILM_SUBTITLE_FILE" s:0 subrip

# --- 7. EPISODES: a transcode and a remux, as consecutive episodes of one series --------------
log "fixture: $EPISODE1_FILE (transcode episode — H264 + AC-3 in Matroska, 20 s)"
ffmpeg -hide_banner -loglevel error -y \
    -f lavfi -i "testsrc=size=320x240:rate=15:duration=20" \
    -f lavfi -i "sine=frequency=660:duration=20" \
    -c:v libx264 -preset ultrafast -crf 36 -pix_fmt yuv420p \
    -g 15 -keyint_min 15 -sc_threshold 0 \
    -c:a ac3 -b:a 64k -ac 2 -f matroska \
    "$EPISODE1_FILE"
assert_container "$EPISODE1_FILE" matroska
assert_codec     "$EPISODE1_FILE" v:0 h264
assert_codec     "$EPISODE1_FILE" a:0 ac3
assert_under_1mib "$EPISODE1_FILE"
log "fixture: $EPISODE2_FILE (remux episode — H264 + AAC in MPEG-TS, 20 s)"
ffmpeg -hide_banner -loglevel error -y \
    -f lavfi -i "testsrc=size=320x240:rate=15:duration=20" \
    -f lavfi -i "sine=frequency=880:duration=20" \
    -c:v libx264 -preset ultrafast -crf 36 -pix_fmt yuv420p \
    -g 15 -keyint_min 15 -sc_threshold 0 \
    -c:a aac -b:a 64k -f mpegts \
    "$EPISODE2_FILE"
assert_container "$EPISODE2_FILE" mpegts
assert_codec     "$EPISODE2_FILE" v:0 h264
assert_codec     "$EPISODE2_FILE" a:0 aac
assert_under_1mib "$EPISODE2_FILE"

# --- 8. A LONG SERIES: every episode of a season is a link to the same file ---------------------
long_season() {
    # long_season SERIES SEASON EPISODES FIRST_LANGUAGE SECOND_LANGUAGE
    local dir file season number series="$1"
    shift
    season="$(printf '%02d' "$1")"
    dir="$LONG_SERIES_ROOT/$series/Season $season"
    file="$dir/$series S${season}E01.mp4"
    mkdir -p "$dir"
    log "fixture: $file and $(($2 - 1)) more (H264 + AAC $3 and $4 in MP4, 20 s)"
    ffmpeg -hide_banner -loglevel error -y \
        -f lavfi -i "testsrc=size=320x240:rate=15:duration=20" \
        -f lavfi -i "sine=frequency=440:duration=20" \
        -f lavfi -i "sine=frequency=550:duration=20" \
        -map 0:v -map 1:a -map 2:a \
        -c:v libx264 -preset ultrafast -crf 36 -pix_fmt yuv420p \
        -g 15 -keyint_min 15 -sc_threshold 0 \
        -c:a aac -b:a 64k -metadata:s:a:0 "language=$3" -metadata:s:a:1 "language=$4" \
        -movflags +faststart "$file"
    assert_container "$file" mp4
    assert_codec     "$file" a:1 aac
    assert_under_1mib "$file"
    for number in $(seq -f '%02g' 2 "$2"); do
        ln -f "$file" "$dir/$series S${season}E${number}.mp4"
    done
}
long_season "Long Series" 1 105 eng fra
long_season "Long Series" 2 5 fra eng

# One episode without the second language of the others.
ENGLISH_ONLY_FILE="$LONG_SERIES_ROOT/Long Series/Season 02/Long Series S02E04.mp4"
rm "$ENGLISH_ONLY_FILE"
log "fixture: $ENGLISH_ONLY_FILE (English only)"
ffmpeg -hide_banner -loglevel error -y \
    -i "$LONG_SERIES_ROOT/Long Series/Season 02/Long Series S02E05.mp4" \
    -map 0:v -map 0:a:1 -c copy -movflags +faststart "$ENGLISH_ONLY_FILE"

# Its episodes are deleted while it plays.
long_season "Vanishing Series" 1 5 eng fra

# --- 9. A SAGA: three films that name it. In the order of their names they would be 2, 3, 1. -----
saga_film() {
    # saga_film TITLE YEAR SEASON_OF_THE_SAME_LANGUAGES
    local dir="$SAGA_ROOT/$1 ($2)"
    mkdir -p "$dir"
    log "fixture: $dir (a film of the saga)"
    ln -f "$LONG_SERIES_ROOT/Long Series/Season $3/Long Series S${3}E01.mp4" "$dir/$1 ($2).mp4"
    cat > "$dir/movie.nfo" <<XML
<?xml version="1.0" encoding="utf-8"?>
<movie>
  <title>$1</title>
  <year>$2</year>
  <premiered>$2-01-01</premiered>
  <set><name>Chase Collection</name></set>
</movie>
XML
}
saga_film "The Chase" 2014 01
saga_film "Another Chase" 2017 02
saga_film "Chase of the Toys" 2019 01

# --- BOOKS: one of each format that a reader of the web client opens. ----------------------------
mkdir -p "$BOOK_ROOT"
log "fixture: $BOOK_ROOT (books)"
for format in epub mobi azw3; do
    cp "tests/Tesserafin.Providers.Tests/Test Data/Books/tide.$format" "$BOOK_ROOT/Tide in $format.$format"
done
ffmpeg -hide_banner -loglevel error -y -f lavfi -i "testsrc2=size=600x900:rate=1:duration=12" "$BOOK_ROOT/page-%02d.jpg"
python3 - "$BOOK_ROOT" <<'PY'
import base64
import pathlib
import sys
import zipfile

books = pathlib.Path(sys.argv[1])
pages = sorted(books.glob("page-*.jpg"))
with zipfile.ZipFile(books / "Gulls.cbz", "w") as comic:
    for page in pages:
        comic.write(page, page.name)

paragraph = "<p>" + "The bell rang under the fog, too slow for a buoy. " * 12 + "</p>"
chapters = "".join(
    f"<section><title><p>Chapter {number}</p></title>{paragraph * 20}</section>" for number in range(1, 5)
)
cover = base64.b64encode(pages[0].read_bytes()).decode()
(books / "bell.fb2").write_text(
    '<?xml version="1.0" encoding="utf-8"?>'
    '<FictionBook xmlns="http://www.gribuser.ru/xml/fictionbook/2.0" xmlns:l="http://www.w3.org/1999/xlink">'
    "<description><title-info><genre>sf_history</genre>"
    "<author><first-name>In\u00e8s</first-name><last-name>Carrow</last-name></author>"
    "<book-title>The Slow Bell</book-title><annotation><p>A novel to turn the pages of.</p></annotation>"
    '<coverpage><image l:href="#cover.jpg"/></coverpage><lang>en</lang></title-info></description>'
    f'<body>{chapters}</body><binary id="cover.jpg" content-type="image/jpeg">{cover}</binary></FictionBook>',
    encoding="utf-8",
)

# A PDF by hand: its catalog, its pages, one font, and one line on each page.
count = len(pages)
objects = [
    "<< /Type /Catalog /Pages 2 0 R >>",
    f"<< /Type /Pages /Count {count} /Kids [{' '.join(f'{4 + 2 * page} 0 R' for page in range(count))}] >>",
    "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
]
for page in range(count):
    line = f"BT /F1 36 Tf 72 700 Td (Plan {page + 1} of the harbour) Tj ET"
    objects.append(
        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] "
        f"/Resources << /Font << /F1 3 0 R >> >> /Contents {5 + 2 * page} 0 R >>"
    )
    objects.append(f"<< /Length {len(line)} >>\nstream\n{line}\nendstream")
document = "%PDF-1.4\n"
places = []
for number, content in enumerate(objects, 1):
    places.append(len(document))
    document += f"{number} 0 obj\n{content}\nendobj\n"
table = len(document)
document += f"xref\n0 {len(objects) + 1}\n0000000000 65535 f \n"
document += "".join(f"{place:010d} 00000 n \n" for place in places)
document += f"trailer\n<< /Size {len(objects) + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF\n"
(books / "Harbour Plans.pdf").write_text(document, encoding="ascii")
PY
rm "$BOOK_ROOT"/page-*.jpg
# --- MUSIC: what an album says of itself is in the tags of its songs. -------------------------
album() {
    # album ARTIST TITLE GENRE
    local dir="$MUSIC_ROOT/$1/$2"
    mkdir -p "$dir"
    log "fixture: $dir (an album)"
    ffmpeg -hide_banner -loglevel error -y -f lavfi -i "sine=frequency=440:duration=5" \
        -metadata title="$2, the song" -metadata artist="$1" -metadata album_artist="$1" \
        -metadata album="$2" -metadata genre="$3" -metadata track=1 -c:a flac "$dir/01.flac"
}
album "The Probes" "First Album" Jazz
album "The Probes" "Second Album" Rock
album "Another Band" "Third Album" Jazz

# --- 11. PHOTOS: of all shapes, so that a wall of them has something to arrange. ------------------
mkdir -p "$PHOTO_ROOT/Summer"
log "fixture: $PHOTO_ROOT/Summer (photos)"
shapes=(1200x800 800x1200 1000x1000 1600x600)
for i in $(seq 1 24); do
    ffmpeg -hide_banner -loglevel error -y -f lavfi -i "testsrc2=size=${shapes[i % 4]}:rate=1" \
        -vf "hue=h=$((i * 15))" -frames:v 1 "$PHOTO_ROOT/Summer/$(printf 'Summer %02d.jpg' "$i")"
done

# ---------------------------------------------------------------------------
# network.xml: the server takes its port from there and ignores ASPNETCORE_URLS
# ---------------------------------------------------------------------------
cat > "$CONFIG_DIR/network.xml" <<XML
<?xml version="1.0" encoding="utf-8"?>
<NetworkConfiguration xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
  <InternalHttpPort>${PORT}</InternalHttpPort>
</NetworkConfiguration>
XML

# ---------------------------------------------------------------------------
# encoding.xml: software encoding, for the same result on every machine. Without
# it the server picks the graphics card of the host when it starts.
# ---------------------------------------------------------------------------
cat > "$CONFIG_DIR/encoding.xml" <<XML
<?xml version="1.0" encoding="utf-8"?>
<EncodingOptions xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
  <HardwareAccelerationType>none</HardwareAccelerationType>
  <EnableHardwareEncoding>false</EnableHardwareEncoding>
</EncodingOptions>
XML

# ---------------------------------------------------------------------------
# Boot
# ---------------------------------------------------------------------------
banner "Starting Tesserafin.Server on ${BASE_URL}"
log "data directory: $DATADIR"
log "web bundle:     $WEBDIR_ABS"
log "server log:     $LOG_FILE"

# The specs sign in more often per minute than the server allows one address (SignInRateLimit)
export TESSERAFIN_SignInRateLimit__PermitsPerWindow=100000
export TESSERAFIN_SignInRateLimit__PollingPermitsPerWindow=100000
# This server is not one to find from another device
export TESSERAFIN_AutoDiscovery=false
# A test that opens the server to the outside must not ask the real authority for a certificate.
export TESSERAFIN_CertificateAuthority="${TESSERAFIN_CertificateAuthority:-http://127.0.0.1:9/directory}"

dotnet "$SERVER_DLL" \
    --datadir "$DATADIR" \
    --configdir "$CONFIG_DIR" \
    --cachedir "$DATADIR/cache" \
    --logdir "$DATADIR/logs" \
    --webdir "$WEBDIR_ABS" \
    --nonetchange \
    >"$LOG_FILE" 2>&1 &
SERVER_PID=$!

# ---------------------------------------------------------------------------
# Readiness. /System/Info/Public would not do: the page shown while the server
# starts answers it too, on the same port, and answers 503 to everything else.
# ---------------------------------------------------------------------------
banner "Waiting for the real application to serve (not the startup placeholder)"
ready=0
for _ in $(seq 1 "$READY_TIMEOUT"); do
    if ! kill -0 "$SERVER_PID" 2>/dev/null; then
        echo "ERROR: server process exited before becoming ready. Last 40 log lines:" >&2
        tail -40 "$LOG_FILE" >&2 || true
        exit 1
    fi
    code="$(curl -s -o /dev/null -w '%{http_code}' --max-time 5 \
        -H "Authorization: ${AUTH_CLIENT}" "${BASE_URL}/Startup/User" 2>/dev/null || echo 000)"
    if [ "$code" = "200" ]; then
        ready=1
        break
    fi
    sleep 1
done
if [ "$ready" -ne 1 ]; then
    echo "ERROR: the real application did not start serving within ${READY_TIMEOUT}s (last /Startup/User status: ${code:-none})." >&2
    echo "       A persistent 503 means the startup placeholder never handed over." >&2
    tail -40 "$LOG_FILE" >&2 || true
    exit 1
fi
log "real application is serving on ${BASE_URL}"

# ---------------------------------------------------------------------------
# Seeding, through the public API only
# ---------------------------------------------------------------------------
banner "Seeding administrator '${E2E_USER}' and the five libraries"

api() {
    # api METHOD PATH [curl args...]
    local method="$1" path="$2"; shift 2
    local auth="$AUTH_CLIENT"
    if [ -n "$TOKEN" ]; then
        auth="${AUTH_CLIENT}, Token=\"${TOKEN}\""
    fi
    curl -fsS --max-time 30 -X "$method" "${BASE_URL}${path}" \
        -H "Authorization: ${auth}" "$@"
}

# GET /Startup/User initializes the user manager and creates the default user.
api GET /Startup/User >/dev/null
log "default user initialized"

# POST /Startup/User renames it and sets the password.
api POST /Startup/User \
    -H 'Content-Type: application/json' \
    -d "{\"Name\":$(json_string "$E2E_USER"),\"Password\":$(json_string "$E2E_PASSWORD")}" \
    >/dev/null
log "admin user configured: ${E2E_USER}"

# Mark the wizard complete so the normal auth path is the one under test.
api POST /Startup/Complete >/dev/null
log "startup wizard completed"

# Authenticate — this both proves the credentials the specs use actually work and
# yields the token needed to create the library.
AUTH_JSON="$(api POST /Users/AuthenticateByName \
    -H 'Content-Type: application/json' \
    -d "{\"Username\":$(json_string "$E2E_USER"),\"Pw\":$(json_string "$E2E_PASSWORD")}")"
TOKEN="$(printf '%s' "$AUTH_JSON" | python3 -c 'import json,sys; print(json.load(sys.stdin)["AccessToken"])')"
# From here on api() automatically authenticates with this token.
USER_ID="$(printf '%s' "$AUTH_JSON" | python3 -c 'import json,sys; print(json.load(sys.stdin)["User"]["Id"])')"
[ -n "$TOKEN" ] || { echo "ERROR: authentication returned no access token" >&2; exit 1; }
log "authenticated — userId=${USER_ID}"

add_library() {
    # add_library DISPLAY_NAME COLLECTION_TYPE MEDIA_PATH REFRESH(true|false)
    #
    # REFRESH scans every library, not only the new one, and a second scan cancels the first: only
    # the last call may ask for it.
    api POST "/Library/VirtualFolders?name=$(urlenc "$1")&collectionType=$2&paths=$(urlenc "$3")&refreshLibrary=$4" \
        -H 'Content-Type: application/json' \
        -d '{"LibraryOptions":{"CreatePreviews":false}}' \
        >/dev/null
    log "library '$1' (collectionType=$2, refreshLibrary=$4) created over $3"
}

add_library "Movies" movies "$MEDIA_DIR" false
add_library "Film Probes" "" "$FILM_ROOT" false
add_library "Series Probes" tvshows "$SERIES_ROOT" false
add_library "Series Marathon" tvshows "$LONG_SERIES_ROOT" false
add_library "Saga Probes" "" "$SAGA_ROOT" false
add_library "Book Probes" books "$BOOK_ROOT" false
add_library "Music Probes" music "$MUSIC_ROOT" false
add_library "Photo Probes" homevideos "$PHOTO_ROOT" false
add_library "Codec Probes" homevideos "$PROBE_DIR" true

# ---------------------------------------------------------------------------
# The scan runs in the background: wait for the libraries to appear
# ---------------------------------------------------------------------------
banner "Waiting for the library views to materialize in /UserViews"
views_ready=0
for _ in $(seq 1 "$READY_TIMEOUT"); do
    if ! kill -0 "$SERVER_PID" 2>/dev/null; then
        echo "ERROR: server exited while waiting for the library scan. Last 40 log lines:" >&2
        tail -40 "$LOG_FILE" >&2 || true
        exit 1
    fi
    VIEWS="$(curl -fsS --max-time 10 "${BASE_URL}/UserViews?userId=${USER_ID}" \
        -H "Authorization: ${AUTH_CLIENT}, Token=\"${TOKEN}\"" 2>/dev/null || true)"
    if [ -n "$VIEWS" ] && printf '%s' "$VIEWS" | python3 -c '
import json,sys
try:
    items = json.load(sys.stdin).get("Items", [])
except Exception:
    sys.exit(1)
types = [i.get("CollectionType") for i in items]
names = [i.get("Name") for i in items]
sys.exit(0 if types.count("movies") == 1 and "homevideos" in types and {"Film Probes", "Saga Probes", "Book Probes", "Music Probes", "Photo Probes"} <= set(names) and "tvshows" in types else 1)
' 2>/dev/null; then
        views_ready=1
        break
    fi
    sleep 1
done
if [ "$views_ready" -ne 1 ]; then
    echo "ERROR: /UserViews did not settle on exactly one movies view plus a homevideos view and the Film Probes and Saga Probes views within ${READY_TIMEOUT}s." >&2
    echo "Last /UserViews response: ${VIEWS:-<none>}" >&2
    tail -40 "$LOG_FILE" >&2 || true
    exit 1
fi
log "the library views are visible in /UserViews"

MOVIES_VIEW_ID="$(printf '%s' "$VIEWS" | python3 -c 'import json,sys; print(next(i["Id"] for i in json.load(sys.stdin)["Items"] if i.get("CollectionType") == "movies"))')"
PROBES_VIEW_ID="$(printf '%s' "$VIEWS" | python3 -c 'import json,sys; print(next(i["Id"] for i in json.load(sys.stdin)["Items"] if i.get("CollectionType") == "homevideos"))')"
SAGA_VIEW_ID="$(printf '%s' "$VIEWS" | python3 -c 'import json,sys; print(next(i["Id"] for i in json.load(sys.stdin)["Items"] if i.get("Name") == "Saga Probes"))')"
FILMS_VIEW_ID="$(printf '%s' "$VIEWS" | python3 -c 'import json,sys; print(next(i["Id"] for i in json.load(sys.stdin)["Items"] if i.get("Name") == "Film Probes"))')"

# ---------------------------------------------------------------------------
# Check that the server read the fixtures as they were made. Otherwise a playback
# case could be missing behind a server that looks ready.
# ---------------------------------------------------------------------------
banner "Verifying every fixture indexed with the codecs it was built with"
fetch_items() {
    # fetch_items PARENT_ID — echoes the /Items body, or nothing on any transport/HTTP error.
    curl -fsS --max-time 15 \
        "${BASE_URL}/Items?userId=${USER_ID}&parentId=$1&recursive=true&fields=MediaStreams,MediaSources,Path" \
        -H "Authorization: ${AUTH_CLIENT}, Token=\"${TOKEN}\"" 2>/dev/null || true
}
items_verified=0
# The last iteration's real reasons, so the failure message explains what was actually wrong
# instead of re-parsing a possibly-empty response after the fact.
CHECK_REPORT="<the fixture check never produced a result>"
for _ in $(seq 1 "$READY_TIMEOUT"); do
    if ! kill -0 "$SERVER_PID" 2>/dev/null; then
        echo "ERROR: server exited while verifying fixtures. Last 40 log lines:" >&2
        tail -40 "$LOG_FILE" >&2 || true
        exit 1
    fi
    ITEMS_MOVIES="$(fetch_items "$MOVIES_VIEW_ID")"
    ITEMS_PROBES="$(fetch_items "$PROBES_VIEW_ID")"
    ITEMS_FILMS="$(fetch_items "$FILMS_VIEW_ID")"
    # A tvshows view answers a recursive parentId listing with nothing; the episodes are read by
    # type instead (no other library holds an episode).
    ITEMS_SERIES="$(curl -fsS --max-time 15 \
        "${BASE_URL}/Items?userId=${USER_ID}&recursive=true&includeItemTypes=Episode&fields=MediaStreams,MediaSources,Path" \
        -H "Authorization: ${AUTH_CLIENT}, Token=\"${TOKEN}\"" 2>/dev/null || true)"
    if [ -z "$ITEMS_MOVIES" ] || [ -z "$ITEMS_PROBES" ] || [ -z "$ITEMS_FILMS" ] || [ -z "$ITEMS_SERIES" ]; then
        CHECK_REPORT="  /Items returned nothing (movies body: ${#ITEMS_MOVIES} bytes, probes body: ${#ITEMS_PROBES} bytes, films body: ${#ITEMS_FILMS} bytes) — curl failed or the server answered non-2xx"
        sleep 1
        continue
    fi
    # The scan makes the saga once it knows the films.
    SAGA_FILM_ID="$(fetch_items "$SAGA_VIEW_ID" | python3 -c 'import json,sys; print(next((i["Id"] for i in json.load(sys.stdin)["Items"] if i.get("Type") == "Movie"), ""))' 2>/dev/null || true)"
    SAGA="$(curl -fsS --max-time 15 "${BASE_URL}/Movies/${SAGA_FILM_ID:-none}/Saga" \
        -H "Authorization: ${AUTH_CLIENT}, Token=\"${TOKEN}\"" 2>/dev/null || true)"
    # In a file: Linux refuses a variable over 128 KiB, and there are more than a hundred episodes.
    printf '%s' "$ITEMS_SERIES" >"$DATADIR/episodes.json"
    if CHECK_REPORT="$(TESSERAFIN_ITEMS_MOVIES="$ITEMS_MOVIES" TESSERAFIN_ITEMS_PROBES="$ITEMS_PROBES" TESSERAFIN_ITEMS_FILMS="$ITEMS_FILMS" TESSERAFIN_SAGA="${SAGA:-null}" EPISODES_FILE="$DATADIR/episodes.json" python3 -c '
import json, os, sys

def load(var):
    try:
        return json.loads(os.environ[var]).get("Items", [])
    except Exception:
        sys.exit(1)

movies = [i for i in load("TESSERAFIN_ITEMS_MOVIES") if i.get("Type") == "Movie"]
probes = [i for i in load("TESSERAFIN_ITEMS_PROBES") if i.get("Type") in ("Video", "Movie")]
films = [i for i in load("TESSERAFIN_ITEMS_FILMS") if i.get("Type") in ("Video", "Movie")]
with open(os.environ["EPISODES_FILE"]) as answer:
    every_episode = [i for i in json.load(answer).get("Items", []) if i.get("Type") in ("Video", "Movie", "Episode")]
episodes = [i for i in every_episode if (i.get("Name") or "").startswith("Probe Series")]
long_series = [i for i in every_episode if (i.get("Name") or "").startswith("Long Series")]
vanishing_series = [i for i in every_episode if (i.get("Name") or "").startswith("Vanishing Series")]

problems = []

# tests/e2e/library.spec.ts of the web client counts them.
if len(movies) != 2:
    problems.append("movies library holds %d items, expected exactly 2 (names: %s)"
                    % (len(movies), [i.get("Name") for i in movies]))

# Without an online metadata provider the name keeps its year: "Smoke Test Movie (2020)".
def find(items, name):
    return next((i for i in items if (i.get("Name") or "").startswith(name)), None)

def codecs(item, stream_type):
    return [ (s.get("Codec") or "").lower()
             for s in item.get("MediaStreams", []) or []
             if s.get("Type") == stream_type ]

def containers(item):
    return [ (m.get("Container") or "").lower() for m in item.get("MediaSources", []) or [] ]

def check(items, name, want_video, want_audio, want_container):
    item = find(items, name)
    if item is None:
        problems.append("item %r did not materialize (present: %s)"
                        % (name, [i.get("Name") for i in items]))
        return None
    v, a, c = codecs(item, "Video"), codecs(item, "Audio"), containers(item)
    if want_video not in v:
        problems.append("%r video codecs %s do not include %r" % (name, v, want_video))
    if want_audio not in a:
        problems.append("%r audio codecs %s do not include %r" % (name, a, want_audio))
    if not any(want_container in c_ for c_ in c):
        problems.append("%r containers %s do not include %r" % (name, c, want_container))
    return item

smoke = check(movies, "Smoke Test Movie", "h264", "aac", "mp4")
check(movies, "Transcode Probe", "mpeg4", "ac3", "mp4")
probe = check(probes, "Remux Probe", "h264", "aac", "ts")
if probe is not None and probe.get("Type") != "Video":
    problems.append("Remux Probe resolved as %r, expected a Video" % probe.get("Type"))

film = check(films, "Container Film", "h264", "aac", "ts")
dubbed = check(films, "Dubbed Film", "h264", "ac3", "mkv")
if len(films) != 2:
    problems.append("film probes library holds %d items, expected exactly 2 (names: %s)"
                    % (len(films), [i.get("Name") for i in films]))
if dubbed is not None:
    if dubbed.get("Type") != "Movie":
        problems.append("Dubbed Film resolved as %r, expected a Movie" % dubbed.get("Type"))
    audio = [s for s in dubbed.get("MediaStreams", []) or [] if s.get("Type") == "Audio"]
    # The server normalises the bibliographic "fre" to the terminology code "fra".
    if sorted((s.get("Language") or "").replace("fre", "fra") for s in audio) != ["eng", "fra"]:
        problems.append("Dubbed Film audio tracks are %s, expected one French and one English"
                        % [(s.get("Index"), s.get("Language"), s.get("Codec")) for s in audio])
if film is not None:
    if film.get("Type") != "Movie":
        problems.append("Container Film resolved as %r, expected a Movie" % film.get("Type"))
    if not any(s.get("Type") == "Subtitle" and s.get("IsExternal") and (s.get("Codec") or "").lower() == "subrip"
               for s in film.get("MediaStreams", []) or []):
        problems.append("Container Film has no external subrip subtitle stream")

episode1 = check(episodes, "Probe Series S01E01", "h264", "ac3", "mkv")
episode2 = check(episodes, "Probe Series S01E02", "h264", "aac", "ts")
if len(episodes) != 2:
    problems.append("series probes library holds %d videos, expected exactly 2 episodes (names: %s)"
                    % (len(episodes), [(i.get("Name"), i.get("Type")) for i in episodes]))
for label, episode, number in (("S01E01", episode1, 1), ("S01E02", episode2, 2)):
    if episode is None:
        continue
    if episode.get("Type") != "Episode":
        problems.append("%s resolved as %r, expected an Episode" % (label, episode.get("Type")))
    elif episode.get("IndexNumber") != number or episode.get("ParentIndexNumber") != 1:
        problems.append("%s numbered S%sE%s, expected S1E%d"
                        % (label, episode.get("ParentIndexNumber"), episode.get("IndexNumber"), number))

def languages(item):
    return [s.get("Language") for s in item.get("MediaStreams", []) or [] if s.get("Type") == "Audio"]


def expected_languages(item):
    place = (item.get("ParentIndexNumber"), item.get("IndexNumber"))
    return ["eng"] if place == (2, 4) else {1: ["eng", "fra"], 2: ["fra", "eng"]}.get(place[0])


numbers = sorted((i.get("ParentIndexNumber"), i.get("IndexNumber")) for i in long_series
                 if i.get("IndexNumber") and languages(i) == expected_languages(i))
if numbers != [(1, n) for n in range(1, 106)] + [(2, n) for n in range(1, 6)]:
    problems.append("Long Series holds %d numbered episodes with their languages in order, expected 110 (of %d)"
                    % (len(numbers), len(long_series)))
unknown = [i.get("Name") for i in every_episode if i not in episodes + long_series + vanishing_series]
if unknown:
    problems.append("the episodes %s belong to no series of this rig" % unknown)
if len(vanishing_series) != 5:
    problems.append("Vanishing Series holds %d episodes, expected 5" % len(vanishing_series))
saga = json.loads(os.environ["TESSERAFIN_SAGA"]) or {}
if [i.get("Name") for i in saga.get("Films", [])] != ["The Chase", "Another Chase", "Chase of the Toys"]:
    problems.append("Chase Collection is not the saga of three films in the order of their years (got: %r)"
                    % [i.get("Name") for i in saga.get("Films", [])])

if smoke is not None:
    ext = [ s for s in smoke.get("MediaStreams", []) or []
            if s.get("Type") == "Subtitle" and s.get("IsExternal") ]
    if not ext:
        problems.append("Smoke Test Movie has no external subtitle stream (streams: %s)"
                        % [(s.get("Type"), s.get("Codec"), s.get("IsExternal"))
                           for s in smoke.get("MediaStreams", []) or []])
    elif not any((s.get("Codec") or "").lower() == "subrip" for s in ext):
        problems.append("Smoke Test Movie external subtitle codecs %s do not include \"subrip\""
                        % [s.get("Codec") for s in ext])

if problems:
    for p in problems:
        print("  not yet satisfied: %s" % p)
    sys.exit(1)

print("  movies library: %s" % sorted(i.get("Name") for i in movies))
print("  probes library: %s" % sorted(i.get("Name") for i in probes))
print("  film probes library: %s" % sorted(i.get("Name") for i in films))
print("  series probes library: %s" % sorted(i.get("Name") for i in episodes))
' 2>&1)"; then
        items_verified=1
        break
    fi
    sleep 1
done
if [ "$items_verified" -ne 1 ]; then
    echo "ERROR: fixtures did not materialize as expected within ${READY_TIMEOUT}s." >&2
    echo "Reasons reported by the final attempt:" >&2
    printf '%s\n' "$CHECK_REPORT" >&2
    echo "Everything the server did return:" >&2
    EMPTY_JSON='{}'
    TESSERAFIN_ITEMS_MOVIES="${ITEMS_MOVIES:-$EMPTY_JSON}" TESSERAFIN_ITEMS_PROBES="${ITEMS_PROBES:-$EMPTY_JSON}" python3 -c '
import json, os, sys
for var in ("TESSERAFIN_ITEMS_MOVIES", "TESSERAFIN_ITEMS_PROBES"):
    print("== %s ==" % var, file=sys.stderr)
    try:
        for i in json.loads(os.environ[var]).get("Items", []):
            print("  %s [%s] path=%s" % (i.get("Name"), i.get("Type"), i.get("Path")), file=sys.stderr)
            for s in i.get("MediaStreams", []) or []:
                print("      stream type=%s codec=%s external=%s"
                      % (s.get("Type"), s.get("Codec"), s.get("IsExternal")), file=sys.stderr)
            for m in i.get("MediaSources", []) or []:
                print("      source container=%s" % m.get("Container"), file=sys.stderr)
    except Exception as exc:
        print("  <unparseable: %s>" % exc, file=sys.stderr)
' >&2 || true
    tail -40 "$LOG_FILE" >&2 || true
    exit 1
fi
printf '%s\n' "$CHECK_REPORT"
log "every fixture verified against the running server"

# ---------------------------------------------------------------------------
# Restricted user: may see "Movies" and nothing else, so that the specs can check
# what the server answers about a library that exists but is withheld.
# ---------------------------------------------------------------------------
banner "Seeding restricted user '${RESTRICTED_USER}' (Movies only, Codec Probes withheld)"

RESTRICTED_JSON="$(api POST /Users/New \
    -H 'Content-Type: application/json' \
    -d "{\"Name\":$(json_string "$RESTRICTED_USER"),\"Password\":$(json_string "$RESTRICTED_PASSWORD")}")"
RESTRICTED_ID="$(printf '%s' "$RESTRICTED_JSON" | python3 -c 'import json,sys; print(json.load(sys.stdin)["Id"])')"
[ -n "$RESTRICTED_ID" ] || { echo "ERROR: /Users/New returned no user id" >&2; exit 1; }
log "restricted user created — userId=${RESTRICTED_ID}"

# The policy is replaced as a whole: start from the current one.
RESTRICTED_POLICY="$(api GET "/Users/${RESTRICTED_ID}" \
    | TESSERAFIN_MOVIES_VIEW_ID="$MOVIES_VIEW_ID" python3 -c '
import json, os, sys
policy = json.load(sys.stdin)["Policy"]
policy["IsAdministrator"] = False
policy["EnableAllFolders"] = False
policy["EnabledFolders"] = [os.environ["TESSERAFIN_MOVIES_VIEW_ID"]]
print(json.dumps(policy))')"
api POST "/Users/${RESTRICTED_ID}/Policy" \
    -H 'Content-Type: application/json' \
    -d "$RESTRICTED_POLICY" >/dev/null
log "restricted policy applied: EnableAllFolders=false, EnabledFolders=[${MOVIES_VIEW_ID}]"

RESTRICTED_AUTH="$(api POST /Users/AuthenticateByName \
    -H 'Content-Type: application/json' \
    -d "{\"Username\":$(json_string "$RESTRICTED_USER"),\"Pw\":$(json_string "$RESTRICTED_PASSWORD")}")"
RESTRICTED_TOKEN="$(printf '%s' "$RESTRICTED_AUTH" | python3 -c 'import json,sys; print(json.load(sys.stdin)["AccessToken"])')"
[ -n "$RESTRICTED_TOKEN" ] || { echo "ERROR: restricted user authentication returned no access token" >&2; exit 1; }

restricted_ok=0
for _ in $(seq 1 30); do
    RVIEWS="$(curl -fsS --max-time 10 "${BASE_URL}/UserViews?userId=${RESTRICTED_ID}" \
        -H "Authorization: ${AUTH_CLIENT}, Token=\"${RESTRICTED_TOKEN}\"" 2>/dev/null || true)"
    if [ -n "$RVIEWS" ] && printf '%s' "$RVIEWS" | python3 -c '
import json,sys
items = json.load(sys.stdin).get("Items", [])
types = [i.get("CollectionType") for i in items]
names = [i.get("Name") for i in items]
sys.exit(0 if types.count("movies") == 1 and "homevideos" not in types and "Film Probes" not in names and "tvshows" not in types else 1)
' 2>/dev/null; then
        restricted_ok=1
        break
    fi
    sleep 1
done
if [ "$restricted_ok" -ne 1 ]; then
    echo "ERROR: the restricted user still sees the wrong views. Last /UserViews: ${RVIEWS:-<none>}" >&2
    exit 1
fi
log "restricted /UserViews: movies visible, homevideos and Film Probes absent — fixture contract holds"

# ---------------------------------------------------------------------------
# Ready
# ---------------------------------------------------------------------------
banner "READY"
cat <<EOF
Base URL:  ${BASE_URL}
User:      ${E2E_USER}
Password:  ${E2E_PASSWORD}
Data dir:  ${DATADIR}
Web bundle:${WEBDIR_ABS}
Server log:${LOG_FILE}

Point the Playwright specs of the web client at it with:

  export TESSERAFIN_E2E_BASE_URL='${BASE_URL}'
  export TESSERAFIN_E2E_USER='${E2E_USER}'
  export TESSERAFIN_E2E_PASSWORD='${E2E_PASSWORD}'
  export TESSERAFIN_E2E_RESTRICTED_USER='${RESTRICTED_USER}'
  export TESSERAFIN_E2E_RESTRICTED_PASSWORD='${RESTRICTED_PASSWORD}'
  export TESSERAFIN_E2E_RESTRICTED_LIBRARY_ID='${PROBES_VIEW_ID}'
  cd <tesserafin-web> && npx playwright test
EOF

export TESSERAFIN_E2E_BASE_URL="$BASE_URL"
export TESSERAFIN_E2E_USER="$E2E_USER"
export TESSERAFIN_E2E_PASSWORD="$E2E_PASSWORD"
export TESSERAFIN_E2E_RESTRICTED_USER="$RESTRICTED_USER"
export TESSERAFIN_E2E_RESTRICTED_PASSWORD="$RESTRICTED_PASSWORD"
# The library withheld from the restricted user
export TESSERAFIN_E2E_RESTRICTED_LIBRARY_ID="$PROBES_VIEW_ID"

if [ -n "$EXEC_CMD" ]; then
    banner "Running: ${EXEC_CMD}"
    set +e
    bash -c "$EXEC_CMD"
    EXEC_STATUS=$?
    set -e
    banner "Command exited with status ${EXEC_STATUS}"
    exit "$EXEC_STATUS"
fi

banner "Server is up — press Ctrl-C to stop and clean up"
# `wait` would swallow the INT trap until the child exits; poll instead so Ctrl-C
# is handled promptly and cleanup always runs.
while kill -0 "$SERVER_PID" 2>/dev/null; do
    sleep 1
done
echo "ERROR: server process exited unexpectedly. Last 40 log lines:" >&2
tail -40 "$LOG_FILE" >&2 || true
exit 1
