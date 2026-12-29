# Metadata provider credentials — operator guide and disposition

Tesserafin ships **no third-party metadata provider credential of its own**. Where a
provider requires an API key, the operator supplies it. That provider starts
fetching metadata once the key is configured.

This document records the operator setup and the disposition that produced it. It
covers the [C3] secrets slice's *credential-removal* half (#96, #172, #174); it does
not by itself satisfy that slice, which additionally requires an enforced
secret-scanning gate.

Three providers are affected. Each is independent: configuring one does nothing for
the others, and leaving all three unconfigured is a supported state.

| Provider | Setting |
|---|---|
| TheMovieDb | **TheMovieDb API key** |
| TheAudioDB | **TheAudioDB API key** |
| OMDb | **OMDb API key** |

The three keys are stored in `/config/config/metadataproviders.xml`, with the other settings of the
online sources. A server updated from 0.3.0 moves the former files of `/config/plugins/configurations/`
into it at its first start. The file lives inside the `/config` volume, so it is covered by the backup
and is not part of any image. Treat it as sensitive: a key is bound to your own account with that
provider.

A saved key applies to the provider's next request. **No server restart is needed.**
Refresh the metadata of libraries scanned before the key was saved.

## Usage rights and paid clients

An API key enables requests; it does not by itself establish permission for every
use of the returned data or artwork. Review the provider's current terms for your
use. Project-owned access and the planned paid official clients remain a separate
[provider-by-provider decision](metadata-provider-decision.md); supplying an
operator key does not resolve that product decision.

## TVmaze (series and their posters without a key)

TVmaze is on in a new library of series, after TheMovieDb. A library made before
this change keeps its settings: open **Libraries → Manage library** in the dashboard,
then select **TVmaze** under the metadata downloaders for series and episodes and
the image fetchers for series, or clear it to send nothing there. The public catalogue works without an account or
API key.

Use **Identify** on a series to search by title or enter an IMDb title ID or
link. Select the correct year when several series share a name. TVmaze supplies
catalogue titles and dates for series and individually numbered episodes in
the original broadcast order. Its coverage and title language depend on the
catalogue. Use library settings and local metadata when working with a
different episode order.

A series that TVmaze has identified also gets its poster from there, when
TheMovieDb gives none. The server keeps the image, which
[TVmaze recommends](https://www.tvmaze.com/api#images). The licence below is that of
the catalogue: a poster belongs to its owner, as with the other sources.

The item details link back to TVmaze when a TVmaze ID is recorded. The public
catalogue is distributed under [CC BY-SA](https://www.tvmaze.com/api#licensing).

## TheMovieDb (TMDb)

### Getting a key

1. Create a free account at <https://www.themoviedb.org/signup>.
2. Request an API key from **Settings → API**. The v3 API key (a 32-character
   string) is the one Tesserafin uses.
3. In the Tesserafin dashboard, open **Libraries → Metadata providers** and paste the key into
   **TheMovieDb API key**, then **Save**.

### What happens without a key

- The server starts normally and every non-TMDb feature is unaffected.
- The TMDb provider returns no results: no movie/series/season/episode/person
  metadata, no TMDb images, no TMDb-sourced similar items.
- A single warning is logged at startup of the TMDb client naming the setting to fill in.

## TheAudioDB

### Getting a key

1. Create an account at <https://www.theaudiodb.com/> and obtain an API key from your
   account page.
2. In the Tesserafin dashboard, open **Libraries → Metadata providers** and paste the key into
   **TheAudioDB API key**, then **Save**.

The field is masked and is never pre-filled with the stored value. Leaving it empty
and saving **keeps** the stored key; to remove a key, tick **Remove the TheAudioDB
key**. That is deliberate — a blank field must never silently delete a
working credential.

### What happens without a key

- The server starts normally and every non-AudioDB feature is unaffected.
- No request is made to TheAudioDB at all. TheAudioDB carries its credential as a URL
  *path segment*, so there is no anonymous form of the call to fall back to.
- Artist and album lookups return an empty result, and TheAudioDB artist and album
  images are not offered.
- One warning is logged, the first time a lookup would have needed the key, naming
  the setting to fill in.

## OMDb

### Getting a key

1. Request a key at <https://www.omdbapi.com/apikey.aspx> and activate it from the
   confirmation email.
2. In the Tesserafin dashboard, open **Libraries → Metadata providers** and paste the key into
   **OMDb API key**, then **Save**.

The field behaves exactly like TheAudioDB's: masked, never pre-filled, empty means
"keep the stored key", and an explicit checkbox removes it.

### What happens without a key

- The server starts normally and every non-OMDb feature is unaffected.
- No request is made to OMDb at all. OMDb has no anonymous tier, so an unconfigured
  lookup has nothing to ask for.
- Movie, series and episode searches through OMDb return no results, and OMDb images
  are not offered.
- One warning is logged, the first time a lookup would have needed the key, naming
  the setting to fill in.

## The product effect, stated plainly

With none of the three keys configured — the state every fresh install starts in —
**those three optional providers return no metadata and no images.** Local NFO files,
embedded tags, and every provider that needs no credential keep working, as do
playback, transcoding, users, libraries and the rest of the server.

That is the deliberate outcome, not a defect. Supplying a key for a provider you care
about is a two-minute task; shipping someone else's credential is not something a
restart can undo.

## Why there is no built-in key

Tesserafin is a fork of Jellyfin, and the fork inherited **three** third-party
provider credentials as compiled-in constants, each used whenever an operator had not
configured one:

| Provider | Inherited shape | Where it ended up |
|---|---|---|
| TheMovieDb | a `const string` API key | inlined into `Tesserafin.Providers.dll` |
| TheAudioDB | a `const string` key folded at compile time into a `public const` base URL | inlined into `Tesserafin.Providers.dll`, as both the bare key and the composed base URL |
| OMDb | a credential-bearing request URL in a method-local `const string` | inlined into `Tesserafin.Providers.dll` |

Each was byte-identical to upstream's. They belong to other projects' accounts, so
Tesserafin could neither rotate them nor take responsibility for them, and all three
were baked into every published image.

Shipping another project's credential is not a defensible default at any scale, and it
made the [C3] gate unachievable as written — a fail-closed secret scan would be red on
`master` from the moment it landed. The disposition taken is the one that removes the
problem rather than annotating it: **no built-in default, operator configuration
only**, for all three.

Two of the three values are additionally short — six characters for TheAudioDB,
eight for OMDb — and sit below any entropy or length threshold a generic secret
scanner applies. That is why this repository carries a **provider-authentication
structural audit** alongside Gitleaks: it recognises a credential by *where it is
used* (a literal reaching an auth-named query parameter, header, or a request URL),
not by how random or how long it looks. See
[`docs/provider-auth-audit.md`](provider-auth-audit.md).

### What this does not undo

- The values remain in this repository's **git history**, at their pre-rename paths.
  History was not rewritten.
- They remain in **already-published image digests**, which are immutable. Those
  digests are superseded, not altered; do not run them.

Neither is recoverable. The guarantee this disposition provides is forward-looking:
no future build carries any of them.
