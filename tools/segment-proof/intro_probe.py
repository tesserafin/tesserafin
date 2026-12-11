#!/usr/bin/env python3
"""Measure recurring opening audio and report candidate spans for review."""

import argparse
import ctypes
import ctypes.util
import itertools
import json
import math
import subprocess
import sys
from array import array
from dataclasses import dataclass
from pathlib import Path


ANALYZER = "opening-audio-v1"
ALGORITHM = 1  # Chromaprint TEST2: preserves leading silence and the file timeline.
WINDOW_SECONDS = 90
MAX_FILES = 16
MIN_SECONDS = 8
MIN_PEERS = 2
MAX_MEAN_BIT_ERRORS = 7
DISTANCE_WINDOW_SECONDS = 1


@dataclass(frozen=True)
class Fingerprint:
    words: tuple[int, ...]
    duration: float
    step: float
    delay: float


def load_chromaprint():
    name = ctypes.util.find_library("chromaprint")
    if name is None:
        raise RuntimeError("Install the Chromaprint shared library (libchromaprint).")

    library = ctypes.CDLL(name)
    integer = ctypes.c_int
    pointer = ctypes.c_void_p
    raw = ctypes.POINTER(ctypes.c_uint32)
    functions = {
        "new": ([integer], pointer),
        "free": ([pointer], None),
        "dealloc": ([pointer], None),
        "get_version": ([], ctypes.c_char_p),
        "get_sample_rate": ([pointer], integer),
        "get_item_duration": ([pointer], integer),
        "get_delay": ([pointer], integer),
        "start": ([pointer, integer, integer], integer),
        "feed": ([pointer, ctypes.POINTER(ctypes.c_int16), integer], integer),
        "finish": ([pointer], integer),
        "get_raw_fingerprint": ([pointer, ctypes.POINTER(raw), ctypes.POINTER(integer)], integer),
    }
    for name, (arguments, result) in functions.items():
        function = getattr(library, f"chromaprint_{name}")
        function.argtypes = arguments
        function.restype = result
    return library


def read_fingerprint(library, path, track, ffmpeg):
    context = library.chromaprint_new(ALGORITHM)
    if not context:
        raise RuntimeError("Could not initialise Chromaprint.")

    try:
        rate = library.chromaprint_get_sample_rate(context)
        step = library.chromaprint_get_item_duration(context) / rate
        delay = library.chromaprint_get_delay(context) / rate
        result = subprocess.run(
            [
                ffmpeg, "-nostdin", "-v", "error", "-protocol_whitelist", "file,pipe",
                "-filter_threads", "1", "-threads", "1", "-i", str(path), "-map", f"0:a:{track}",
                "-t", str(WINDOW_SECONDS), "-ac", "1", "-ar", str(rate),
                "-f", "s16le", "pipe:1",
            ],
            capture_output=True,
            check=True,
            timeout=30,
        )
        samples = array("h")
        samples.frombytes(result.stdout)
        if sys.byteorder == "big":
            samples.byteswap()
        if not samples:
            return Fingerprint((), 0, step, delay)

        buffer = (ctypes.c_int16 * len(samples)).from_buffer(samples)
        if not (
            library.chromaprint_start(context, rate, 1)
            and library.chromaprint_feed(context, buffer, len(samples))
            and library.chromaprint_finish(context)
        ):
            raise RuntimeError("Chromaprint could not process the decoded audio.")

        words = ctypes.POINTER(ctypes.c_uint32)()
        count = ctypes.c_int()
        if not library.chromaprint_get_raw_fingerprint(context, ctypes.byref(words), ctypes.byref(count)):
            raise RuntimeError("Chromaprint could not return a fingerprint.")
        try:
            return Fingerprint(tuple(words[:count.value]), len(samples) / rate, step, delay)
        finally:
            library.chromaprint_dealloc(words)
    finally:
        library.chromaprint_free(context)


def runs(flags):
    start = None
    for index, flag in enumerate(itertools.chain(flags, (False,))):
        if flag and start is None:
            start = index
        elif not flag and start is not None:
            yield start, index
            start = None


def matching_spans(left, right, minimum, smoothing):
    """Align the same recurring audio at different positions in the two files."""
    for shift in range(minimum - len(left), len(right) - minimum + 1):
        left_start = max(-shift, 0)
        right_start = max(shift, 0)
        count = min(len(left) - left_start, len(right) - right_start)
        distances = [
            (left[left_start + index] ^ right[right_start + index]).bit_count()
            for index in range(count)
        ]
        total = sum(distances[:smoothing])
        good = []
        for outgoing, incoming in zip(distances, distances[smoothing:] + [0]):
            good.append(total <= MAX_MEAN_BIT_ERRORS * smoothing)
            total += incoming - outgoing
        for start, end in runs(good):
            if end - start < minimum:
                continue
            start += smoothing // 2
            end += smoothing // 2
            # Constant sound or silence also matches well. Require changing fingerprints.
            if len(set(left[left_start + start:left_start + end])) < minimum // 3:
                continue
            if len(set(right[right_start + start:right_start + end])) < minimum // 3:
                continue
            yield (left_start + start, left_start + end), (right_start + start, right_start + end)


def candidates(fingerprints):
    """Each position must be corroborated by two distinct other episodes."""
    votes = [{} for _ in fingerprints]
    for (left_index, left), (right_index, right) in itertools.combinations(enumerate(fingerprints), 2):
        minimum = math.ceil(MIN_SECONDS / left.step)
        if min(len(left.words), len(right.words)) < minimum:
            continue
        smoothing = max(round(DISTANCE_WINDOW_SECONDS / left.step), 1)
        for (start, end), (peer_start, peer_end) in matching_spans(left.words, right.words, minimum, smoothing):
            votes[left_index].setdefault(right_index, set()).update(range(start, end))
            votes[right_index].setdefault(left_index, set()).update(range(peer_start, peer_end))

    result = []
    for fingerprint, peers in zip(fingerprints, votes):
        active = []
        for index in range(len(fingerprint.words)):
            active.append(sum(index in positions for positions in peers.values()) >= MIN_PEERS)
        spans = []
        for start, end in runs(active):
            if (end - start) * fingerprint.step < MIN_SECONDS:
                continue
            agreeing = [
                peer for peer, positions in sorted(peers.items())
                if (end - start) * 0.8 <= sum(index in positions for index in range(start, end))
            ]
            if len(agreeing) < MIN_PEERS:
                continue
            # Approximate timestamps use the midpoint of each fingerprint window.
            offset = fingerprint.delay / 2
            spans.append({
                "start_seconds": round(start * fingerprint.step + offset, 3),
                "end_seconds": round(min(end * fingerprint.step + offset, fingerprint.duration), 3),
                "peer_indexes": agreeing,
            })
        result.append(spans)
    return result


def analyze(paths, track=0, ffmpeg="ffmpeg"):
    if not MIN_PEERS + 1 <= len(paths) <= MAX_FILES:
        raise ValueError(f"Supply {MIN_PEERS + 1}–{MAX_FILES} episodes from the same series.")
    paths = [path.resolve(strict=True) for path in paths]
    if any(not path.is_file() for path in paths):
        raise ValueError("Every input must be a regular local file.")
    identities = [(stat.st_dev, stat.st_ino) for stat in (path.stat() for path in paths)]
    if len(set(identities)) != len(paths):
        raise ValueError("Supply each episode file only once.")

    library = load_chromaprint()
    fingerprints = [read_fingerprint(library, path, track, ffmpeg) for path in paths]
    spans = candidates(fingerprints)
    return {
        "analyzer": ANALYZER,
        "chromaprint_version": library.chromaprint_get_version().decode(),
        "audio_track": track,
        "window_seconds": WINDOW_SECONDS,
        "min_peers": MIN_PEERS,
        "min_span_seconds": MIN_SECONDS,
        "max_mean_bit_errors": MAX_MEAN_BIT_ERRORS,
        "episodes": [
            {
                "file": str(path),
                "status": "candidate" if len(matches) == 1 else "ambiguous" if matches else "unresolved",
                "spans": matches,
            }
            for path, matches in zip(paths, spans)
        ],
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("episodes", nargs="+", type=Path)
    parser.add_argument("--audio-track", type=int, default=0, help="Zero-based audio stream ordinal")
    parser.add_argument("--ffmpeg", default="ffmpeg", help="Path to the FFmpeg binary")
    arguments = parser.parse_args()
    if arguments.audio_track < 0:
        parser.error("--audio-track must be non-negative.")
    try:
        result = analyze(arguments.episodes, arguments.audio_track, arguments.ffmpeg)
    except subprocess.CalledProcessError as error:
        parser.error(error.stderr.decode(errors="replace").strip())
    except (OSError, RuntimeError, ValueError, subprocess.TimeoutExpired) as error:
        parser.error(str(error))
    print(json.dumps(result, indent=2))


if __name__ == "__main__":
    main()
