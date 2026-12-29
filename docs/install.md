# Install Tesserafin

**Tesserafin `0.4.0` is a public pre-release, published as a container image only:
`ghcr.io/tesserafin/server:0.4.0`.** The image includes Tesserafin Web, which you open in a
browser. There is no desktop, mobile or TV application to install.

| Your environment | What is published | Where to start |
| --- | --- | --- |
| Linux host or NAS with Docker | `0.4.0`, for `amd64` and `arm64` | [Docker and NAS guide](container/A3-guided-install.md) |
| Linux without Docker | nothing yet | [Linux packages](distribution/L0-linux-packages.md): how the `.deb`, `.rpm` and `.tar.gz` are built and what they were tested on |
| Windows x64 | nothing yet | [Windows](distribution/install-windows.md): how the ZIP and the MSI behave |

The guide covers Unraid and Synology DSM, but it does not certify every NAS model. The builds
published earlier as `1.0.0` and `1.1.0` are unsupported and no longer available; see the
[versioning policy](versioning-policy.md).

## Docker and NAS

On Linux, one command asks where your films are, finds a free port, starts the server and says the address
to open:

```sh
curl -fsSL https://raw.githubusercontent.com/tesserafin/tesserafin/master/install.sh | sh
```

[The guide](container/A3-guided-install.md) says what it does, and how to do the same by hand with the
[Compose file](../docker-compose.yml) alone.

The image is `ghcr.io/tesserafin/server:0.4.0`. There is no tag such as `latest` that
moves to a newer version by itself: you choose when to change it.

Named volumes keep the configuration and the data when the container is replaced. Your media is
mounted read-only. Keep a first installation on a trusted local network: no setting of the wizard
configures HTTPS, a firewall or a router for public access.

## First connection and troubleshooting

Open `http://localhost:8096/` on the server machine, or use its local address from
another device. Use your configured port or base path if you changed them.

The server also has a name on the home network, except with Docker Desktop:
`http://tesserafin.local:8096/`. Windows, macOS, iOS and recent Android devices know how to
look for such a name; if yours does not, use the address. A second server of the same network
is `tesserafin-2.local`; the log says which name a server took. **Enable Auto Discovery**, in
the network settings of the dashboard, turns it off; with Docker, remove the service `discovery`
from the Compose file instead.

A new server takes you to the setup wizard: language, administrator account
and first library. [The user guide](user-guide.md) describes the next steps.
Metadata providers need your own optional credentials; see
[provider configuration](metadata-provider-keys.md).

[Share your installation results](installation-reports.md), whether the setup
worked, failed or remains incomplete. Reports from native ARM64 and NAS machines
help the most.

| Symptom | Check |
| --- | --- |
| Connection refused | The container's status, the configured address and port, and the host's firewall. |
| `503` while starting | Let the migrations finish. Read the logs if the start fails or does not progress. |
| API documentation instead of the wizard | The image does not include Tesserafin Web. Check that `docker-compose.yml` and `.env` name the public image. |
| Permission denied for state or media | The server runs as user `10000`. See [the permission model](container/A2-persistent-state.md). |

After setup, use [the administrator guide](admin-guide.md) for health, logs, backup and upgrades. Back
up before you replace an image: an older version may be unable to read a migrated database. Do not use
`docker compose down -v` for an upgrade, it deletes the volumes. For problems, see
[support](support.md).
