# Remux fixtures in the Web playback rig

On 2026-11-30, a Web client built from
[`c89d9c148a`](https://github.com/tesserafin/tesserafin-web/commit/c89d9c148a1da3b58b279d5a7c7ed11ff674e393)
played the fixtures against the local server at `05f38b4943` with the
Tesserafin FFmpeg 7.1.4 runtime. Each result below comes from the response to
`POST /Playback/Sessions` and a video whose clock advanced.

| Browser on Linux | `canPlayType('video/x-matroska')` | Web declared MKV for direct play | Original MKV Remux Probe | MPEG-TS Remux Probe | MPEG-TS Container Film | MPEG-TS Probe Series S01E02 |
| --- | --- | --- | --- | --- | --- | --- |
| Chrome 158.0.8127.88 | `maybe` | Yes | `DirectPlay` | `Remux` | `Remux` | `Remux` |
| Playwright Chromium 156.0.8078.4 | `maybe` | Yes | `DirectPlay` | `Remux` | `Remux` | `Remux` |
| Playwright Firefox 157.0 | `maybe` | No | `Remux` | `Remux` | `Remux` | `Remux` |

`canPlayType('video/mp2t')` returned an empty string in all three browsers.
Their Web requests advertised no MPEG-TS direct-play combination in
`Capabilities.Decode.DirectPlayProfiles`. A MIME probe alone is insufficient
to predict the playback decision. The server uses the full container and codec
combinations the Web client advertises.

Both [the source rig](../ci/serve-e2e.sh) and
[the release-pair rig](../ci/verify-release-pair.sh) copy the H.264/AAC streams
from the direct-play MP4 into the MPEG-TS Remux Probe. It remains a `Video`
in the Codec Probes library, which the restricted-user search test uses to
check access isolation. The current Web remux film test uses **Container
Film**, a `Movie` in the Film Probes library. It checks the session decision,
HLS routes and both FFmpeg stream-copy flags. The episode fixture is a separate
session case for a `Series` library.

To repeat the browser measurement, start `ci/serve-e2e.sh --webdir <web>/dist`
and sign in with the printed test account. In each browser, play the three
fixtures and inspect the corresponding `POST /Playback/Sessions`
request and response. Check the advertised containers, the returned method
and that playback advances.
