# Moving from Jellyfin to Tesserafin

Tesserafin imports, from a Jellyfin 10.11.x or 12.x server, what each viewer has done: watched or
not, play count, favourite, resume position and last played date. It does not copy media files,
metadata, images, settings, passwords or administrator rights. Point Tesserafin at the same media
files, let it scan them, then run the import from **Dashboard → Advanced → Import from Jellyfin**.
Everything is done by the Tesserafin server; the wizard only shows it. The contract and its
guarantees are in [the import contract](jellyfin-import-contract.md).

## Before you start

1. Add Tesserafin libraries for the same files Jellyfin serves, and wait for the scan to finish.
   An item Tesserafin has not scanned cannot receive state; it is reported **unmatched**.
2. In Jellyfin, create an API key (**Dashboard → API Keys**). Tesserafin uses it only while it
   reads Jellyfin, keeps it in memory only, and never stores, logs or returns it. Delete the key
   in Jellyfin when the import is finished.
3. Tesserafin refuses a public address over plain `http`. Use `https`, or a local or private
   address.

## 1. Connect

Give the Jellyfin address and the API key. Tesserafin reads Jellyfin's accounts, libraries and
per-viewer state; nothing is written on either side. The key is not shown again.

## 2. Map

Tesserafin suggests a mapping; check it.

- **Accounts.** A Jellyfin account with the same name as a Tesserafin account is mapped to it.
  Any other account can be mapped to an existing account, created, or skipped.
- **Folders.** Each Jellyfin folder is paired with the Tesserafin folder holding the same files,
  for example `/srv/films` → `/media/films`. Items are matched by their path under the pair.

## 3. Review

**Build the plan** compares each Jellyfin record with what Tesserafin holds and sorts it:

- **Import:** Tesserafin holds nothing for this item and viewer; the record will be written.
- **Ignored:** nothing to import, or the account is skipped.
- **Conflict:** Tesserafin already holds something different; it is never overwritten.
- **Unmatched:** no Tesserafin item matches the path, or several do.

The details table shows both sides for each record. Change the mapping and rebuild as often as
needed; nothing is written yet.

## 4. Import

For each account the plan creates, give a password (at least 8 characters, different for each
account, not the account name) and the libraries that account may see. A new account sees **no
library** unless you tick one, and it is **never an administrator**. Give each viewer their temporary password privately.
They must replace it at first sign-in before they can use the server. Existing accounts keep
their current passwords. The import does not retain temporary passwords:
give it to the person.

**Import** writes only the records sorted *Import*, and only where Tesserafin still holds nothing
at the moment of writing. A record that changed since the plan was built is skipped and reported
as a conflict. Every write is journaled in the database.

If the server stops during an import, the report says *Import interrupted*; **Resume** continues
without writing anything twice.

## 5. Report and rollback

The report lists, per account, what was imported, ignored, in conflict and unmatched, and which
accounts were created.

**Roll back** undoes the import from the journal, even after a restart:

- a record that still holds what the import wrote returns to what Tesserafin held before;
- a record the viewer changed since (they kept watching) is kept and reported *changed since
  import*;
- a created account is deleted only if nobody signed in with it; otherwise it is kept.

A session cannot be discarded while it holds changes: roll it back first.

## What is proven

`ci/adoption/rehearse-jellyfin-capture.sh` reads real Jellyfin 10.11.0, 10.11.11, 12.0 and 12.4
images. The Web repository's `scripts/jellyfin-import-e2e.sh` runs the whole wizard against a real
Tesserafin and each of those Jellyfin versions:

- connect, map, review, import;
- the new account signs in with the password given and sees only the chosen library;
- the real player resumes at the imported position;
- rollback restores what was untouched and keeps what the viewer changed;
- the API key and the password appear in no response.
