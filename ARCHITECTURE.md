# Tesserafin Architecture

This document describes how the Tesserafin **server** is put together: the media
pipeline (scan → metadata → playback decision → transcode → stream), the
boundaries between projects, and where the fork deliberately diverges from
upstream Jellyfin. It is written for a new contributor who wants a map before
diving into the source.

It covers the "what and where". The product the server is built for is described
in [`docs/product-ambition.md`](docs/product-ambition.md) (in French), and
current work in [the roadmap](https://github.com/tesserafin/tesserafin/issues/129).

> **Naming note.** The codebase was renamed twice: `Jellyfin.*`/`MediaBrowser.*`/`Emby.*`
> → `Reefin.*` → **`Tesserafin.*`**. Namespaces, assemblies and environment
> variables are now all `Tesserafin*`/`TESSERAFIN_*`. A few residues are
> intentional: some records in `docs/` still say "Reefin", the analyzer
> diagnostic id is `JF0001`, and `jellyfin-ffmpeg` names the real upstream build.

---

## 1. What Tesserafin is

Tesserafin is a self-hosted media system: you run the server on hardware you
control, it indexes your library, fetches metadata, and transcodes on demand to
stream to your own devices. It is a fork of
[Jellyfin](https://github.com/jellyfin/jellyfin) (itself descended from Emby
3.5.2), licensed GPL-2.0-or-later.

Tesserafin is an **independent** project. It does **not** claim product or
protocol compatibility with Jellyfin, is **not** compatible with Jellyfin clients
or plugins, and is neither endorsed by nor affiliated with the Jellyfin project.
See [`NOTICE`](NOTICE) for the full fork attribution. This is a deliberate design
freedom: it is what lets the internals below be rewritten without preserving
upstream wire formats. A Jellyfin library can be imported once, by
`Tesserafin.Adoption`.

The whole product today is **server + bundled browser client** ([Tesserafin
Web](https://github.com/tesserafin/tesserafin-web), a separate repository, served
on the same origin and port). Native mobile and TV clients are roadmap items.

### Tech stack at a glance

| | |
|---|---|
| Language / runtime | C# on **.NET 10** (`global.json` pins the SDK) |
| Web framework | ASP.NET Core (Kestrel), MVC controllers |
| Persistence | **EF Core** behind a provider abstraction; SQLite is the only provider today |
| Media | `ffmpeg` (the `jellyfin-ffmpeg` build), SkiaSharp for images |
| Shape | **Modular monolith**: one process, many bounded projects. No microservices. |
| Version | `SharedVersion.cs`; server and web share the number |

---

## 2. Design principles

1. **Modular monolith, not microservices.** Everything runs in one process, but
   the code is split into many projects with an enforced dependency direction.
   Boundaries are checked by the build and by tests (see §8), not by convention.
2. **Decisions before I/O.** Playback is decided by a pure domain that reads no
   file, no database and no request, and never touches ffmpeg. Adapters live at
   the edges (see §5).
3. **One owner per job.** Upstream's two largest classes, `LibraryManager` and
   `BaseItem`, are being taken apart into narrow services resolved by DI. Each
   write to the library has one owner (see §4), and entities hold no static
   service.
4. **One path, no fallback.** There are no users to migrate yet, so a new path
   replaces the old one and the old one is deleted. Nothing is kept for
   compatibility.
5. **Explain, don't just decide.** Playback decisions and hardware selection
   carry a *causal reason trace*, so "why did this transcode?" is answerable.

---

## 3. Module map

Projects fall into two roots. **The repository root** holds the larger projects,
partly inherited; **`src/`** holds the newer leaf libraries. The matching tests
are in `tests/`.

### Root projects

| Project | Responsibility |
|---|---|
| `Tesserafin.Server` | Entry point (`Program.cs`), Kestrel and DI composition, serving the web client. |
| `Tesserafin.Server.Core` | The application host (`ApplicationHost`), the library services, file resolvers, scheduled tasks, plugin manager, session manager. |
| `Tesserafin.Server.Implementations` | Repositories and services over the item store (`BaseItemRepository`, `ItemPersistenceService`, people, chapters, streams). |
| `Tesserafin.Controller` | Core **contracts**: the `BaseItem` entities, the library ports, provider interfaces, `EncodingHelper`, `StreamState`, hardware-selection types. |
| `Tesserafin.Model` | DTOs and enums shared across layers. |
| `Tesserafin.Api` | Controllers, authentication handlers and policies, middleware, WebSocket transport. |
| `Tesserafin.Providers` | Metadata and image **orchestration** (`ProviderManager`, `MetadataService`), the built-in online providers, media probing. |
| `Tesserafin.LocalMetadata` / `Tesserafin.XbmcMetadata` | Local metadata: collection and playlist XML, and Kodi `.nfo` reading and writing. |
| `Tesserafin.Naming` | Pure filename and path parser (episode, season, movie, stack). No database. |
| `Tesserafin.MediaEncoding` | Playback planning and the transcoding engine: `PlaybackSessionPlanner`, `TranscodeManager`, `MediaEncoder`, ffmpeg process control. |
| `Tesserafin.Data` | Shared POCO entities, enums, interfaces, query objects and event args. No EF Core dependency. |
| `Tesserafin.Common` / `Tesserafin.Photos` | Small shared utilities; photo-library support. |

### `src/` projects

| Project | Responsibility |
|---|---|
| `Tesserafin.Playback.Decision` | The pure decision **domain** (immutable model, no I/O). |
| `Tesserafin.Playback.Engine` | The decision **engine** (`IPlaybackEngine.Decide`). |
| `Tesserafin.Playback.Execution` | Projects a decision into a frozen **execution plan**. |
| `Tesserafin.Playback.Dlna` | Projects a media source of the server into the domain's `MediaSourceSnapshot`. |
| `Tesserafin.Database` (`.Implementations`, `.Providers.Sqlite`) | The **EF Core** data layer: `TesserafinDbContext` and its provider. |
| `Tesserafin.Adoption` | One-time import from an existing Jellyfin server. |
| `Tesserafin.MediaEncoding.Hls` / `.Keyframes` | HLS playlist generation and keyframe extraction. |
| `Tesserafin.Drawing` / `.Drawing.Skia` | Image processing and the SkiaSharp encoder. |
| `Tesserafin.LiveTv` | Tuners, guide data, recordings. |
| `Tesserafin.Networking` / `Tesserafin.Extensions` | Network discovery and address handling; shared extension methods. |
| `Tesserafin.CodeAnalysis` | The repository's own Roslyn analyzer (§8). |

---

## 4. The media pipeline, end to end

```
   ┌───────────┐   ┌────────────┐   ┌───────────────┐   ┌────────────┐
   │  1. SCAN  │──▶│ 2. METADATA│──▶│   DATABASE    │   │  playback  │
   │  library  │   │  + probe   │   │   (EF Core)   │   │  request   │
   └───────────┘   └────────────┘   └───────┬───────┘   └─────┬──────┘
                                            │                 │
                                            ▼                 ▼
                        ┌───────────────────────────────────────────┐
                        │  3. DECISION  direct play, remux or       │
                        │     transcode, with the reasons           │
                        └───────────────────┬───────────────────────┘
                                            ▼
                        ┌───────────────────────────────────────────┐
                        │  4. EXECUTION PLAN, kept by the session   │
                        └───────────────────┬───────────────────────┘
                                            ▼
                        ┌───────────────────────────────────────────┐
                        │  5. TRANSCODE  ffmpeg + hardware          │
                        │  6. DELIVERY   file, HLS or progressive   │
                        └───────────────────────────────────────────┘
```

### Stage 1 — Library scan

- `ILibraryScanCoordinator` accepts scan requests. `RequestScan()` queues
  `RefreshMediaLibraryTask`; full scans, top-level refreshes and changes to the
  library definitions all go through one traversal slot, one at a time.
- `LibraryScanTraversal` refreshes the top-level folders, drops collection
  folders that are gone, then walks the whole tree. The coordinator pauses file
  monitoring around it, and stops cleanly at shutdown: queued work is cancelled
  and joined.
- `IItemResolutionService` hands each path to ordered `IItemResolver`s
  (`MovieResolver`, `EpisodeResolver`, `SeriesResolver`, `AudioResolver`, …),
  which turn it into a `BaseItem`. `IResolverIgnoreRule`s skip junk.
- Names are interpreted in `Tesserafin.Naming` (`VideoResolver`, `StackResolver`,
  `EpisodePathParser`, `CleanDateTimeParser`, …), wrapped by `IItemNamingService`.
- `ILibraryPostScanTask`s (`GenresPostScanTask`, `StudiosPostScanTask`, …) run
  last. One that fails is logged and the next one runs.

### Who owns what in the library

`LibraryManager` keeps the catalogue queries. Everything that changes the library
goes through a narrower port, in `Tesserafin.Controller/Library/` unless noted:

| Port | Owns |
|---|---|
| `ILibraryScanCoordinator` | Scans, the traversal slot, and the pause of file monitoring. |
| `ILibraryStructureReader`, `ILibraryStructureCommands` | Reading, and changing, the library definitions and their paths. |
| `ILibraryItemOptions` | The options that apply to an item, and the content type a folder inherits. |
| `IItemResolutionService` | From a path to a typed item; shortcuts; trailers and extras found on disk. |
| `IItemWriteCommands` | Creating and updating items, versions, extras and links. |
| `IItemDeletionCommands` | Deleting an item with its files and metadata, promoting an alternate version, rerouting playlist references. |
| `IItemImageService` | Preparing image changes and committing them. |
| `IItemMetadataExporter` (`Providers/`) | Writing sidecar files (`.nfo`, XML). |
| `IItemChangePublisher`, `IItemChangeEvents` | Announcing a change, and subscribing to them. |
| `INamedItemCatalog` | Reading artists, studios, genres and years. |
| `IItemPeopleService`, `IItemPeopleCommands` | Reading, and replacing, people and credits. |
| `IItemAccessService`, `IItemQueryScopeService` | Which items a user may see. |
| `IUserViewCatalog`, `IUserViewFactory` | The library views of a user's home. |
| `IPlaybackIntroService` | The intros to play before an item. |

The same rules hold for all of them:

- **Save, then tell.** A write is one SQL transaction. The cache is updated after
  the commit, and one notification follows. A failed save publishes nothing; a
  failed cache update evicts the items instead of leaving them stale.
- **Work on copies.** Changes are staged on copies of the cached entities, so a
  failure does not leave a half-changed entity in the cache.
- **Files and rows are not one transaction.** Deleting files, writing sidecars and
  creating folders can succeed before a later step fails. A command reconciles
  what it can and reports the first error. Removing a library or a path never
  deletes media.
- **Reading never creates.** Looking up a genre, a person or a shortcut target
  that does not exist returns nothing; only a write command creates it.
- **Cancelling stops the queue, not the surgery.** A request can be cancelled
  while it waits. Once a deletion or a change of structure has begun, it finishes
  before the cancellation is reported.
- **Notifications are in-process.** They are synchronous, and an observer that
  fails is logged without affecting the write or the others. There is no replay.

### Stage 2 — Metadata and media probing

- Contracts live in `Tesserafin.Controller/Providers/`: `ILocalMetadataProvider`,
  `IRemoteMetadataProvider`, `ILocalImageProvider`, `IRemoteImageProvider`,
  `IMetadataService`, `IMetadataSaver`.
- `ProviderManager` (`Tesserafin.Providers/Manager/`) orders the providers
  **local first, then remote**, and drives `RefreshSingleItem` and
  `RefreshFullItem`. Refreshes are queued by `RefreshPriority`. `MetadataService`
  is the base for each item type.
- Local providers are `Tesserafin.XbmcMetadata` (Kodi `.nfo`) and
  `Tesserafin.LocalMetadata` (XML). Facts taken from the media file come from
  `Tesserafin.Providers/MediaInfo/` (`ProbeProvider`, `FFProbeVideoInfo`, embedded
  images).

### Persistence

- `src/Tesserafin.Database` holds `TesserafinDbContext`, all EF configuration, the
  migrations, and the provider abstraction. A provider is found by its
  `TesserafinDatabaseProviderKeyAttribute`, which leaves room for PostgreSQL.
- The repositories that use it are in `Tesserafin.Server.Implementations/Item/`
  (`BaseItemRepository`, `ItemPersistenceService`, `PeopleRepository`,
  `ChapterRepository`, `MediaStreamRepository`), over an
  `IDbContextFactory<TesserafinDbContext>`.
- `Tesserafin.Data` is **not** the EF layer: it holds the shared entities and query
  objects. The dependency goes from persistence to shared values, never back.
  `Data`, `Model` and `Controller` do not reach EF Core, directly or not.

### Stages 3 and 4 — Playback decision and execution

See §5.

### Stage 5 — Transcode

- `TranscodeManager` (`Tesserafin.MediaEncoding/Transcoding/`) owns the registry of
  live jobs and the per-output locks. `StartFfMpeg` registers the job, then starts
  the process under the registry lock, and owns its input, logging, cancellation
  and clean-up. `StopTranscodingJobs` ends them; idle jobs are reaped when
  playback pings stop.
- `EncodingHelper` builds an `FfmpegCommand`: executable, argument line, child
  environment and working directory. Driver settings travel with the command that
  needs them; the server's own environment is never changed.
- Every ffmpeg and ffprobe process starts through `IFfmpegProcessRunner`. It
  drains the output streams, closes or feeds the input, applies the deadline, and
  joins the process before returning.
- Extracted subtitles, attachments and images are produced in a private staging
  folder, checked, then renamed into the cache. A failed extraction never becomes
  a cache hit. `FfmpegImageScheduler` limits how many images are extracted at once.

**Hardware acceleration** is decided once, at startup, with types in
`Tesserafin.Controller/MediaEncoding/`:

- `HardwareBackendCatalog` lists the candidates in priority order (NVENC, QSV, AMF,
  VAAPI, VideoToolbox, RKMPP, V4L2M2M).
- `HardwareSelectionPlanner.Decide(...)` returns a `HardwareSelectionDecision`: the
  chosen backend, the reason, and why each other candidate failed. A backend is
  chosen only after `HardwareBackendProbe` has run a **real trial encode** with it.
- Capabilities are a typed `HardwareCapabilitySnapshot`. Each vendor has its own
  renderer (`Nvidia/`, `Qsv/`, `Vaapi/`, `Amf/`, `Rkmpp/`, `VideoToolbox/`,
  `Software/`).
- A transcode that fails in hardware can be restarted in software
  (`TranscodeFallbackPlanner`).

### Stage 6 — Delivery

A session's media is read from the session's own routes, under
`Playback/Sessions/{id}/`:

| Route | Served by | For |
|---|---|---|
| `File` | `PlaybackSessionFilesController` | Direct play: the file as it is, with byte ranges. |
| `Hls/main.m3u8`, `Hls/live.m3u8` and their segments | `DynamicHlsController` | Remux and transcode; `live` for Live TV. |
| `Progressive.{container}` | `PlaybackSessionProgressiveController` | A client that declares no HLS output. |

VOD playlists are cut at real keyframes: `Tesserafin.MediaEncoding.Keyframes` reads
them (ffprobe, Matroska) and `Tesserafin.MediaEncoding.Hls` caches them and writes
the playlist.

### Images

`IImageProcessor` (`src/Tesserafin.Drawing`) decides sizes and formats and
delegates to an `IImageEncoder`: `SkiaEncoder` when SkiaSharp is available, else
`NullImageEncoder`. It also builds collages, splash screens and watched
indicators.

---

## 5. Playback — the core divergence

Upstream Jellyfin decides between Direct Play, Direct Stream and Transcode inside
a monolithic `StreamBuilder`, tightly coupled to DLNA types (`DeviceProfile`,
`MediaOptions`, `StreamInfo`) and a `[Flags] TranscodeReason` bitfield. Tesserafin
has none of it. A playback session is a resource, and one engine plans it:

```
 POST Playback/Sessions
 (ClientCapabilities, PlaybackConstraints)
        │
        ▼
 ┌────────────────────────┐   ┌────────────┐   ┌────────────────┐
 │ PlaybackSessionPlanner │──▶│   Engine   │──▶│   Execution    │
 │                        │   │  .Decide() │   │  (plan builder)│
 └───────────┬────────────┘   └────────────┘   └───────┬────────┘
             │ cannot be executed                      │ kept with the session
             ▼                                         ▼
    422 and the reason          GET Playback/Sessions/{id}/File, Hls, Progressive
```

- **The client declares, the server decides.** `POST` and `PUT Playback/Sessions`
  carry the client's `ClientCapabilities` and `PlaybackConstraints`. No client is
  recognised by name, and no DLNA `DeviceProfile` takes part in the decision.
- **`Tesserafin.Playback.Decision`** is the domain: immutable records with no DLNA,
  I/O or database dependency. `PlaybackMethod` is `DirectPlay`, `Remux` or
  `Transcode`. A `PlaybackDecision` is built only through validating factories, so
  an illegal state (a direct play with transforms) cannot be written. Its
  `ReasonNode` tree says *why* this method was chosen.
- **`Tesserafin.Playback.Engine`** has one entry point,
  `IPlaybackEngine.Decide(context, capabilities, sources, constraints)`. It selects
  the source and the streams, and handles codecs, levels, bit depth, bitrate and
  resolution limits, HDR and subtitles.
- **`Tesserafin.Playback.Execution`** turns a viable decision into a frozen
  `PlaybackExecutionPlan`. It copies the decision and never decides again; when a
  piece is missing it refuses.
- **`PlaybackSessionPlanner`** (`Tesserafin.MediaEncoding/Playback/`) connects them for
  every session: a library file, a Live TV channel or a recording. `SessionSource` says
  what a session reads and `ExecutablePlan` what this server executes: a stream copy, or
  a transcode to H.264 and AAC. When the engine picks another output, it is asked again
  without it; what still cannot be executed is refused with a `PlaybackSessionRefusal`.
- **`EnginePlanEncodingRequest.Build`** writes the executor's input from the plan
  alone. What the client sends on a media request is compared with the session,
  never read as an encoding option.
- **`PlaybackSessionDeliveryGuard`** is asked on every media request. A session
  that was deleted, replaced or expired, an item its owner may no longer see, and a
  disabled account all stop being served at the next request.

---

## 6. Server host and API

- **Entry point:** `Tesserafin.Server/Program.cs` parses the options, sets up
  Serilog and the application paths, and runs the migrations
  (`TesserafinMigrationService`). While the real host builds, `SetupServer` answers
  requests with the startup state.
- **Composition:** `CoreAppHost` extends `ApplicationHost`
  (`Tesserafin.Server.Core`) on the generic .NET host. The executable registers the
  image encoder, users, devices, authentication and the HTTP services; the base
  class registers the core services; plugins come last. `Server.Core` does not
  depend on `Api`: only the executable references both.
- **Plugins** are loaded **in-process** by `PluginManager`. The online providers
  (TMDb, TVmaze, OMDb, MusicBrainz, TheAudioDB, ListenBrainz, Studio Images) are
  compiled in. The proposed replacement runs extensions out of process:
  [RFC-0011](https://github.com/tesserafin/tesserafin-web/blob/main/docs/tesserafin/RFC-0011-extension-platform-v2.md).
- **API:** MVC controllers in `Tesserafin.Api`. Authentication is a **custom
  scheme** (`CustomAuthenticationHandler`, a token in the `Authorization` header),
  **not** JWT, with named policies in `Tesserafin.Common/Api/Policies.cs`. A media
  URL carries a playback capability limited to its session instead of the user's
  token ([contract](docs/playback-credential-server-contract.md)); a WebSocket is
  opened with a one-time ticket.
- **OpenAPI** is generated with Swashbuckle. The contract is **committed and
  pinned**: `openapi/openapi.json` and its fingerprint
  `openapi/contract.lock.json`, regenerated only by `ci/openapi-generate.sh`. CI
  checks it byte for byte and for compatibility. See
  [`docs/openapi-contract.md`](docs/openapi-contract.md).
- **Web client:** the server serves the bundled Tesserafin Web files at `/web`
  (port `8096`) and redirects `/` to it.

---

## 7. Observability

Three nested identifiers make a playback problem traceable end to end:

- **`RequestId`** is one HTTP round trip. The server creates it, or joins the
  caller's trace, logs it on every line of the request and returns it as
  `X-Request-Id`. Outside a request it is empty: diagnostics never invent one.
- **`PlaybackAttemptId`** is one attempt to play. The client creates it and repeats
  it on every request of the attempt, retries included. The server treats it as
  opaque text.
- **`PlaybackSessionId`** is the session. The server creates it, and a session is
  ended by it alone, so a late `DELETE` cannot end a newer session.
  `PlaySessionId` names the media stream inside it.

None of them grants access to anything.

The production surface is deliberately small: an anonymous `GET /health` with a
database probe, and structured JSON logs. Prometheus metrics are opt-in
(`EnableMetrics`). See
[`docs/container/A5-observability.md`](docs/container/A5-observability.md).

---

## 8. Module boundaries and engineering standards

- `Directory.Build.props` sets `Nullable=enable`, `TreatWarningsAsErrors=true` and
  `AllEnabledByDefault` analysis in Debug. `src/Directory.Build.props` adds the
  banned-API, IDisposable, StyleCop, Serilog and multithreading analyzers.
- **`BannedSymbols.txt`** forbids error-prone APIs: `Task<T>.Result`, and comparing
  a `Guid` with `==`, `!=` or `Equals(object)`.
- **`src/Tesserafin.CodeAnalysis`** is our own analyzer (rule `JF0001`): it flags a
  synchronous `using` on something created asynchronously.
- **`DependencyRulesTests`** keeps the direction of the dependencies: the contracts
  do not reach the database, the core does not reach the API, the playback domain
  reaches nothing, entities hold no static service. `HttpCompositionBoundaryTests`
  checks the composition on a booted host.
- **Constructor cycles** between services are being removed. The ones that remain
  are visible as `Lazy<T>` registrations in `ApplicationHost`.
- **Breaking changes are allowed** before 1.0 ([`AGENTS.md`](AGENTS.md)). The ABI
  job reports them without failing.

---

## 9. Divergences from upstream Jellyfin

For a contributor coming from Jellyfin, the things that are *different*:

1. **Identity and compatibility.** Every namespace, assembly and environment
   variable is renamed. Tesserafin gives up Jellyfin client, plugin and protocol
   compatibility.
2. **Playback rewritten (§5).** `StreamBuilder` and the `PlaybackInfo` route are
   gone. Sessions are planned by one engine from declared capabilities, and each
   session serves its own media.
3. **Hardware acceleration rewritten.** One selection at startup, proven by a trial
   encode, instead of global capability lists and inline selection in
   `EncodingHelper`.
4. **Transcoded output is H.264 and AAC only.** HEVC and AV1 are copied, never
   encoded.
5. **The library has owners (§4).** `LibraryManager` and `BaseItem` are split into
   DI services; entities hold no static service.
6. **SyncPlay is removed.**
7. **Pinned OpenAPI contract**, checked byte for byte in CI, and a generated SDK for
   the web client.
8. **Enforced boundaries**: our own analyzer, banned symbols and architecture tests.

What is intentionally **kept from upstream**: the modular-monolith shape, C#/.NET,
and the `jellyfin-ffmpeg` build.

---

## 10. Where to look next

| I want to understand… | Start here |
|---|---|
| A library scan | `Tesserafin.Server.Core/Library/LibraryScanCoordinator.cs`, `LibraryScanTraversal.cs` |
| A change to an item | `Tesserafin.Server.Core/Library/ItemWriteCommands.cs` |
| Metadata fetching | `Tesserafin.Providers/Manager/ProviderManager.cs` |
| Why something transcodes | `src/Tesserafin.Playback.Engine/PlaybackEngine.cs`, `Tesserafin.MediaEncoding/Playback/PlaybackSessionPlanner.cs` |
| How a stream is produced | `Tesserafin.Api/Controllers/DynamicHlsController.PlaybackSessions.cs`, `Tesserafin.MediaEncoding/Transcoding/TranscodeManager.cs` |
| Hardware acceleration | `Tesserafin.Controller/MediaEncoding/HardwareSelectionPlanner.cs` |
| Host and DI startup | `Tesserafin.Server/Program.cs`, `Tesserafin.Server.Core/ApplicationHost.cs` |
| Content packs | [`docs/content-pack-contract.md`](docs/content-pack-contract.md) |
| Building and testing | [`BUILDING.md`](BUILDING.md), [`docs/local-ci.md`](docs/local-ci.md) |
