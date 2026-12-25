# Data model reliability

Tracking issue: [#360](https://github.com/tesserafin/tesserafin/issues/360).
The initial audit targets `d2fd71e800ce440cfd3438bebc1c2cceb9ca945c`.
This document records bounded implementation contracts; it does not declare the
whole data model validated.

## Item display preferences: preserve the requested scope

`DisplayPreferencesManager.GetItemDisplayPreferences(userId, itemId, client)`
looks up a preference by the full `(UserId, ItemId, Client)` tuple. When no row
exists, it must persist that same tuple. A subsequent sequential read must reuse
the row, including after updating its sorting settings and creating a new manager.
Different users, scopes and clients must retain independent settings.

`ItemId` here is a display scope, not necessarily a `BaseItems` foreign key.
The API also accepts textual display scope names and hashes them to GUIDs.
`Guid.Empty` is an accepted global scope. `ListItemDisplayPreferences` excludes
that global scope and filters on both the requested user and client.

The original getter created every missing row with `Guid.Empty`, even for a
non-empty requested scope. Repeated reads of a missing non-empty scope could
therefore create multiple global rows. The POST controller assigned the requested
id before updating, but the GET controller's assignment only changed the returned
object after the getter had already saved the incorrectly scoped row.

The first correction persists the requested id at creation. It neither changes
the schema nor reconstructs old scope assignments. Existing `Guid.Empty` rows
cannot reliably be distinguished from legitimate global preferences, and their
original requested scopes cannot be inferred. Do not silently reassign or purge
them.

Regression coverage is in `DisplayPreferencesManagerTests`. It exercises the
real manager with SQLite initialized through the existing migrations, including
saved-value reloads, repeated reads, scope isolation, list filtering and
preservation of ambiguous legacy global rows.

## Display preferences: concurrent writes

Contract, enforced by `DisplayPreferencesManagerConcurrencyTests` on a migrated
SQLite file configured by the production provider (pooled connections, WAL, one
connection per context), and over HTTP by
`DisplayPreferencesControllerTests`:

- Concurrent first reads of one `(UserId, ItemId, Client)` scope create exactly
  one `DisplayPreferences` row and one `ItemDisplayPreferences` row, and every
  reader gets that row. This holds for the global scope (`Guid.Empty`), a
  virtual scope (a name hashed by the controller) and an item id, across
  distinct users and clients read at the same time.
- Concurrent updates of disjoint scopes keep each scope's own values when read
  back through a new connection and a new manager.
- Saving custom preferences or home sections replaces the previous set in one
  transaction. A save that fails after the delete has run leaves the previous
  set intact.
- Concurrent saves of one scope end with one writer's complete set (last write
  wins), never a mix.
- Over HTTP, a save followed by a read returns what was saved, a later save with
  fewer home sections or other custom keys removes the previous ones, and each
  user keeps their own preferences for the same scope.

A failed transactional save is rolled back explicitly.

Limits:

- `POST /DisplayPreferences/{id}` performs three separate saves (custom
  preferences, item preferences, display preferences with home sections). Each is
  atomic, but two concurrent requests can leave one request's custom preferences
  next to the other's home sections.

Before the fix, every home screen save added its sections without deleting the
previous ones. Existing databases may hold those accumulated `HomeSections` rows;
they are replaced on the next save of that scope, and no migration removes them.

Creation is serialized by a lock in the singleton manager, taken on a cache miss
only. It covers one server process per database, the supported SQLite setup.
`ItemDisplayPreferences` has a unique index on its scope.

## One writer at a time

SQLite has a single writer. `WriteQueue`, in the SQLite provider, gives the turns: one connection of the
server writes at a time, in order of arrival, and reads never wait (WAL). Without it, the driver sleeps
150 ms each time it finds the database busy, and a library scan spends a third of its time asleep.

A turn lasts one transaction, or one statement outside a transaction. Every `SaveChanges` is a
transaction, even of one row. The turn ends with the commit, the rollback or the disposal of the
transaction, whichever comes first, on any thread (`WriteQueueTests`).

- A save that fails reaches the caller, and the transaction that ran a delete before it is rolled back
  (`SaveFailureTests`).
- A write that waits longer than the command timeout (60 seconds) fails with a `TimeoutException`.
- Work that holds a transaction must not write through a second context: it would wait for itself. No
  current transaction does.
- Keep slow work (files, network, FFmpeg) out of transactions: every other write waits for it.
- The queue covers one server process, the only supported setup.

## Replace-a-set writes

Inventory of the writes that delete or modify rows before `SaveChanges`:

| Shape | Writes | State |
| --- | --- | --- |
| Transaction, delete, save, commit | `MediaStreamRepository.SaveMediaStreams`, `ChapterRepository.SaveChapters`, `MediaAttachmentRepository.SaveMediaAttachments`, `KeyframeRepository.SaveKeyframeDataAsync`, `DisplayPreferencesManager` | Atomic (`ReplaceSetRepositoryTests`, `DisplayPreferencesManagerConcurrencyTests`) |
| Delete committed alone, then save | `ItemPersistenceService.SaveImagesAsync` | Was not atomic: a failed save left the item without images. Now one transaction |
| Item deletion and user data reattachment | `ItemPersistenceService.DeleteItem`, `ReattachUserDataAsync` | Atomic (`UserDataAtomicityTests`; policies in `ItemPersistenceConservationTests`) |
| Separate statements, convergent on retry | `LinkedChildrenService.RerouteLinkedChildren`, `PeopleValidationTask` merge, `MediaSegmentManager`, `TrickplayManager` | Not changed: a failure leaves derived data that the next scan or run regenerates or completes |

## Next bounded work

1. Together with #351, reproduce deletion through `ItemPersistenceService` when
   `ParentId` and `AncestorIds` disagree. Assert conservation of every cascaded
   child's user data, preservation of linked-only media and rollback after an
   effective mutation. Also exercise a new parent and child saved in one batch
   and orphaned local-version deletion. Use migrated SQLite and the actual
   service paths, not a reduced SQL schema.
2. Diagnose incompatible rows before adding `MediaSegments.ItemId` and
   `CustomItemDisplayPreferences.UserId` foreign keys. Record targeted repair
   choices and prove migration preservation.
3. Define authoritative hierarchy and metadata representations, then address
   identity and playlist cardinality through explicit decisions. Optimize
   retrieval only after representative query measurements.

The requested-scope fix is independent of these deletion and migration decisions.
It completes only the getter correction in section 3 of #360.
