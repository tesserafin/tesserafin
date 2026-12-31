# What Tesserafin is for

Written in July 2026, and put into English in December 2026. It says which product the server is built for.
What is done and what comes next is in [the roadmap](https://github.com/tesserafin/tesserafin/issues/129).

> **A media server for the home: as simple as a consumer product, as open as free software, and solid enough
> to carry several official applications.**

Tesserafin Server is not "Jellyfin with a tidier back end". It is the system that a personal media library
runs on. Its ambition is as high as that of the applications, but it does not show as a long list of features.
It shows when:

- everything works with fewer settings;
- playback decisions are right, and the server can explain them;
- the applications always agree with each other;
- the library does not fall into disorder;
- updates are safe;
- extensions do not weaken the whole;
- people stay in full control of their server.

## Four layers

1. **Tesserafin Server** holds the truth: the library, the accounts, playback, automation.
2. **Tesserafin SDK** is the official contract between the server and the applications, generated and
   versioned.
3. **The official applications**: web, Android, iOS, television. Each is native to its screen.
4. **The open ecosystem**: extensions, integrations, applications by other people.

The server carries what the applications share. An application carries what belongs to its own screen. So the
server has no behaviour that is only for `tesserafin-web`, and no application rebuilds the rules of the
server.

## 1. Almost no configuration

> **Install Tesserafin, say where the libraries are, and get a correct configuration.**

This is what should set the server apart the most. It means that the server:

- finds the hardware, and chooses the acceleration by itself;
- knows the codecs, the HDR profiles and what the machine can encode;
- has transcoding settings that are reasonable from the start;
- checks its own health;
- says what is wrong in plain words, not in a cryptic log.

An expert can always take control. But nobody should have to know VA-API, NVENC, QSV, Docker devices or HDR
formats before the first film.

## 2. One playback engine

One planner takes every playback decision. The server, the web client and the native applications do not each
take a part of it.

```text
Media source
    ↓
Client capabilities
    ↓
User and server policies
    ↓
Playback planner
    ↓
Direct play / remux / transcode
    ↓
Observable playback session
```

A decision can be explained: why direct play was refused, why the file is remuxed or transcoded, which audio
or subtitle track is the reason, whether the limit comes from the application or from the server, and what
else was possible. The goal, on the screen:

> "The video is converted because this television does not play AV1 Main 10. The sound is copied as it is."

A playback session has a whole life, not one negotiation: it is created with its decision, it delivers the
address of the stream, it changes tracks or quality, and it ends and frees what it used.

## 3. Capabilities, not names of applications

The server never asks "is this webOS, Android or Safari?". An application says what it can do: codecs,
containers, profiles, HDR and Dolby Vision, audio formats, subtitles, limits of the network, display mode,
hardware or protected decoding.

The interfaces stay different and native, and they all speak the same language to the server.

## 4. What everybody shares lives in the server

The applications should not have to rebuild these from weak primitives: the home page, resuming,
recommendations, smart collections, links between works, several editions of a film (theatrical, director's
cut, 4K, remaster), languages, the choice of audio and subtitles, profiles and limits for children, downloads,
and a history that is the same on every device.

**The server offers a structured experience, and each application decides how to show it.**

## 5. A library that can be trusted

**A stable identity.** An item stays the same item when its file is renamed, moved, or replaced by a better
one.

**A work is not its files.**

```text
Work
 ├── Theatrical edition
 │    ├── 1080p version
 │    └── 4K HDR version
 └── Director's cut
      └── 4K Dolby Vision version
```

This makes the interfaces simpler, and lets the server choose the best version.

**A scan that can be watched and resumed.** The server shows what it reads, the errors, the files it left out,
the matches it is not sure of, and where each piece of information comes from. A scan that is interrupted, or
a provider that does not answer, never leaves the library half done.

## 6. The look of a server

The server does not own the CSS, but it holds what every application can follow: a name, a logo, colours,
backgrounds, the sections of the home page, what is switched on, and what is put forward, for everybody or for
one person. The themes use common components and design tokens. The same identity then shows on the web, on
Android, on iOS and on a television, without making them look the same.

## 7. Extensions that are safer than the plugins of Jellyfin

Extensions must stay possible, but none may change the whole server at will. An extension says what it does
and what it needs. The server keeps the authority over the data: it checks the results, and it does the
writing.

Metadata, notifications, automation, hooks of the library, home automation, media processing, declared pieces
of interface, and external services through webhooks or the API: the contract is
[RFC-0011](https://github.com/tesserafin/tesserafin-web/blob/main/docs/tesserafin/RFC-0011-extension-platform-v2.md).

## 8. Run like a professional service, at home

Hosting it yourself should not make you a part-time system administrator. The server offers a page about its
health, guided backup and restore, migrations that can be trusted, a journal, a diagnosis to export without
private data, updates that are announced and start with a backup, and a warning when the disk is full, a scan is
stuck or a conversion fails.

SQLite stays an excellent default for a home. PostgreSQL may make sense one day for very large libraries, and
**never becomes a requirement**.

## 9. Away from home

Secure access from outside, discovery at home, passkeys, devices that can be seen and signed out, a reverse
proxy that is recognised, several servers in one application, and maybe, one day, a search across servers.

**There is no mandatory Tesserafin account.** A central account would bring back the dependency on a platform
that this project wants to avoid. If there is ever a service online, it is optional, and never a toll between
people and their own server.

## What the server must not become

- **A cloud service in disguise.** All of it works without a Tesserafin account.
- **A back end for the official applications only.** The API and the SDK are documented and open. The official
  applications stand out by their quality, not by a lock.
- **A rewrite without an end.** Each new structural work must be justified by something concrete for the
  product.
- **A complete rewrite in Rust.** Some media components may be written in Rust. Rewriting the whole server
  would cost years and solve none of the problems of the model, the interface or compatibility.

## The home server and the NAS

A NAS is one of the natural places for Tesserafin, so it is a **target of the first rank**, not "some Linux
machine". The server is the same everywhere: there is no "NAS edition".

The ideal: open the catalogue of the NAS, click **Install**, choose the folders, create the administrator, and
watch. No ports, no UID or GID, no FFmpeg, no environment variables.

One official image, for `amd64` and `arm64`, carries the server. Thin adapters bring it to each platform and
hold almost no logic:

```text
Tesserafin Server
    ↓
Official image, amd64 and arm64
    ↓
Adapters
    ├── Docker Compose
    ├── Unraid
    ├── TrueNAS
    ├── CasaOS and Umbrel
    ├── Synology and QNAP
    └── Kubernetes, later
```

First the image, Compose, the first run, the detection of the hardware, migrations and backups. Then the open
platforms, which take containers as they are. Then the packages of the consumer brands, which each have their
own system.

The hard part on a NAS is not the container but the **hardware acceleration**: devices, drivers, rights, and
what each processor really does. The server should say "Intel Quick Sync found: AV1 and HEVC 10-bit decoding,
H.264 encoding", or "there is a graphics card, but Tesserafin may not use it; here is how to fix that".

A NAS also needs its own care: a folder that cannot be written to is said, disks that sleep are left alone,
heavy analysis waits for the hours that were chosen, free space is watched, and the server can be restored on
another NAS.
