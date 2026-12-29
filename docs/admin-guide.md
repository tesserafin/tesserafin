# Tesserafin administrator guide

The single entry point for running a Tesserafin server after it is installed: knowing what
you are running, watching it, backing it up, upgrading it, and getting transcoding to behave.

**Installing** is a different document: [`docs/install.md`](./install.md).

This guide **routes**; it does not restate. Each operational area has one authoritative
document, and that document is where the exact procedure, its guarantees and its limits live.
The commands quoted here are the short ones you need at the keyboard; when a quoted command
and its authoritative document ever disagree, the document wins.

**Every command quoted here is for the container**, the only published form. Paths, service commands
and log locations of the Linux packages and of the Windows build are in
[L0](./distribution/L0-linux-packages.md) and
[`install-windows.md`](./distribution/install-windows.md).

| I need to… | Go to |
| --- | --- |
| install for the first time | [A3 — guided install](./container/A3-guided-install.md) |
| know exactly which build is running | [A6 §3 — inspecting what you are actually running](./container/A6-versioning-and-upgrades.md) |
| check whether the server is healthy | [A5 §1 — `GET /health`](./container/A5-observability.md) |
| read or ship the logs | [A5 §2 — structured logs](./container/A5-observability.md) |
| inspect remote-access network observations | [Read-only diagnostics API](./remote-access-diagnostics.md) |
| back up, or restore a backup | [A2 — backup and restore](./container/A2-persistent-state.md) |
| upgrade to a newer image | [A6 §4 — the upgrade contract](./container/A6-versioning-and-upgrades.md) |
| understand or fix transcoding | [A4 — hardware acceleration and the software fallback](./container/A4-hardware-acceleration.md) |
| understand volumes, UID/GID and permissions | [A2 §volume layout, §UID/GID](./container/A2-persistent-state.md) |
| supply provider credentials | [`docs/secret-configuration.md`](./secret-configuration.md), [`docs/metadata-provider-keys.md`](./metadata-provider-keys.md) |
| report a security problem | [`SECURITY.md`](../SECURITY.md) |

---

## 1. Know exactly what you are running

Do this **once, right after install**, and again after every upgrade. Write the digest down;
it is what makes a later problem report answerable.

```console
$ docker compose ps --format '{{.Image}}'
$ curl -fsS http://127.0.0.1:8096/health
```

The image should be referenced by an **immutable digest or an exact version tag**, never by a
mutable tag. `.env` names the exact version, and the project publishes no
mutable tag (`latest`, `stable`, `1`, `1.0`) at all — see
[`docs/versioning-policy.md`](./versioning-policy.md).

The version the image *claims* in its OCI labels, the version the application *reports*, and
the version in `/health` are proven equal by the version contract; A6 §1 and §3 explain how to
check each of them and what a disagreement would mean.

## 2. The daily signal: health and logs

`GET /health` is unauthenticated, cheap and side-effect-free, on the same port as everything
else:

```console
$ curl -i http://127.0.0.1:8096/health
{"status":"healthy","version":"0.3.0","database":"healthy"}
```

**200 means ready**, not merely "the process is alive". Before readiness the server answers
`503` with `"status":"starting"`, and all three fields are present from the very first
response, so a probe only ever parses one shape. The full status matrix — including
`unhealthy` with `"database":"unhealthy"` when the database stops answering — is
[A5 §1](./container/A5-observability.md).

Do **not** treat "the API answered" as "the server is up": a `200` on
`/System/Info/Public` can come from the startup server before the real host is running.
`/health` is the contract to probe.

Logs are JSON by default (`TESSERAFIN_LOG_FORMAT=json`), with the level set by
`TESSERAFIN_LOG_LEVEL`. A5 §2 documents the correlation scopes that let you follow a single
playback attempt end to end.

## 3. Back up — this is the only supported recovery path

Back up **before** you change anything, and on a schedule you actually keep. Recovery from a
bad upgrade is *restore the pre-upgrade backup*; it is not *re-run the old tag* (see §4).

```sh
docker/backup.sh --out /backups/tesserafin-$(date +%F).tgz \
  --config tesserafin_tesserafin_config --data tesserafin_tesserafin_data --container tesserafin
```

Compose puts the name of the folder in front of the name of a volume. The names above are those of an
installation in a folder called `tesserafin`; `docker volume ls` shows yours.

The script stops the container around the snapshot and restarts it, because SQLite is only
guaranteed consistent while the server is stopped. It writes the archive plus two sidecars —
`<archive>.sha256` and `<archive>.manifest.json` — and creates all three mode `0600` under
`umask 077`, **because the archive contains databases, users and provider keys**. Treat it as
a credential, not as a media file.

Restoring goes into *fresh* volumes, and the target must be empty unless you pass `--force`:

```sh
docker volume create tesserafin_config_restored
docker volume create tesserafin_data_restored
docker/restore.sh --archive /backups/tesserafin-2026-07-23.tgz \
  --config tesserafin_config_restored --data tesserafin_data_restored
```

Migrations apply when the server next boots on the restored volumes. The full safety contract,
each clause backed by an automated assertion in `state-roundtrip.sh`, is
[A2 §backup and restore](./container/A2-persistent-state.md).

**A backup you have never restored is a hypothesis.** Restore one into throwaway volumes once,
and confirm the server boots on it.

## 4. Upgrading

The rules that matter, before the commands:

* **A backup is required.** Not advisory — it is the only recovery path that covers everything.
* **Upgrade through minor versions**, one at a time. Skipping several in one step is not
  covered by the rehearsal.
* **Migrations run automatically** on container replacement. There is no manual migration
  command, no SQL to run, no maintenance mode.
* **Rolling the container back does not roll the database back.** Once the newer image has
  started and migrated, the older image may be unable to read the result. The server keeps the
  database as it was before the migrations:
  [how to return to the previous version](./container/A6-versioning-and-upgrades.md#return-to-the-previous-version).
* **Never `docker compose down -v` as part of an upgrade.** `down` keeps the named volumes;
  `down -v` deletes them.

The procedure is [A6 §4](./container/A6-versioning-and-upgrades.md), in outline: back up,
record the current digest, point `.env` at the new immutable reference, `docker compose pull`
then `up -d` to replace only the container, wait for `/health` to report `healthy` — not for
the container to merely exist — then confirm the version moved and the migration path ran.

The dashboard says when a newer version is published. For this the server asks GitHub for the list of
releases, once a day at most, and only when an administrator opens the dashboard. GitHub sees the address
of your server and its version, as for any request; nothing else is sent. You can turn this off in
**Dashboard → General**. The server never installs anything by itself.

If the server never becomes healthy, **do not start deleting volumes.** Read
`docker compose logs tesserafin`, then restore the pre-upgrade backup into fresh volumes and
start the previous image against those.

## 5. Transcoding and hardware acceleration

Nothing needs configuring for a working server: with no GPU, the server transcodes in software
with zero configuration. Hardware selection is re-probed by a **real trial encode on every
start**, so a `/config` volume moved from a GPU host to a GPU-less one falls back to software
and keeps transcoding.

Every start logs exactly one conclusive decision:

```bash
docker logs tesserafin 2>&1 | grep 'Hardware acceleration decision'
```

The fields (`Mode`, `Backend`, `Reason`, `CandidatesConsidered`, `CandidatesProbed`,
`ProbeFailureCategories`) are structured logging parameters, not prose. Enabling VAAPI,
forcing software mode, the device and GID settings, the security posture of exposing a render
node, and — importantly — **which backends are actually hardware-validated** are all in
[A4](./container/A4-hardware-acceleration.md). See §7 below before assuming yours is.

## 6. Triage

| Symptom | First thing to read |
| --- | --- |
| container runs, web client unreachable | `/health`; if it answers `starting`, wait — A5 §1 |
| `/health` is `unhealthy` with `"database":"unhealthy"` | the database did not answer; `docker compose logs`, then A2 §volume layout for what lives where |
| upgrade never becomes healthy | `docker compose logs tesserafin`; then restore the pre-upgrade backup — A6 §4 |
| playback fails or stutters on one file | the hardware-acceleration decision line, then A4 |
| transcoding is slower than expected | check `Mode=` in that decision line; software is the correct answer on a host with no usable GPU |
| permission errors on `/config` or `/data` | A2 §UID/GID and permission model |
| provider metadata is missing | there is **no** built-in provider credential; configure your own — `docs/metadata-provider-keys.md` |

## 7. Limits worth knowing before you rely on this

[Support levels](./support-levels.md) sorts the whole product by what you can rely on. The main limits:

* **Only VAAPI on an AMD graphics card and software transcoding are validated on real hardware.**
  QSV, NVENC, AMF, VideoToolbox, RKMPP and V4L2M2M are tested by a trial encode at start, no more.
* **Playback continues in software after a hardware failure on VAAPI with an AMD card only.** With
  another backend the viewer gets an error message, with the position kept and a button to try
  again — [how it works](./hardware-transcode-recovery.md).
* **No upgrade between two published versions exists yet.** `0.3.0` is the first supported one, and
  there is no path to it from the builds published earlier as `1.0.0` and `1.1.0`.
* **Tesserafin is not a Jellyfin drop-in.** Client, plugin and protocol compatibility is
  deliberately given up, and the server loads no plugin.
