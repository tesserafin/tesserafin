# Episode opening audio proof

This prototype for [#393](https://github.com/tesserafin/tesserafin/issues/393) finds audio passages that recur across openings of a series. Use the JSON report to review approximate segment boundaries and the files that corroborate each match. It runs from the command line and writes its report to stdout. The server's existing chapter-based intros continue to come from the media segment API.

## Run locally

Use Python 3.10 or later, FFmpeg and the Chromaprint shared library (for example, the `libchromaprint1` package on Debian or Ubuntu). The prototype calls the library directly and uses FFmpeg for PCM decoding, so FFmpeg's Chromaprint muxer is optional.

```sh
python3 tools/segment-proof/intro_probe.py episode-01.mkv episode-02.mkv episode-03.mkv
python3 tools/segment-proof/intro_probe.py --audio-track 1 episode-01.mkv episode-02.mkv episode-03.mkv
python3 tools/segment-proof/benchmark.py --verify
```

Supply three to sixteen distinct episodes of one series, one file per episode. Audio track ordinals start at zero. Select the track explicitly when editions differ. The tool decodes up to the first 90 seconds of each selected track, processes one file at a time, and gives each decoder invocation 30 seconds.

A passage needs eight seconds of changing fingerprints and support from at least two other files. The matcher aligns passages at different offsets, so a cold open can move the same theme. It reports `candidate` for one corroborated passage, `ambiguous` for multiple passages, and `unresolved` when evidence falls below those thresholds. `peer_indexes` refers to positions in the zero-based episode list. The timestamps are approximate positions from the start of the decoded audio. Video timeline alignment still needs validation. [Chromaprint API](https://github.com/acoustid/chromaprint/blob/master/src/chromaprint.h) · [Fingerprint timing](https://github.com/acoustid/chromaprint/blob/master/src/fingerprinter_configuration.h)

## Labelled corpus

The benchmark generates original audio locally, including three recurring themes, an edited opening, cold opens at different offsets, an opening at zero, gain changes and AAC re-encoding. Its negative cases include a short recurring title card, a unique opening and silence. Three episodes contain two known recurring passages. A separate three-file Matroska test compares an original audio track with a replacement score. The benchmark reports signed start and end errors and checks each expected span count.

On an AMD Ryzen 7 7730U with FFmpeg 6.1.1 and Chromaprint 1.5.1, the 16-file analysis took 2.7 seconds (2.8 CPU seconds), excluding fixture creation and the track comparison. All nine recurring openings were found and all three two-passage episodes were flagged as ambiguous. The three unresolved cases stayed unresolved. The worst absolute boundary error was 1.8 seconds. The replacement audio track yielded no candidates, while the original track yielded three.

A recurring recap by itself also produces a candidate. Audio similarity establishes repetition, so the report is for review. Credits, scenes during or after credits, durable editorial corrections and eligibility for automatic skipping remain open in [#393](https://github.com/tesserafin/tesserafin/issues/393). Production adoption also needs measurements on real episodes, timing against the player and evidence about background analysis under playback load.
