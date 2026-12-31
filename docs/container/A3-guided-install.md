# [A3] Guided NAS / Docker install — operator guide

Issue: tesserafin/tesserafin #89. Depends on #87 [A1] (the prebuilt image)
and #88 [A2] (the persistent-state contract). This guide gets a first-time
self-hoster from nothing to a running, onboarded Tesserafin server **without
building anything from source**.

Related docs:
- Image (build + contents): [`A1-implementation-note.md`](./A1-implementation-note.md)
- Volumes, permissions, backup/restore: [`A2-persistent-state.md`](./A2-persistent-state.md)
- Hardware acceleration and the software fallback:
  [`A4-hardware-acceleration.md`](./A4-hardware-acceleration.md) — optional; this
  guide needs none of it, since the server transcodes in software with no
  configuration when it finds no GPU
- Installation choices and published artifacts: [installation guide](../install.md)

## The image

**The public image is the `0.4.0` pre-release, `ghcr.io/tesserafin/server:0.4.0`**
(`linux/amd64` and `linux/arm64`). `docker-compose.yml` names it. It has no mutable tag such as
`latest`; to pin the exact bytes, use the digest recorded in the release notes. See
the [versioning policy](../versioning-policy.md) §4.1.

For upgrades and backups, see [A6](./A6-versioning-and-upgrades.md).

## Prerequisites

- A 64-bit Linux/NAS host with Docker Engine and the Docker Compose plugin
  (`docker compose version` works), or a NAS with a container manager (Unraid /
  Synology sections below).
- Somewhere to keep your media files, reachable from the host.

You do **not** need: the Tesserafin source, a compiler, the .NET SDK, or Jellyfin's
installation docs.

## Install with one command

```sh
curl -fsSL https://raw.githubusercontent.com/tesserafin/tesserafin/master/install.sh | sh
```

[The script](../../install.sh) asks where your films are and does the rest:

- it writes `docker-compose.yml` and `.env` in a new folder, `./tesserafin`, and nothing anywhere else;
- it takes port 8096, or the next free one when another program (Jellyfin, for example) holds it;
- it hands the graphics chip to the server when Linux shows one at `/dev/dri/renderD128`
  ([A4](./A4-hardware-acceleration.md));
- it waits until the server runs, then says the address to open from any device of the home network;
- it says so when the server may not read the folder of your films.

To answer beforehand, or to choose the folder and the port:

```sh
curl -fsSL https://raw.githubusercontent.com/tesserafin/tesserafin/master/install.sh \
  | sh -s -- --media /srv/films --dir /opt/tesserafin --port 8100
```

Then open the address. The setup takes you through the language, the administrator account, the libraries
and the posters, and ends with what works on this machine and what does not.

## Install by hand

**1. Save the root [`docker-compose.yml`](../../docker-compose.yml)** in an empty folder. It is the only
file you need: everything in it has a value that works.

**2. Say where your media is**, in a file named `.env` in the same folder:

```sh
TESSERAFIN_MEDIA=/absolute/path/to/your/media
TESSERAFIN_URL=http://192.168.1.20:8096
```

`TESSERAFIN_URL` is the address of this machine on your network, as other devices reach it. If port 8096 is
taken, add `TESSERAFIN_PORT=8097`, with the same port in the address.

**3. Start the server.**

```sh
docker compose up -d
```

The volumes for `/config`, `/data` and `/cache` are made with the right owner (`10000:10000`): there is
nothing to `chown`.

**4. Open `http://<host-ip>:8096/`** and follow the setup.

### The name on the home network

The Compose file starts a second, small service, `discovery`. With it the applications find the server by
themselves, and a browser opens `http://tesserafin.local:8096/`. Such questions go to the whole network, and
Docker does not hand them to a container: this service is on the network of the machine (UDP ports 7359 and
5353). It knows only the port of the server, and has no volume, no media and no right on the machine.

It needs Linux. Docker Desktop, on Windows and macOS, runs containers in a virtual machine: there, use the
address. Remove the service from the Compose file if you do not want it: everything else stays the same.

**Online metadata is opt-in.** Tesserafin ships no third-party provider credential, so
**TheMovieDb, TheAudioDB and OMDb** each fetch nothing until you supply your own API
key for that provider — see
[`metadata-provider-keys.md`](../metadata-provider-keys.md) for where to get each one
and where it is stored. The three are independent, each key is optional, and
everything above works with none of them.

### What just happened / where state lives

| Volume | Holds | Backed up? |
|--------|-------|-----------|
| `tesserafin_config` → `/config` | config, plugins, SSL, logs | **Yes** |
| `tesserafin_data` → `/data` | databases, metadata, watch state | **Yes** |
| `tesserafin_cache` → `/cache` | regenerable cache | No |
| your media → `/media` (**read-only**) | your files | No (it's yours) |

Named volumes live under Docker's storage (`docker volume ls | grep tesserafin`).
**Back up `/config` + `/data`** with the scripted, verified round-trip in
[`A2-persistent-state.md`](./A2-persistent-state.md#backup-and-restore).

### Stop vs uninstall

```sh
docker compose stop        # pause the server; state kept
docker compose down        # remove the container + network; NAMED VOLUMES KEPT
docker compose down -v      # ALSO delete the named volumes — destroys all state
```

Use `down` (no `-v`) for a non-destructive teardown; only `down -v` (or deleting the
volumes) removes your server state. Take an A2 backup before any destructive step.

## NAS bind-mount variant (host folders instead of named volumes)

NAS users often want the state on a known share rather than in Docker's volume area.
Replace the `volumes:` block with host paths (placeholders — use your own):

```yaml
    volumes:
      - /volume1/docker/tesserafin/config:/config
      - /volume1/docker/tesserafin/data:/data
      - /volume1/docker/tesserafin/cache:/cache
      - /volume1/media:/media:ro
```

Unlike named volumes, **freshly-created host folders are not auto-owned by the
server's uid**. Create them and set ownership once before first start:

```sh
mkdir -p /volume1/docker/tesserafin/{config,data,cache}
# make the config/data/cache dirs writable by the server's non-root identity:
docker run --rm -v /volume1/docker/tesserafin:/w \
  busybox chown -R 10000:10000 /w/config /w/data /w/cache
```

`/media` stays owned by you and is mounted read-only. Bind paths that contain
spaces are supported (quote them). See A2 for the full permission model.

## Unraid

1. Copy the [template](../../deployment/unraid/docker-templates/tesserafin.xml) to the Unraid flash
   drive, from the Unraid terminal:
   ```sh
   curl -fsSL -o /boot/config/plugins/dockerMan/templates-user/my-Tesserafin.xml \
     https://raw.githubusercontent.com/tesserafin/tesserafin/master/deployment/unraid/docker-templates/tesserafin.xml
   ```
2. In the *Docker* tab, select *Add Container*, choose the *Tesserafin* template and set the path of
   your media.
3. Apply, then open `http://<unraid-ip>:8096/` and complete onboarding.

There are no permissions to set. Unraid makes the `config`, `data` and `cache` folders under
`/mnt/user/appdata/tesserafin`, and the server runs as `nobody:users` (`99:100`), to whom Unraid gives
them and the files of the shares. If you come from an earlier template, which ran as `10000:10000`,
give the three folders to the new identity once: `chown -R 99:100 /mnt/user/appdata/tesserafin`.

The template names the `0.4.0` image. We ran the command that Unraid's own code makes of it, on
folders with Unraid's owners and rights, but not on an Unraid server. It is not in Community
Applications, and nobody has reported a run on Unraid yet: [tell us how it went](../installation-reports.md).

## Synology DSM (Container Manager)

DSM 7.2+ with **Container Manager** installed.

1. **Select the image.** Add `ghcr.io/tesserafin/server` with the tag `0.4.0`. It needs no account.
2. **Create folders.** In *File Station*, under a `docker` shared folder create
   `tesserafin/config`, `tesserafin/data`, `tesserafin/cache`, and note your media
   share.
3. **Set permissions.** The server runs as UID/GID `10000:10000`. Give that
   identity read/write on `config`, `data`, `cache` (via SSH:
   `chown -R 10000:10000 /volume1/docker/tesserafin/{config,data,cache}`). Your
   media share is mounted read-only and can keep its own ownership.
4. **Create the container** from the image. Enable auto-restart.
5. **Port mapping.** Map host `8096` → container `8096` (TCP).
6. **Volume mapping.** Map the three folders to `/config`, `/data`, `/cache`
   (read-write) and your media share to `/media` (**read-only**).
7. **Run**, then open `http://<synology-ip>:8096/` and complete onboarding.

Notes:
- The immutable release reference does **not** auto-update; pull a new tag deliberately and
  back up first — see [`A6-versioning-and-upgrades.md`](./A6-versioning-and-upgrades.md).
- Back up `/config` + `/data` per [`A2-persistent-state.md`](./A2-persistent-state.md).
- Only DSM steps that are standard Container Manager operations are described here;
  no untested DSM-specific integrations are claimed.

## Scope / exclusions

This guide is deliberately bounded to A3. It does **not** cover: GPU / hardware
acceleration (#90), the health endpoint and structured logs (#91 — now shipped, see
[`A5-observability.md`](./A5-observability.md)), the tag/channel policy and upgrade
contract (#92 — now shipped, see
[`A6-versioning-and-upgrades.md`](./A6-versioning-and-upgrades.md)), or
TLS/reverse-proxy. Those are separate roadmap items.
