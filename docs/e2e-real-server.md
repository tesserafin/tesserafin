# A real server for browser tests

`ci/serve-e2e.sh` starts a Tesserafin server that a browser can reach: bound to a TCP port, serving a
web build, with an administrator, a restricted user and four small libraries. It keeps everything in a
temporary folder, which it removes on exit.

The integration tests run the server in process, without a socket, so no browser can use them.

## Requirements

| Tool | Use |
| --- | --- |
| .NET SDK (`global.json`) | builds and runs the server |
| `ffmpeg`, `ffprobe` | make the media files and check them; none is committed |
| `curl`, `python3` | calls to the API |
| a web build | `npm ci && npm run build:production` in `tesserafin-web` writes it to `dist/` |

## Usage

```bash
# Hold the server up until Ctrl-C; the script prints its address and the variables the specs read
./ci/serve-e2e.sh --webdir ../tesserafin-web/dist

# Run a command against it, then stop. The exit status is that of the command.
./ci/serve-e2e.sh --webdir ../tesserafin-web/dist \
    --exec 'cd ../tesserafin-web && npx playwright test'
```

`./ci/serve-e2e.sh --help` lists the options and the media files. The specs run one at a time against a
server. To go faster, start several servers, each on a free port of its own, and give each a part of the
specs. After a first build, add `--no-build`.

| Variable | Default |
| --- | --- |
| `TESSERAFIN_E2E_BASE_URL` | exported: `http://127.0.0.1:<port>` |
| `TESSERAFIN_E2E_USER`, `TESSERAFIN_E2E_PASSWORD` | `smokeadmin`, `smokepass123` |
| `TESSERAFIN_E2E_RESTRICTED_USER`, `TESSERAFIN_E2E_RESTRICTED_PASSWORD` | `smokerestricted`, `restrictedpass123` |
| `TESSERAFIN_E2E_RESTRICTED_LIBRARY_ID` | exported: the library the restricted user may not see |

The specs find libraries and items by name, count and order. A change to the media files goes with a
change to `tests/e2e` in `tesserafin-web`.

## Worth knowing

- **The port comes from `network.xml`.** The server ignores `ASPNETCORE_URLS` and `--urls`.
- **`/System/Info/Public` does not tell that the server is ready.** While the server starts, a small page
  listens on the same port and answers that address too; everything else gets 503. The script waits for
  `/Startup/User`.
- **The token goes inside the `Authorization` header**: `MediaBrowser Client="…", Device="…",
  DeviceId="…", Version="…", Token="…"`. `X-Emby-Token` is not read by default.
- **One session per device id.** Signing in again with a device id already in use ends its previous
  session: give each script its own.
- **Limits and encoders.** The script raises the limit on sign-ins per minute, which the specs would
  reach, and turns hardware encoding off so that results do not depend on the machine.
