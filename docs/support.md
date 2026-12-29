# Getting help with Tesserafin

Where to bring a problem, what to include, and what this project does and does not promise in
return.

Tesserafin `0.4.0` is a public pre-release. Everything below describes the channels that
exist today; none of it is a support contract, and none of it is a commitment on anyone's time.

## The channels

There are exactly two, and they are not interchangeable.

| What you have | Where it goes |
| --- | --- |
| A suspected **security vulnerability** | The repository's **Security** tab → *Report a vulnerability*. Never a public issue. See [`SECURITY.md`](../SECURITY.md). |
| Anything else — a crash, a rendering defect, a broken playback path, a documentation error, a feature request | A **public issue** in the repository the problem belongs to |

Server, container, packaging, API: [tesserafin issues](https://github.com/tesserafin/tesserafin/issues).
Browser client and UI: [tesserafin-web issues](https://github.com/tesserafin/tesserafin-web/issues).

Successful, partial and failed installation runs can use the
[installation report form and guide](installation-reports.md). These are ordinary
public issues; no bug is required to share a result.

If you are unsure whether something has security impact, **use the private form**. A maintainer
will move it to a public issue if it turns out not to.

**There is no other channel.** No support email, no chat server, no forum, no ticketing system,
no phone number. Discussions are not enabled on either repository. If you find a Tesserafin
"support" channel somewhere else, it is not operated by this project.

**Do not route Tesserafin problems to Jellyfin.** Tesserafin is a fork, but it is an independent
project with no product or protocol compatibility claim. Jellyfin's issue tracker, forums and
security contacts are not Tesserafin's, and no upstream response time or support promise applies
here.

## What to include in a bug report

Most reports that stall do so because one of these is missing:

* **The exact build you are running.** For the container, a digest or an immutable version
  tag, not "latest" — `docker compose ps --format '{{.Image}}'`; see
  [the admin guide](./admin-guide.md#1-know-exactly-what-you-are-running). For a build from
  source, the commit.
* **What `/health` says** — `curl -fsS http://127.0.0.1:8096/health`. The three fields
  distinguish "still starting" from "the database is not answering" from "startup failed".
* **The relevant logs**, not the whole file. For playback and transcoding problems the decisive
  line is usually the hardware-acceleration decision:
  `docker logs tesserafin 2>&1 | grep 'Hardware acceleration decision'`.
* **What you did, what happened, what you expected.**
* **Whether it reproduces from a clean start**, if you can tell.

**Redact before you paste.** Logs and diagnostics can carry paths, file names and identifiers
from your own library. Nothing obliges you to share more than you want to.

## What to expect

* **Security reports** have stated targets in [`SECURITY.md`](../SECURITY.md): 7 days to
  acknowledge, 14 days to an initial assessment, coordinated updates, and disclosure timing
  agreed with the reporter. Those are **targets, not guarantees**.
* **Everything else is best-effort.** Tesserafin is maintained by volunteers and makes no
  contractual commitment of anyone's time. There is no SLA, no triage rota and no
  guaranteed response.
* **Report against `0.4.0` or `master`.** The builds published earlier as `1.0.0` and `1.1.0` are
  unsupported — see [`docs/versioning-policy.md`](./versioning-policy.md).

## Before reporting, check whether it is a known limit

[Support levels](./support-levels.md) says what is supported, what is in beta and what has no commitment.

Several behaviours are documented as limits rather than defects, and reporting them again does
not move them. The list is in §7 of [the admin guide](./admin-guide.md).
