# Jellyfin import: server contract (RFC-0010, slice S2)

Design: [RFC-0010](https://github.com/tesserafin/tesserafin-web/blob/main/docs/tesserafin/RFC-0010-assisted-jellyfin-import.md).
Tracker: [#144](https://github.com/tesserafin/tesserafin/issues/144).

S2 covers **capture and plan only**. Nothing in this slice writes to accounts or user data.
Apply, the journal, rollback, account creation and the final report follow in S4.

All routes are administrator-only (`RequiresElevation`), under `/Adoption/Jellyfin/Sessions`.
Refusals return `400` (bad input) or `409` (wrong state) as a problem document, with a fixed
code in `detail`. A code never contains source data.

## Flow

| Step | Route | Result |
| --- | --- | --- |
| Connect | `POST /Adoption/Jellyfin/Sessions` `{ServerUrl, ApiKey}` | `202`, session in `Capturing` |
| Wait | `GET /Adoption/Jellyfin/Sessions/{id}` | `Captured` (accounts, libraries, `SuggestedMapping`) or `Failed` (`Failure`) |
| Map + plan | `PUT /Adoption/Jellyfin/Sessions/{id}/Plan` with an `AdoptionMappingDto` | `200` plan summary with `Sha256`, state `Planned` |
| Review | `GET …/{id}/Plan`, `GET …/{id}/Plan/Records?sourceUserId=&category=&startIndex=&limit=` | summary; paged records (at most 500 per page) |
| Resume | `GET /Adoption/Jellyfin/Sessions` | sessions, newest first |
| Discard | `DELETE …/{id}` | `204`; stops a running capture |

`PUT …/Plan` can be repeated. Each call rebuilds the plan from the stored capture, the mapping
and the **current** Tesserafin state, and replaces the digest. S4's apply will require the digest
the administrator reviewed.

## Connect

- `ServerUrl`: `http` or `https`, no credentials, query or fragment. Plain `http` is accepted only
  for local addresses: loopback, private, link-local and unique-local IPs, `localhost`,
  single-label names (a Docker service name, for example), and `.local`, `.lan`, `.internal`,
  `.home.arpa`. Anything else needs `https` (`source-url-https-required`).
- `ApiKey`: a Jellyfin administrator API key (Jellyfin Dashboard → API keys). It is kept in
  memory **for the capture only**, sent as `Authorization: MediaBrowser Token="…"`, and never
  stored, logged or returned. `/System/Info/Public` is read **without** the key, so a server that
  is not a supported Jellyfin never receives it.
- One capture runs at a time (`409 capture-already-running`). The capture's time budget is 30 minutes.
  Sessions older than 30 days are deleted when a new one starts.

## Capture failures (`Failure`)

`Unreachable`, `Unauthorized` (wrong or non-admin key), `NotJellyfin`, `UnsupportedVersion`
(only **10.11.x** and **12.x**), `SourceChanged` (the library moved during the capture: retry while
Jellyfin is idle), `LimitExceeded` (more than 64 accounts or 250 000 items, or the time budget),
`InvalidResponse`, `Redirected` (redirects are refused so the key never moves), `Interrupted`
(Tesserafin stopped during the capture).

## What is captured

Every movie, episode and audio track (id, type, name, path, provider ids, runtime), once. For
each account, only the items that account has played, favourited or can resume, with five fields:
watched, play count, favourite, resume position and last played date. An item whose only state is
a play count or a date, without being played, favourited or resumable, is not captured.

## Mapping

One entry per Jellyfin account: `Map` (to an existing account; two Jellyfin accounts never share
one), `Create` (with a valid, free `NewAccountName`) or `Skip`. Path pairs replace a Jellyfin folder
prefix with the Tesserafin folder holding the same files; the longest prefix wins, and an unmapped
path is compared unchanged.

`SuggestedMapping` maps an account to the Tesserafin account of the same name (case-insensitive)
and otherwise proposes `Create`. It derives path pairs from files with the same name and kind on
both sides. It is only a suggestion: the plan uses what the administrator sends.

Mapping refusals: `mapping-user-unknown-or-repeated`, `mapping-user-missing`,
`mapping-user-target-invalid`, `mapping-user-duplicate-target`, `mapping-user-name-invalid`,
`mapping-user-name-taken`, `mapping-user-skip-invalid`, `mapping-user-action-invalid`,
`mapping-path-invalid`, `mapping-path-duplicate-source`, `mapping-path-limit`.
State refusal: `session-not-captured` (`409`).

## Plan records

Each record is one account and one item, with a `Status` and its report `Category`. Only
`Import` will ever be written.

| Category | Statuses |
| --- | --- |
| `Import` | `Import` (the target is empty for that account and item) |
| `Ignored` | `Unchanged`, `UserSkipped`, `NoSourceState`, `SourceStateUnknown`, `UnsupportedItem` |
| `Conflict` | `TargetStateConflict`, `NonemptyTargetNotSupported`, `ProviderConflict`, `ResumeRuntimeConflict`, `ResumeRuntimeUnknown` |
| `Unmatched` | `ItemUnmatched`, `AmbiguousPath`, `AmbiguousSourcePath`, `ProviderReview` (with `CandidateItemIds`) |

The rules are those of the CLI (#326, #331), with two changes. The last played date is a fifth
field. A resume position also accepts a runtime difference of up to one second between the two
servers, because they probe the same file with different FFmpeg builds. The position must still be
before the Tesserafin runtime.

## Evidence

`ci/adoption/rehearse-jellyfin-capture.sh` starts each official Jellyfin image, seeds two
accounts, two libraries (`/srv/films` with A and B, `/srv/archive` with a second copy of A) and
per-user state through Jellyfin's own API, then runs `JellyfinRehearsalTests` (skipped
anywhere else). It checks the capture field by field, the plan (three imports with
`/srv/films → /library/films`; A ambiguous once the archive is mapped onto the same folder), the
suggested folder pair and the refusal of a wrong key.

Run on 2026-12-18 at the S2 commit:

| Jellyfin | Image | Result |
| --- | --- | --- |
| 10.11.0 | `jellyfin/jellyfin@sha256:59417f441213e236a9f907d4e71a13472042409d85f9e9310dbdd87ee33d7bd4` | 2/2 |
| 10.11.11 | `jellyfin/jellyfin@sha256:aefb67e6a7ff1debdd154a78a7bbb780fd0c873d8639210a7f6a2016ad2b35db` | 2/2 |
| 12.0 | `jellyfin/jellyfin@sha256:baba630419915985442f315f08b0cf46d9f4c8a0cc4bd38e94a6d35751dd5ef5` | 2/2 |
| 12.4 | `jellyfin/jellyfin@sha256:fea863d0cd9ec445985d9c75fc6ed64e38a1d2766cf0c250a33d553f4fc1b771` | 2/2 |

Control: seeding a 30 s resume position instead of 20 s turns the 12.4 run red
(`Expected 200000000, Actual 300000000`).
