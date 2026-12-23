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

**The public image is the `0.3.0` pre-release, `ghcr.io/tesserafin/server:0.3.0`**
(`linux/amd64` and `linux/arm64`). `.env.example` names it: copy it to `.env`, set
`TESSERAFIN_MEDIA`, then run `docker compose up -d`. It has no mutable tag such as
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

## Install with Docker Compose (canonical path — 5 steps to onboarded)

Steps are counted honestly: each is one action or one decision.

**1. Create an install folder and save the compose file.** Put the repository's
root [`docker-compose.yml`](../../docker-compose.yml) into an empty folder, e.g.
`~/tesserafin/docker-compose.yml`.

**2. Set the path of your media.** Save [`.env.example`](../../.env.example) as `.env` in the same
folder and set `TESSERAFIN_MEDIA`:

```sh
TESSERAFIN_IMAGE=ghcr.io/tesserafin/server:0.3.0
TESSERAFIN_MEDIA=/absolute/path/to/your/media
```

`TESSERAFIN_IMAGE` is required and already set. Leave `TESSERAFIN_MEDIA` unset to start with an empty
`./media`.

**3. Start the server.**

```sh
docker compose up -d
```

This pulls the image and boots. Fresh named volumes for `/config`, `/data` and
`/cache` are created automatically with the correct `10000:10000` ownership — no
manual `chown`.

**4. Open the web UI.** Browse to `http://<host-ip>:8096/` (or
`http://localhost:8096/` on the same machine). The server redirects `/` to
`/web/` and serves the Tesserafin Web client from the same origin and the same
port as the API.

**5. Complete first-run onboarding.** In the browser wizard: pick your language →
create your admin username + password → add a media library (type *Movies*, folder
`/media`) → finish. You now have a running, onboarded server.

That is the whole path: **5 numbered steps** after the one-time prerequisites.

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
3. The server runs as UID/GID `10000:10000`. Give that identity read and write access to the
   `config`, `data` and `cache` folders before the first start.
4. Apply, then open `http://<unraid-ip>:8096/` and complete onboarding.

The template names the `0.3.0` image. It is not in Community Applications, and nobody has reported a
run on Unraid yet: [tell us how it went](../installation-reports.md).

## Synology DSM (Container Manager)

DSM 7.2+ with **Container Manager** installed.

1. **Select the image.** Add `ghcr.io/tesserafin/server` with the tag `0.3.0`. It needs no account.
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
