# Import from Jellyfin or Plex: server contract (RFC-0010)

Design: [RFC-0010](https://github.com/tesserafin/tesserafin-web/blob/main/docs/tesserafin/RFC-0010-assisted-jellyfin-import.md).
Tracker: [#144](https://github.com/tesserafin/tesserafin/issues/144).

Capture and plan write nothing. Apply, the journal, rollback, account creation and the final report
come after. Only the capture depends on the source server: a Plex import goes through the same plan,
the same writes and the same rollback as a Jellyfin import.

All routes are administrator-only (`RequiresElevation`), under `/Adoption/Sessions`.
Refusals return `400` (bad input) or `409` (wrong state) as a problem document, with a fixed
code in `detail`. A code never contains source data.

## Flow

| Step | Route | Result |
| --- | --- | --- |
| Connect | `POST /Adoption/Sessions` `{Source, ServerUrl, ApiKey}` | `202`, session in `Capturing` |
| Wait | `GET /Adoption/Sessions/{id}` | `Captured` (accounts, libraries, `SuggestedMapping`) or `Failed` (`Failure`) |
| Map + plan | `PUT /Adoption/Sessions/{id}/Plan` with an `AdoptionMappingDto` | `200` plan summary with `Sha256`, state `Planned` |
| Review | `GET …/{id}/Plan`, `GET …/{id}/Plan/Records?sourceUserId=&category=&startIndex=&limit=` | summary; paged records (at most 500 per page) |
| Resume | `GET /Adoption/Sessions` | sessions, newest first |
| Apply | `POST …/{id}/Apply` `{PlanSha256, NewAccounts}` | `202`, state `Applying`, then `Applied` |
| Report | `GET …/{id}/Report` | per account: imported, ignored, conflict, unmatched; rollback counts |
| Roll back | `POST …/{id}/Rollback` | `202`, state `RollingBack`, then `RolledBack` |
| Discard | `DELETE …/{id}` | `204`; stops a running capture. `409 session-has-changes` while the journal holds changes |

`PUT …/Plan` can be repeated. Each call rebuilds the plan from the stored capture, the mapping
and the **current** Tesserafin state, and replaces the digest. S4's apply will require the digest
the administrator reviewed.

## Connect

- `Source`: `Jellyfin` or `Plex`.
- `ServerUrl`: `http` or `https`, no credentials, query or fragment. Plain `http` is accepted only
  for local addresses: loopback, private, link-local and unique-local IPs, `localhost`,
  single-label names (a Docker service name, for example), and `.local`, `.lan`, `.internal`,
  `.home.arpa`. Anything else needs `https` (`source-url-https-required`).
- `ApiKey`: a Jellyfin administrator API key (Jellyfin Dashboard → API keys), or the token of the
  owner of the Plex server. It is kept in memory **for the capture only**, sent in a header
  (`Authorization: MediaBrowser Token="…"` or `X-Plex-Token`), and never stored, logged or returned.
  `/System/Info/Public` of Jellyfin and `/identity` of Plex are read **without** the key, so a
  server that is not a supported source never receives it.
- One capture, apply or rollback runs at a time (`409 import-busy`). The capture's time budget is 30 minutes.
  Sessions older than 30 days are deleted when a new one starts.

## Capture failures (`Failure`)

`Unreachable`, `Unauthorized` (wrong or non-admin key), `WrongServer` (such as a
Plex address given for a Jellyfin import), `UnsupportedVersion` (only Jellyfin **10.11.x** and **12.x**,
and Plex **1.40 and later**), `SourceChanged` (the library of Jellyfin moved during the capture: retry
while it is idle), `LimitExceeded` (more than 64 accounts of Jellyfin or 128 of Plex, 250 000 items, the
time budget, or a Plex database that does not fit on the disk),
`InvalidResponse`, `Redirected` (redirects are refused so the key never moves), `Interrupted`
(Tesserafin stopped during the capture).

## What is captured from Jellyfin

Every movie, episode and audio track (id, type, name, path, provider ids, runtime), once. The films
of a collection are asked for by themselves (`collapseBoxSetItems=false`): left to its settings,
Jellyfin can list the collection in their place, and the capture then ended in `SourceChanged`. For
each account, only the items that account has played, favourited or can resume, with five fields:
watched, play count, favourite, resume position and last played date. An item whose only state is
a play count or a date, without being played, favourited or resumable, is not captured.

## What is captured from Plex

Three requests: `/identity`, `/` for the name of the server, and `/diagnostics/databases`, the copy of
its database that Plex gives to its owner ("Download database"). One copy is one consistent picture, and
it is the only place that holds what the *other* accounts watched and where they stopped. The history of
Plex would not do: it does not hold what somebody marked as watched by hand.

- The copy is written in the cache folder of Tesserafin, in a folder that only the server can read, and
  deleted at the end of the capture, also when it fails. One GB always stays free on that disk.
- Films, episodes and tracks that have a file. Trailers and what waits in the trash are left out. A film in several
  versions keeps the path of each: the plan takes the one that Tesserafin has.
- The owner, and every account that watched something. Plex keeps the name of everybody who was ever invited.
- Watched, play count, resume position and last played date. Plex has no favourites; its ratings,
  watchlist, playlists and collections are not imported.
- Plex remembers a *film*, not a file: a film that is in two libraries is watched in both.
- Nothing is asked of plex.tv.

## Mapping

One entry per source account: `Map` (to an existing account; two source accounts never share
one), `Create` (with a valid, free `NewAccountName`) or `Skip`. Path pairs replace a source folder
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

The rules are those of the retired Python CLI (#326, #331), with two changes. The last played date is a fifth
field. A resume position also accepts a runtime difference of up to one second between the two
servers, because they probe the same file with different FFmpeg builds. The position must still be
before the Tesserafin runtime.

## Apply (S4)

`POST …/{id}/Apply` takes the digest of the plan the administrator reviewed (`plan-changed`, `409`,
if the plan was rebuilt since) and one `NewAccounts` entry per account the plan creates that does
not exist yet: a password of at least eight characters, different for each account and not the
account name (`new-account-password-weak`, `new-account-password-shared`), and the libraries the
account may see, empty by default (`new-account-library-unknown`). Missing or extra entries are
`new-account-missing` and `new-account-unexpected`. One capture, apply or rollback runs at a time
(`409 import-busy`).

- **Accounts.** A new account is created disabled, never an administrator, with
  `EnableAllFolders` off and only the chosen libraries; its password is then set, and only then is
  it enabled. The password write also sets `MustUpdatePassword`. When the authentication result
  has `User.MustUpdatePassword` set, clients must send the current and new passwords to
  `POST /Users/Password` before using the session for other requests. The password is held in memory by the running apply only: it is never stored,
  logged, returned or reported. An intent row is journaled before the account is created, so a
  restart between the two adopts the account only if it was never used.
- **Records.** Only `Import` records are written. Each is a compare-and-write on every user data
  row of the item (one per user data key): a conditional `UPDATE` that matches only a row whose
  five fields are still empty, or an `INSERT` that the primary key refuses if a row appeared,
  each checked by the number of rows it changed. If any row of the record is not empty, the
  record's other rows are undone (savepoint) and the record is `TargetChanged`. The record's
  journal row (keys written, each with whether its row existed, the five fields before and
  after) is written in the same transaction. Records go in batches of 200 per transaction.
- **Resume and idempotence.** A server stop leaves the session `ApplyInterrupted`. Applying again
  (same digest; no password for accounts already created) skips every journaled record, so
  nothing is written twice and nothing already written is overwritten.

Records keep their plan status and gain `ApplyOutcome`; their `Category` becomes the final one:
`Imported` stays `Import`, `TargetChanged` becomes `Conflict`, `ItemMissing` and
`AccountMissing` become `Unmatched`.

## Rollback (S4)

`POST …/{id}/Rollback` (from `Applied`, `ApplyInterrupted` or `RollbackInterrupted`) reads the
journal, which survives restarts. Each imported record is restored only where every one of its
rows still holds exactly what the import wrote: a row the import created is deleted when nothing
else was stored on it since, otherwise its five fields return to empty. A record that changed
since (the viewer watched further) is left as it is and reported `ChangedSinceImport`. A created
account is deleted only if it never signed in and has no activity; otherwise it is kept and
reported. A stop during rollback leaves `RollbackInterrupted`; rolling back again resumes.

## Evidence: Jellyfin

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

Since 2026-12-30 the seeded films are also in a collection. Same images, same day: 2/2 for each of
the four versions. Control: a capture that lets Jellyfin collapse the collections is red on 12.4.

The import was also run on 2026-12-30 against a household's own Jellyfin 12.4 (read only) with 243
films: 171 records planned, 171 imported, both folder pairs suggested, and the five fields equal to
those of Jellyfin for every record. The rollback removed them and the created account.

Control: seeding a 30 s resume position instead of 20 s turns the 12.4 run red
(`Expected 200000000, Actual 300000000`).

## Evidence: Plex

`ci/adoption/rehearse-plex-capture.sh` starts official Plex images without a Plex account, with a film in
two versions, a second film and an episode. The owner watches the first film and stops in the second one
through the routes of Plex; a second account, which would need plex.tv, is written into the database. It then
runs `PlexRehearsalTests` (skipped anywhere else), which checks the accounts, the libraries, the files and the state.

Run on 2026-12-31:

| Plex | Image | Result |
| --- | --- | --- |
| 1.40.0.7998 | `plexinc/pms-docker@sha256:aa69b9bff8a7fd56b3eecedb931c3d12e588f7b2749c25368765a2d12277b908` | 1/1 |
| 1.43.6.11212 | `plexinc/pms-docker@sha256:78be67b5a53da4ca21c9c78614486b9e54a39715f2c4eb558b451c7ff49e02ff` | 1/1 |

Not tried: a server that belongs to a Plex account, so neither a wrong token nor the token of somebody
who is not the owner; a real household library; Plex on Windows.
