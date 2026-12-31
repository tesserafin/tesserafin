One second of the same note, 440 Hz, in each format of music that a file can have. Made by us.

- Most are written by FFmpeg 8: `ffmpeg -f lavfi -i sine=frequency=440:duration=1 tone.<format>`. `m4a` holds
  Apple Lossless, `m4b` AAC, `oga` FLAC, `mka` and `weba` Opus.
- `tone.ape` is written by Monkey's Audio, `tone.mpc` by `mpcenc`. They last a second and a half.
- `tone.dsf` and `tone.dff` hold a fifth of a second of one-bit sound (DSD), from a small script.
- `tone.ra` is as RealAudio wrote them in 1995: a short header, then frames of 20 bytes.
- `recorded.weba` is what a browser records: it does not say how long it is.

`tone.mlp` and `tone.thd` do not say it either, and `tone.mpc` says it wrong.
