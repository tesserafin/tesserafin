# What is supported

What you can rely on, what is still being tried, and what may work without anyone promising it. Written
on 2026-12-29 for `0.4.0`.

| Level | What it means |
| --- | --- |
| **Supported** | Automatic tests cover it, or it was tried on the hardware named here. If it breaks, the release waits. |
| **Beta** | It works in our tests, but on too few real devices or homes. A defect is fixed, and does not hold a release. |
| **No commitment** | It is in the product and may work for you. No release waits for it. |

What is not in these tables has no commitment. None of this is a warranty: see the [license](../LICENSE).

## Server

| | Level | Why |
| --- | --- | --- |
| Docker on Linux, `amd64` | Supported | Every image is installed and tried in a real browser before it is published |
| Docker on Linux, `arm64` | Beta | Published, but few reports from real ARM machines: [tell us about yours](installation-reports.md) |
| Update from one version to the next | Beta | Tried from `0.3.0` to `0.4.0`, with accounts, a library and a film marked as watched |
| Import from Jellyfin 10.11 and 12 | Beta | [Guide](adoption/jellyfin-to-tesserafin.md). It can be undone |
| Import from Plex 1.40 and later | No commitment | [Guide](adoption/plex-to-tesserafin.md). Tried on servers without a Plex account only. It can be undone |
| Sonarr and Radarr | Beta | Tried with Sonarr 4.0.20 and Radarr 7.1.2. [Guide](sonarr-radarr.md) |
| Home Assistant | Beta | Tried with Home Assistant 2026.12.4. [Guide](home-assistant.md) |
| Windows | No commitment | No package is published. [How it is built](distribution/install-windows.md) |

## Playback

| | Level | Why |
| --- | --- | --- |
| Films, episodes, home videos and music files, played as they are or converted in software to H.264 and AAC | Supported | Tested with a real server and a real FFmpeg |
| Subtitles, shown by the player or drawn in the picture | Supported | Same tests |
| HDR films on a screen without HDR, converted in software | Beta | Tested with our FFmpeg build. Slow on a small machine |
| AMD graphics on Linux (VAAPI) | Supported | Tried on a real card. Playback goes on in software if the card fails |
| Intel and NVIDIA graphics, and every other kind of acceleration | Beta | The server tries the card when it starts and does without it if the trial fails. Not tried on real cards |
| Dolby Vision and HDR10+ kept as they are | No commitment | Not tested |
| Live TV and recordings | No commitment | Tested with a simulated tuner only |
| DVD and Blu-ray images (ISO) and folders | No commitment | Images are tested on Linux only |

## Library

| | Level | Why |
| --- | --- | --- |
| Films and series | Supported | Adding, finding and playing them is tested on every change |
| Music | Beta | Playback is tested, its pages less |
| Photos: JPEG, PNG, WebP, GIF, BMP, HEIC, AVIF, TIFF, JPEG 2000, and the picture inside the RAW files of most cameras | Beta | Shown from one file of each kind, the right way up and in its colours. JPEG XL and the HEIC photos of some recent Samsung telephones are not converted yet |
| Books | No commitment | They open in the browser, no more |

## Where you watch

| | Level | Why |
| --- | --- | --- |
| Chrome, Edge and Firefox on a computer, the last two versions | Supported | The main journeys run in Chromium and Firefox on every change |
| Safari, and browsers on a phone | Beta | The same journeys run in WebKit, the engine of Safari, and on the size of a phone. Not tried on a real iPhone |
| The browser of a TV | No commitment | Not tested |
| Applications for Android phones and Google TV | Not published yet | In preparation |

A level changes when the evidence does. A report from a machine we do not have is the quickest way to
move a line up.
