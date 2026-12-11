#!/usr/bin/env python3
"""Generate labelled original audio and measure the intro probe against it."""

import argparse
import json
import math
import random
import resource
import subprocess
import sys
import tempfile
import time
import wave
from array import array
from dataclasses import dataclass
from pathlib import Path

from intro_probe import analyze


RATE = 11_025
THEME_SECONDS = 17


@dataclass(frozen=True)
class Case:
    name: str
    clips: tuple[tuple[int, float], ...]
    status: str
    expected_spans: tuple[tuple[float, float], ...] = ()
    gain: float = 1.0
    reencode: bool = False
    recap_only: bool = False


def synthesize(seed, duration):
    """Deterministic original pitched chords, or room silence for seed 0."""
    length = round(duration * RATE)
    if not seed:
        return array("h", [0]) * length

    randomizer = random.Random(seed)
    sound = array("h")
    while len(sound) < length:
        count = min(randomizer.randrange(RATE // 5, RATE), length - len(sound))
        frequencies = [110 * 2 ** (randomizer.randrange(37) / 12) for _ in range(3)]
        envelope = max(round(RATE * 0.02), 1)
        for index in range(count):
            fade = min(index / envelope, (count - index - 1) / envelope, 1)
            phase = math.tau * index / RATE
            sample = sum(math.sin(phase * frequency) for frequency in frequencies)
            sound.append(round(sample * fade * 3900))
    return sound


def write_case(root, case, ffmpeg):
    samples = array("h")
    for seed, duration in case.clips:
        samples.extend(synthesize(seed, duration))
    if case.gain != 1:
        samples = array("h", (round(value * case.gain) for value in samples))
    if sys.byteorder == "big":
        samples.byteswap()
    path = root / f"{case.name}.wav"
    with wave.open(str(path), "wb") as stream:
        stream.setparams((1, 2, RATE, 0, "NONE", "not compressed"))
        stream.writeframes(samples.tobytes())
    if not case.reencode:
        return path
    encoded = path.with_suffix(".m4a")
    subprocess.run(
        [ffmpeg, "-nostdin", "-v", "error", "-i", str(path), "-c:a", "aac", "-b:a", "48k", str(encoded)],
        check=True,
        timeout=30,
    )
    return encoded


def opening(name, track, start, background, duration=THEME_SECONDS, *, gain=1.0, reencode=False):
    return Case(
        name, ((background, start), (track, duration), (background + 100, 14)),
        "candidate", ((start, start + duration),), gain, reencode
    )


def ambiguous_opening(number, start, gap):
    recap_start = start + 14 + gap
    return Case(
        f"intro-plus-recurring-recap-{number:02}",
        ((20 + number, start), (6, 14), (120 + number, gap), (1, 17), (220 + number, 8)),
        "ambiguous",
        ((start, start + 14), (recap_start, recap_start + 17)),
    )


def corpus():
    return [
        opening("s01-ordinary-cold-open", 1, 9.26, 11),
        opening("s01-ordinary-no-cold-open", 1, 0, 12, gain=0.4),
        opening("s02-ordinary-edited", 1, 17.73, 13, duration=14, reencode=True),
        opening("s02-replacement-01", 2, 4.67, 14),
        opening("s02-replacement-02", 2, 7.31, 15, gain=0.65),
        opening("s02-replacement-03", 2, 12.35, 16, reencode=True),
        opening("s02-special-01", 3, 5.94, 17),
        opening("s02-special-02", 3, 10.1, 18),
        opening("s02-special-03", 3, 13.42, 19, reencode=True),
        Case("no-recurring-intro", ((21, 12), (1, 2.5), (121, 18)), "unresolved"),
        Case("unique-intro", ((22, 7), (4, 17), (122, 18)), "unresolved"),
        Case("silence", ((0, 38),), "unresolved"),
        ambiguous_opening(1, 3, 7),
        ambiguous_opening(2, 4.4, 9.5),
        ambiguous_opening(3, 6, 12),
        Case("recurring-recap-without-intro", ((27, 8), (6, 14), (127, 21)),
             "candidate", ((8, 22),), recap_only=True),
    ]


def compare_audio_tracks(root, original_paths, ffmpeg):
    paths = []
    for index, original in enumerate(original_paths):
        # The second track represents a version whose score has been replaced.
        replacement = Case(f"replacement-track-{index}", ((300 + index, 48),), "unresolved")
        other = write_case(root, replacement, ffmpeg)
        combined = root / f"multi-track-{index}.mka"
        subprocess.run(
            [
                ffmpeg, "-nostdin", "-v", "error", "-i", str(original), "-i", str(other),
                "-map", "0:a:0", "-map", "1:a:0", "-c:a", "flac", str(combined),
            ],
            check=True,
            timeout=30,
        )
        paths.append(combined)

    return [
        [episode["status"] for episode in analyze(paths, track, ffmpeg)["episodes"]]
        for track in range(2)
    ]


def cpu_time():
    usage = (resource.getrusage(kind) for kind in (resource.RUSAGE_SELF, resource.RUSAGE_CHILDREN))
    return sum(entry.ru_utime + entry.ru_stime for entry in usage)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--ffmpeg", default="ffmpeg")
    parser.add_argument("--verify", action="store_true", help="Fail if the labelled cases regress")
    options = parser.parse_args()
    cases = corpus()
    with tempfile.TemporaryDirectory(prefix="tesserafin-segment-proof-") as directory:
        root = Path(directory)
        paths = [write_case(root, case, options.ffmpeg) for case in cases]
        start = time.monotonic()
        before = cpu_time()
        result = analyze(paths, ffmpeg=options.ffmpeg)
        cpu = cpu_time() - before
        wall = time.monotonic() - start
        tracks = compare_audio_tracks(root, paths[:3], options.ffmpeg)
    usage = resource.getrusage(resource.RUSAGE_SELF)
    children = resource.getrusage(resource.RUSAGE_CHILDREN)
    matches = []
    errors = []
    for case, episode in zip(cases, result["episodes"]):
        boundaries = []
        for (start, end), span in zip(case.expected_spans, episode["spans"]):
            error = [
                round(span["start_seconds"] - start, 3),
                round(span["end_seconds"] - end, 3),
            ]
            boundaries.append(error)
            errors.extend(abs(offset) for offset in error)
        matches.append({
            "case": case.name,
            "expected": case.status,
            "actual": episode["status"],
            "recap_only": case.recap_only,
            "expected_span_count": len(case.expected_spans),
            "boundary_errors_seconds": boundaries,
            "spans": episode["spans"],
        })
    maximum_error = max(errors, default=None)
    print(json.dumps({
        "analyzer": result["analyzer"],
        "chromaprint": result["chromaprint_version"],
        "wall_seconds": round(wall, 2),
        "cpu_seconds": round(cpu, 2),
        "process_peak_rss_kib": usage.ru_maxrss,
        "child_peak_rss_kib": children.ru_maxrss,
        "max_absolute_boundary_error_seconds": maximum_error,
        "audio_tracks": tracks,
        "recap_only_candidates": [
            match["case"] for match in matches
            if match["recap_only"] and match["actual"] == "candidate"
        ],
        "cases": matches,
    }, indent=2))
    if options.verify:
        if any(
            match["expected"] != match["actual"]
            or match["expected_span_count"] != len(match["spans"])
            for match in matches
        ):
            return 1
        if maximum_error is None or maximum_error > 3:
            return 1
        if tracks != [["candidate"] * 3, ["unresolved"] * 3]:
            return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
