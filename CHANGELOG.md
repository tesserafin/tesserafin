# Changelog

All notable changes to Tesserafin are recorded here: the server, and the browser client that it
carries ([`tesserafin/tesserafin-web`](https://github.com/tesserafin/tesserafin-web)).

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). Versioning
follows [`docs/versioning-policy.md`](./docs/versioning-policy.md), which is authoritative:
**`1.0.0` is reserved for the first public launch; everything before it is a pre-launch `0.x`.**

**Pre-launch renumbering (2026-11-05).** The builds originally published as
`1.0.0` and `1.1.0` are recorded as **0.1.0** and **0.2.0**. Both are unsupported, and their
GitHub releases, tags and images are deleted. The changelog links to the original commits.

## [Unreleased]

### Added

- **Leaving Plex keeps what everybody watched.** The import reads a Plex server too: what each account
  watched, how often, and where it stopped. It only reads, and it can be undone:
  [the guide](./docs/adoption/plex-to-tesserafin.md).
- **The lights follow the film.** The server tells Home Assistant, or any other application, when somebody
  starts, pauses, resumes or stops something, and what the library has gained. The messages are signed as the
  Standard Webhooks say: [the recipe](./docs/home-assistant.md), [the messages](./docs/webhooks.md).

## [0.4.0] - 2026-12-31

The second public pre-release, meant for evaluation. It is a container image only,
`ghcr.io/tesserafin/server:0.4.0` (`linux/amd64` and `linux/arm64`). A server of version 0.3.0 can be updated;
[make a backup first](./docs/backup-recovery.md).

**After this update, every device signs in again, and API keys and backups have to be made again.** The
reasons are under Security and Changed.

### Security

- The access tokens of the devices and the API keys were stored as they are: a copy of the database or
  a backup was enough to sign in with them. The server now keeps only a hash of them. A new API key is
  shown once, when it is made.
- An access token is accepted in the `Authorization` header only. It is refused in an address (`ApiKey`,
  `api_key`), where proxies log it, and in the former headers (`X-Emby-Token`, `X-Emby-Authorization`,
  `X-MediaBrowser-Token`). A link to a download opens this one file, for a day at most, and stops when
  the user signs out.
- The images of an artist, a genre, a person or a studio could be requested by name without signing in,
  which told whether the library had them. These routes are gone.
- The password of an administrator has at least 8 characters. An account without a password cannot become an
  administrator, and the setup cannot end before its administrator has a password. The password of an
  existing administrator is not checked until it changes.
- The server tells an application where it is (port 7359) only when the question comes from the home network. It
  answered any address, so a server open to the Internet could be used to send unwanted messages to others.
- Any signed-in user could read the configuration of the server, with the password of the TV guide provider
  and that of the certificate. Only administrators can now, and the keys that open everything
  ([GHSA-ww98-4fg4-pmcm](https://github.com/tesserafin/tesserafin/security/advisories/GHSA-ww98-4fg4-pmcm)).
- With every online source turned off, a scan still sent the names of the artists to MusicBrainz and
  TheAudioDB, and the page of an actor sent their name to TheMovieDb. A source now gets a name only if a
  library that holds the media uses it.

### Added

- **One experience for each kind of media.** A content pack can hold one kind and fill itself:
  - the films of a saga are listed on the page of each, with the one before and the one after, and the languages
    chosen for one are kept for the next;
  - a series opens where the viewer stopped, and says how many seasons it has;
  - music is read by album, by artist or by genre;
  - photos are on a wall, on the whole screen too, and one goes from one to the next until the last;
  - books open in the browser, and keep their place.
- **Books and comics open in the browser**: EPUB, MOBI, AZW3, FB2, PDF, CBZ, CBR, CB7 and CBT. The server reads their
  title, author and cover, except for the PDF files.
- The photos of telephones and cameras are shown, such as HEIC, AVIF, TIFF and the raw formats. The server converts
  what a browser cannot show.
- Every format of music that a library takes is played, to its end.
- **A key can be limited to reporting changed files**, which is all that Sonarr, Radarr and Lidarr need. They send
  it with a webhook, and their folders may have other names than those of the server:
  [how to](./docs/sonarr-radarr.md).
- Themes, with an editor to make one's own, and a choice of light or dark, of the size of the text and of the movement.
- The screens of the browser client can be used with a screen reader and with a keyboard alone.
- The server finds the intro and the credits of a series by itself: it compares the sound of neighbouring episodes,
  and a player offers to skip what they share. What is found this way is never skipped without asking, as it can be
  wrong. A chapter named "Intro" or "Credits" still comes first. This reads the beginning and the end of each
  episode once, in the background; the task is "Find Intros and Credits".
- An administrator can say where the intro and the credits of an episode are, or that it has none. This comes before
  the rest until the file changes.
- **An installation in one command.** `install.sh` asks where the films are, finds a free port, hands the
  graphics chip to the server when there is one, starts it and says the address to open. The Compose file now
  works alone, without `.env`. See [`docs/container/A3-guided-install.md`](./docs/container/A3-guided-install.md).
- A browser of the home network opens the server at `http://tesserafin.local:8096`, without its address.
- `tesserafin discovery PORT` lets the home network find a server that runs in a container, where the questions
  of the network do not arrive. The Compose file starts it as the service `discovery`, on the network of the
  machine. `TESSERAFIN_AutoDiscovery=false` tells the server to leave the answers to it.
- The dashboard says when a newer version is published. The server asks GitHub once a day at most, and only
  when an administrator opens the dashboard. This can be turned off in Dashboard → General.
- **Import from Jellyfin.** An administrator can read an existing Jellyfin server, review what would
  be imported, apply it, and undo it. See
  [`docs/adoption/jellyfin-to-tesserafin.md`](./docs/adoption/jellyfin-to-tesserafin.md).
- **Passkeys.** An account can register passkeys, manage them, and sign in with one.
- Quick Connect shows which device asks for access before the code is approved.
- The server reports what works and what does not: the folders of the libraries, the TheMovieDb key, the video
  conversion and the backups. It can also ask TheMovieDb whether a key is good before it is stored.
- The audio and subtitle choices made while watching a series are remembered for each viewer.

### Changed

- `POST /Library/Media/Updated` asks for an administrator or for a key that reports changed files. Any user could call it.
- A video is converted to no more than the size of the screen that shows it.
- Surround sound that a device cannot play as it is stays surround, in AC-3 or E-AC-3, when AAC would lose channels.
- **The server decides how to convert a video.** It tries the graphics card when it starts, with short samples:
  each kind of video, HEVC and AV1 output, and the conversion of HDR to SDR. Whatever works is used, the rest
  is left to the processor. 34 settings that asked for this are gone: the list of codecs, their depths, tone
  mapping, deinterlacing, low power, the mix to stereo, and the limits of the conversion ahead of the viewer.
- A converted video goes out in AV1 or HEVC when the device plays it and the graphics card encodes it: a better
  picture for the same connection. It was always H.264.
- HDR is converted to SDR by the graphics card when it can. This was off by default.
- A conversion pauses three minutes ahead of the viewer, and what they saw more than twelve minutes ago is
  deleted. Both were off by default, and a long film could fill the disk.
- Turning the graphics card on or off acts at once, without a restart.
- The preview images are made from the key frames of a video: a film that took minutes takes seconds. A video with
  too few of them is still read whole. The 12 settings of the previews are gone.
- The limits of a resume position are no longer settings: it is kept from 5 to 90 % of a video, and beyond five
  minutes from each end of an audiobook. This holds for a video of less than five minutes too, which was marked
  as watched a few seconds after its start.
- A library has 7 options instead of 42: its folders, its language, the languages of its subtitles, the previews, the
  online sources, the NFO files, and whether images and subtitles are saved next to the media. The server decides the
  rest: it watches the folders, measures the loudness of the music, and groups the films of a saga. One request saves
  the folders and the options together, and a library keeps at least one folder.
- The language, the country, the keys of the online sources and the grouping by collection are on one page of the
  dashboard, "Titles and images", instead of four. The other settings of these pages are gone: a special episode is
  listed in the season it aired in, a title is new from the date of its file, and a film without chapters gets no
  invented ones.
- The server no longer keeps its own idea of what one Kodi user watched in the NFO files. What another program wrote
  there about it is left alone. Copies of the backdrops in `extrathumbs` are no longer made.
- **The server is closed to the outside until an administrator opens it**, during the setup or in Dashboard →
  Networking. It answered any address. A device outside the home gets a message that says so. So does one that comes
  through a reverse proxy which is not in the settings: it passed for a device of the home.
- **The server gets its own certificate.** As soon as access from outside is on, it asks Let's Encrypt for one, for a
  domain or for the address of the home on the Internet, and renews it. Only the port 443 of the router has to lead to
  the port 8920 of the server. The page Networking gives the address to use outside, or says what is wrong. From
  outside, the server answers over HTTPS only: [how to](./docs/remote-access.md).
- The network has 9 settings instead of 23. The server listens on every address of the machine, in IPv4 and in
  IPv6, and gives each device the address that suits it. It finds the home network by itself, with the public IPv6
  addresses that a router gives to its devices, which counted as outside. The filter of addresses, the choice of the
  interfaces and the addresses published by subnet are gone. `TESSERAFIN_PublishedServerUrl` stays.
- An own certificate turns HTTPS on: there is no other switch. It is read before it is saved, so a wrong password
  is refused at once: it turned HTTPS off at the next start, and only the log said so. A new one is used without a
  restart, with the intermediate certificates of its file. At home, the server keeps its plain address, which no
  certificate can have.
- **Passkeys work as soon as the server has a domain**, on the pages of this domain. Their three settings are gone.
- 26 settings of the server are gone, and most had no page: among them the words that a sort leaves out, the limits
  of what runs at the same time, the sites that may call the server, the mapping of paths, and the names of the
  images. The server uses the value that suits everybody.
- **A user has 8 rights fewer.** Everybody may play, have a video converted, and change their own preferences: these
  could be refused, one by one, and the film then failed without a reason. The rights to convert the media and to
  share an item did nothing. To stop a user, disable the account.
- The libraries and the channels of a user are chosen. The lists of blocked ones, which won over the choice, are gone.
  **A user who had such a list sees no library, or no channel, after the update**, until an administrator chooses
  them again: nothing that was hidden shows up.
- The server checks the passwords and resets them by itself. No other program could do it since the plugins are gone,
  so the choice of who does it is gone too. An account that had no password of its own is disabled by the update.
- The images saved next to the media are named `poster` and `fanart`, the names that Kodi reads. The images that are
  there already are still read.
- The activity log is cleaned each day of what is older than 30 days. It was never cleaned.
- A device of Tailscale counts as a device of the home when the server has Tailscale too.
- `POST /System/RemoteAccess/Diagnostics` is gone. `GET /System/RemoteAccess` says whether the server is reached from
  outside, which the former route could not know.
- After an update that changes the database, the server keeps the database as it was, until the next such
  update. With it, the version before can start again:
  [how to](./docs/container/A6-versioning-and-upgrades.md#return-to-the-previous-version).
- A backup holds a copy of the database, and it is checked before it replaces the current one. A backup made
  before the last update of the database could not be read back, and left a server that did not start.
  Backups of the former format are refused: make a new one. A large library is restored almost three times
  faster.
- The online sources of metadata are part of the server and no longer plugins. Their settings moved to
  one file, `metadataproviders.xml`, and to one route, `/MetadataProviders/Settings`. The settings of
  0.3.0 are taken over at the first start.
- **The server loads no plugin any more.** A plugin ran inside the server with all its rights, and those of
  Jellyfin did not work. The plugin catalogue, its routes, its settings and the task that updated the
  plugins are gone; nothing is asked from a plugin repository. What is left in the folder `plugins` can be
  deleted. Extensions will come back in a process of their own.
- A database can come from 0.3.0 or later. The server refuses an older one, and one that a newer server
  already changed, instead of damaging it. The first start is several seconds shorter.
- The interface is offered in the ten languages that have all its texts: English, French, German, Spanish,
  Italian, Polish, Brazilian Portuguese, Japanese, Korean and simplified Chinese. The others missed 14 to 89 %
  of them, which showed in English. One comes back once it is complete.
- The setup gives the server the language of the browser: its tasks, its activity, and the names that it stores,
  such as those of the seasons, are written in it. Some could follow the browser whose request made them.
- An account that was given a temporary password has to choose its own before doing anything else.
- One address can try to sign in 20 times a minute, all methods together. Beyond that the server
  answers `429`.
- Custom display preferences have a maximum size for each account.

### Fixed

- An interlaced picture reached a browser with its lines apart. It is converted.
- The folder that holds a library of books gave its name to a series.
- An HDR film came out grey and pale when the graphics card decoded it but could not convert it to SDR.
- Saving the settings of a user took away their right to manage the lyrics.
- A password stored with an old method was meant to be stored again with the current one when its user signs in. The new
  form was never saved.
- The limit of audio channels that a viewer sets did nothing for a sound that their device cannot play, such as
  AC-3 or DTS: it was still converted in 5.1.
- The clean-up of a conversion could delete a part that the viewer had not received yet, in a film with few key
  frames.
- **A damaged configuration file no longer resets the server.** A file that was there but could not
  be read was replaced by the default settings, without a word in the case of `system.xml`: the
  server went back to its setup wizard and the previous settings were gone. It now refuses to start,
  names the file and leaves it untouched. The files the server keeps its own state in are also
  replaced in one step, so that a crash or a full disk during a save no longer damages them.
  Recording timers, task triggers, library options and plugin settings that cannot be read are
  copied to `<file>.damaged` before the defaults take over.
- A new library of series had no poster, even with a TheMovieDb key: its images were left to a source that
  the server does not have. TheMovieDb is now on for series, seasons and episodes, and TVmaze, which needs no
  key, names series and episodes and gives the series a poster. A library that exists keeps its settings.
- A film in a folder such as `Dune (2021)` kept the year in its name until a source of titles knew it. The year
  now goes to its own field.
- The first film or series that arrived in an empty library did not appear until the next scan, whether the
  server saw it itself or heard of it from Sonarr or Radarr.
- On a machine without a graphics chip, the server tried those of other machines at each start, and said that
  they had failed. It now tries the ones that are there.
- An album or an artist stayed without information when MusicBrainz was busy, which is common. The server
  now asks again, up to ten times.
- Resuming a film that the server converts failed about one time in two. It now starts each time.
- NVIDIA transcoding stays on the graphics card when its FFmpeg has no CUDA tone mapping.
- In a large library, "Continue watching", the recommendations and the lists sorted by play date took from
  several seconds to several minutes. They take less than half a second.
- A new server could need more than a minute to sort a large library by play date, and slowed down its own
  first scan. The database file is rewritten when a quarter of it is free, and no longer every six hours,
  which kept all other changes waiting.
- The lists of a library open two to ten times faster, depending on what they show.
- The Episodes and Seasons views also listed the shows, and the Albums view the artists.
- Films, albums, artists and genres had no preview while their image loads until their second scan.
- New genres, studios and artists were hidden behind a single one until their metadata was read.
- In lists, items never showed that they were in the watchlist.
- The progress of a scan no longer goes back.
- The database takes about a third less space, and a first scan writes half as much to the disk. The TV
  guide of a channel opens about forty times faster with a large guide.
- Two shows with the same name, such as a remake, are both listed in the latest shows.
- The volume of a track that is alone to be measured is saved, instead of being measured again each day.
- The page of an artist counted a song twice when that artist was also the artist of the album. The filters
  and the studios of a large library open about ten times faster.
- People whose name has an accent, such as André Dussollier, are found by the search and listed at their
  place in the alphabet. They were stored again each time one of their films was refreshed.
- Sharing or renaming a playlist no longer erases its external ids and its locked fields.
- The images of an item keep their order. Moving a backdrop to the front was lost at the next restart.

## [0.3.0] - 2026-12-16

The first public pre-release, meant for evaluation. It is a container image only,
`ghcr.io/tesserafin/server:0.3.0` (`linux/amd64` and `linux/arm64`), built from commit `37ff24e31f`.
There is no supported upgrade from 0.1.0 or 0.2.0: start from a fresh installation.

### Security

- Failed sign-in attempts are saved, so the lockout after too many of them works
  ([GHSA-wjr2-wg32-7vqm](https://github.com/tesserafin/tesserafin/security/advisories/GHSA-wjr2-wg32-7vqm)).
- A session can be read and controlled only by the accounts allowed to
  ([GHSA-wv9q-m7q4-342v](https://github.com/tesserafin/tesserafin/security/advisories/GHSA-wv9q-m7q4-342v)).
- Clearing a password requires the current one, not only an access token
  ([GHSA-95q2-6vg9-rxmv](https://github.com/tesserafin/tesserafin/security/advisories/GHSA-95q2-6vg9-rxmv)).
- Items, media files, box sets and playlists are listed and served only to the accounts that may see
  them ([GHSA-cwrw-qr7v-jhqc](https://github.com/tesserafin/tesserafin/security/advisories/GHSA-cwrw-qr7v-jhqc),
  [GHSA-c5pr-6h39-jp86](https://github.com/tesserafin/tesserafin/security/advisories/GHSA-c5pr-6h39-jp86),
  [GHSA-pqfh-q2p3-w7q7](https://github.com/tesserafin/tesserafin/security/advisories/GHSA-pqfh-q2p3-w7q7)).
- The address of a stream no longer contains the account's access token, and revoking a device ends
  its playback.

### Added

- Personal lists, and a preview before a series is identified again.
- TVmaze as an optional metadata provider. A TMDb key takes effect without a restart.
- Clients can offer to skip the introductions that an episode marks as a chapter.
- Software transcoding can produce 10-bit HEVC when FFmpeg supports it.

### Changed

- **One planner decides every playback.** Films, episodes, music, live television, recordings that
  are still being written and disc images all play through `/Playback/Sessions`.
- **A hardware transcode that fails no longer ends the playback or the server's ability to
  transcode** ([#119](https://github.com/tesserafin/tesserafin/issues/119)). When
  ffmpeg's own output positively identifies a hardware failure, the playback continues in
  software and the backend is withheld from new transcodes until the server restarts; the stored
  configuration is not changed. Failures that are not hardware ones (unreadable input, an
  unrecognised crash, a software transcode) are not retried and are reported to the client as
  such. Observed and proven on VAAPI with an AMD GPU only. See
  [`docs/hardware-transcode-recovery.md`](./docs/hardware-transcode-recovery.md).

### Removed

- **SyncPlay.**
- **`PlaybackInfo`, the legacy stream routes and the playback diagnostics API.** Clients play through
  `/Playback/Sessions`.

## [0.2.0] - 2026-09-13

Published as `1.1.0` (Git tag `v1.1.0`, commit `bb2234aebb`); release, tag and images are deleted.
0.2.0 adds native distribution surfaces to the contents of [0.1.0](#010---2026-08-05), below.
The acceptance contract is
[`docs/distribution/W5-A0-acceptance-contract.md`](./docs/distribution/W5-A0-acceptance-contract.md);
tracker [#276](https://github.com/tesserafin/tesserafin/issues/276).

**Unsigned.** Nothing in 1.1.0 is Authenticode-signed. **The MSI is not attached** to the GitHub
Release. On the release date the one attached asset was the unsigned `win-x64` ZIP pinned below;
the native Linux packages were attached on 2026-09-17. The application version was
`1.0.0`, which is why that ZIP is named `tesserafin-server_1.0.0_win-x64.zip`.

### Added

- **Linux container**, unchanged: the original 0.1.0 image, pinned by immutable digest at publication.
- **Native Linux packages**: `.deb`, `.rpm` and a portable `.tar.gz`, for `linux-x64` and
  `linux-arm64`, accepted on architecture-native runners
  ([#225](https://github.com/tesserafin/tesserafin/issues/225)).
  See [`docs/distribution/L0-linux-packages.md`](./docs/distribution/L0-linux-packages.md).
- **Native `win-x64` portable ZIP** (W2, W5-A1), unsigned, attached to the GitHub Release as
  `tesserafin-server_1.0.0_win-x64.zip`: a self-contained, relocatable server that ships
  no state. The unsigned ZIP accepted by W5-A1 is pinned in
  [`ci/windows/w5/accepted-unsigned-zip.json`](./ci/windows/w5/accepted-unsigned-zip.json):
  SHA-256 `c1f6261cb770bd3dcbf255f4dd15b287a7289adad5a619d31725c158cd20e2d8`, assembled at
  `41d3411c9838feec6650dd10ec89a1f198aafdeb`, identical on two independent allocations in run
  [34766464798](https://github.com/tesserafin/tesserafin/actions/runs/34766464798).
  That digest identifies the ZIP built from that commit; a ZIP built from any other commit has a
  different one. A rebuild from the `v1.1.0` tag commit is not this ZIP.
- **Native `win-x64` MSI and Windows Service** (W3, W4), documented and measured but **not
  attached to the 1.1.0 GitHub Release**: installs the server, registers the
  service `Tesserafin` under the virtual account `NT SERVICE\Tesserafin` with explicit
  `%ProgramData%` state directories and least-privilege ACLs, and leaves it stopped. Install,
  `MajorUpgrade` (state kept, `INSTALLFOLDER` remembered) and uninstall (state kept) are
  measured. The `UpgradeCode` is frozen at `0f0c9f4e-1c5a-4b8e-9a3d-6d1f2b7c8e05`.
- **Bundled Tesserafin Web**, pinned by canonical tree digest
  `4148c4bc6e0c7c2d6b35ed9992e874a06dcc11d2b6d9e0aad06719e36567be4f`.
- **Tesserafin FFmpeg runtime**, pinned by archive digest
  `f28cc9186aad757491a6f44e7950d39bc39354dfe9505e278af91d7619811c9e`.
- **Windows install documentation** for the ZIP and the MSI:
  [`docs/distribution/install-windows.md`](./docs/distribution/install-windows.md).

The interface on every platform remains Tesserafin Web in a browser.

### Not in 1.1

Stated rather than omitted:

- **No Authenticode signature yet.** The ZIP, the MSI and the executables are unsigned. Signing
  is a later transformation applied to the accepted unsigned bytes; the vendor is undecided.
  Unsigned artifacts remain usable.
- **No bit-identical MSI.** Only the unsigned ZIP carries a reproducibility pin.
- **No `win-arm64`.**
- **No native client.**
- **No advertised MSI repair.** Repair is not exercised by any slice.
- **No Secure Remote Access or managed HTTPS.**
  [#241](https://github.com/tesserafin/tesserafin/issues/241) is post-1.1.
- **No auto-updater.**
- **No Jellyfin client or plugin compatibility.**
- **No D3D11VA, DXVA2, QSV, NVENC or AMF runtime claim on Windows.** The runners that measured the
  Windows forms have no GPU.

## [0.1.0] - 2026-08-05

Published as **1.0.0 — Foundation** (Git tag `1.0.0`, commit `6227dbef66`); release, tag and images
are deleted.

Tesserafin is a fork of [Jellyfin](https://github.com/jellyfin/jellyfin). It inherited a
`12.x` server line and a `13.x` web line from upstream history; those numbers describe a
lineage, not a Tesserafin release history. Every existing
`ghcr.io/tesserafin/tesserafin:12.0.0-dev.*` and
`ghcr.io/tesserafin/tesserafin-web-assets:13.0.0-dev.*` image is an internal,
unsupported development artifact, is retained as the reproducibility record, and is **not**
a release. Moving from one of those to the `1.x` line is a change of version epoch, not a
supported upgrade.

Because this is a first release, the entries below are stated against upstream Jellyfin
rather than against a previous Tesserafin version.

### Added

- **A distributable container image.** A production `Dockerfile`, a `docker-compose.yml`
  pinning an immutable digest by default, and an Unraid template. A clean host can
  `docker run` the image and reach the API with no source tree present.
  See [`docs/container/A1-implementation-note.md`](./docs/container/A1-implementation-note.md).
- **Persistent state with a scripted backup and restore round trip** across `/config`,
  `/data` and `/cache`, with first-boot migration.
  See [`docs/container/A2-persistent-state.md`](./docs/container/A2-persistent-state.md).
- **A guided container install** that brings up a browser-reachable instance in a documented,
  bounded number of steps.
  See [`docs/container/A3-guided-install.md`](./docs/container/A3-guided-install.md).
- **Hardware-acceleration autodetection with a guaranteed software fallback.** Selection is
  re-probed by a real trial encode on every start, so a `/config` volume moved from a GPU
  host to a GPU-less one falls back to software and keeps transcoding. VAAPI and software are
  hardware-validated.
  See [`docs/container/A4-hardware-acceleration.md`](./docs/container/A4-hardware-acceleration.md).
- **Minimal observability.** A database-aware `/health` endpoint that answers its JSON
  contract from boot (`503 status=starting` before readiness) and reports version and
  database status, plus JSON container logs with an environment-configurable level.
  See [`docs/container/A5-observability.md`](./docs/container/A5-observability.md).
- **A version contract.** Image tag, `SharedVersion.cs`, the application version, `/health`
  and the OCI image labels are proven equal from a single derivation point, and an upgrade
  round trip replaces only the container across the same volumes while preserving users,
  libraries, media visibility, playback state and configuration.
  See [`docs/container/A6-versioning-and-upgrades.md`](./docs/container/A6-versioning-and-upgrades.md).
- **A fail-closed server-to-web release-pair gate** (`ci/verify-release-pair.sh`) covering
  image provenance, bundled-web provenance across both architectures, OpenAPI equality,
  web-SDK regeneration drift, browser onboarding and repeated lifecycle rounds.
  See [`docs/container/A7-server-web-release-pair.md`](./docs/container/A7-server-web-release-pair.md).
- **A vulnerability-reporting policy.** [`SECURITY.md`](./SECURITY.md) with a coordinated
  disclosure process, response targets, and GitHub private vulnerability reporting as the
  confidential intake channel.
- **Enforced CI as required status checks on `master`**: build and full test suite, format,
  ABI compatibility, OpenAPI compatibility, dependency audit, secret scanning, cross-repository
  SDK provenance, and CodeQL with the `security-extended` query suite over C# and GitHub
  Actions.
- **Contributor and architecture documentation.** [`BUILDING.md`](./BUILDING.md) documents the
  reproducible build, the local gate and the required checks;
  [`ARCHITECTURE.md`](./ARCHITECTURE.md) documents the media pipeline, module map and the
  divergences from upstream.

### Changed

- **Identity.** Full `Jellyfin*` → `Tesserafin*` namespace and assembly cutover. Environment
  variables are `TESSERAFIN_*`.
- **Version epoch.** Public SemVer restarts at `1.0.0` for both the server and the web client
  rather than continuing the inherited `12.x`/`13.x` numbering.
- **Playback is rewritten.** Jellyfin's monolithic, DLNA-coupled `StreamBuilder` becomes a
  layered decision / engine / execution / shadow pipeline with a DLNA adapter at the edge. The
  `[Flags] TranscodeReason` bitfield is replaced by a causal reason tree that records *why* a
  method was chosen, not only which constraints were hit.
- **Hardware acceleration is rewritten.** A startup hardware-selection planner with a priority
  catalogue and trial-encode probing replaces upstream's global capability lists and inline
  selection, removing global environment-variable mutation.
- **Persistence is rewritten.** The hand-written SQLite repository is replaced by an EF Core
  context over a provider abstraction.
- **God objects are being decomposed.** `LibraryManager` and `BaseItem` are progressively split
  into narrow injected services rather than static or global access.

### Removed

- **Jellyfin client, plugin and protocol compatibility**, deliberately. A plugin declaring a
  `targetAbi` in the upstream `10.x` or the inherited `12.x` range is reported as not
  supported at `1.0.0`.
- **`DeviceProfile` from the network contract.**
- **The inherited built-in metadata provider key.** There is no built-in default; provider
  access is operator-configured. See [`docs/metadata-provider-keys.md`](./docs/metadata-provider-keys.md).

### Security

- Backup selection, manifest reading, enumeration and restore extraction now walk **every**
  path component below a managed root and refuse to traverse a symbolic link. Checking only
  the final component is insufficient, because a linked parent leaves the final component
  reporting no link target at all.
- A shared leaf-name contract is enforced at the filesystem trust boundary, and the
  operator-configured XMLTV listings path has a written authorization boundary.
  See [`docs/xmltv-listings-path.md`](./docs/xmltv-listings-path.md).
- The Schedules Direct token request body is serialized rather than concatenated, so an
  administrator-supplied listings username can no longer alter the request structure.
- Every GitHub Actions workflow declares explicit, least-privilege permissions.

### Known limitations at the first release

Stated rather than omitted:

- **No forward-migration boundary has been crossed yet.** The upgrade round trip is proven,
  but no published image pair has a pending migration between it, so *"runs forward
  migrations"* is unproven. Tracked as
  [#127](https://github.com/tesserafin/tesserafin/issues/127).
- **Hardware acceleration is validated for VAAPI and software only.** QSV, NVENC, AMF,
  VideoToolbox, RKMPP and V4L2M2M are probe-gated but not hardware-validated. MJPEG VAAPI is
  tracked as [#76](https://github.com/tesserafin/tesserafin/issues/76).
- **A live mid-session retry after a hardware transcode failure is out of scope.** Selection is
  re-probed at start, not mid-playback. Tracked as
  [#119](https://github.com/tesserafin/tesserafin/issues/119).
- **The CodeQL inventory is being worked through in the open**, not dismissed. Open findings
  are classified in [#185](https://github.com/tesserafin/tesserafin/issues/185) and
  [#188](https://github.com/tesserafin/tesserafin/issues/188); one finding is handled
  under coordinated disclosure and is deliberately not described publicly.
- **The Linux container is the first release's deployment surface.**
  [0.2.0](#020---2026-09-13) (published as 1.1.0), above, adds native Linux `.deb`, `.rpm` and `.tar.gz` forms,
  *accepted* on architecture-native runners and attached to that release on 2026-09-17.
  The full server test suite is not green on native Windows; see
  [`docs/distribution/W0-windows-server.md`](./docs/distribution/W0-windows-server.md) §2.7.

[Unreleased]: https://github.com/tesserafin/tesserafin/compare/v0.4.0...master
[0.4.0]: https://github.com/tesserafin/tesserafin/compare/v0.3.0...v0.4.0
[0.3.0]: https://github.com/tesserafin/tesserafin/tree/v0.3.0
[0.2.0]: https://github.com/tesserafin/tesserafin/tree/bb2234aebbf0ff2c1cbe291df48f2ffa62beea46
[0.1.0]: https://github.com/tesserafin/tesserafin/tree/6227dbef66c631081e3179a521561b32b94dac59
