# OpenAPI contract

How the server's OpenAPI contract is generated, identified, checked and changed.

```bash
./ci/openapi-generate.sh     # rewrites both files below
```

| File | Content |
| --- | --- |
| `openapi/openapi.json` | the contract, in canonical form |
| `openapi/contract.lock.json` | its identity: `{algorithm, sha256, spec, version}` |

Both are committed and always regenerated together. Never edit them by hand.

## One generator

`./ci/openapi-generate.sh` is the only thing that writes the contract. It runs
`OpenApiContractTests.CommittedContract_MatchesRunningServer` in Docker with
`TESSERAFIN_OPENAPI_WRITE=1`. Without that variable, the same test compares the committed files with
the running server and writes nothing. Keep the two modes apart: a test that writes the file it checks
can never fail.

`.github/workflows/openapi-generate.yml` generates nothing. It uploads the committed file.

## Identity

A contract is identified by its `version` and its `sha256` together. The API changes between two
version bumps, so the version alone is not enough.

- `version` is `info.version`. It comes from the server's assembly version, set in `SharedVersion.cs`.
  `OpenApiContractTests.InfoVersion_ComesFromServerAssemblyVersion` fails if a literal replaces it.
- `sha256` is the digest of the canonical file: `sha256sum openapi/openapi.json` prints the same value.

Three things are left out on purpose:

- **The commit.** It changes with every commit, including those that do not touch the API.
- **The digest, inside the document.** Writing it there would change the bytes it describes. It lives
  in the lock file, and the contract never refers to it.
- **A generation date.** It would change when the contract does not, in files whose purpose is to say
  whether the contract moved.

## What makes it deterministic

The document served at `/api-docs/openapi.json` is not stable. `servers` is rewritten from the `Host`
header of each request, and the order of object members follows schema generation.
`tests/Tesserafin.Server.Integration.Tests/OpenApiContract.cs` makes it canonical:

- the top-level `servers` is removed;
- object keys are written in ordinal order;
- arrays keep their order, which has a meaning in OpenAPI (`parameters`, `required`, `enum`);
- numbers are copied as they were written, without a round trip through `double`;
- the file uses two-space indentation, LF line ends and a final newline. These are set explicitly,
  because the defaults depend on the platform.

`.gitattributes` forces `eol=lf` on both files, so a checkout has the bytes that were hashed.

`OpenApiContractTests.Contract_IsByteIdentical_AcrossColdGenerations` compares two generations from two
freshly started servers. Asking one server twice would prove nothing: `CachingOpenApiProvider` keeps
the document for five minutes.

## The checks

All three are required on a pull request.

| Check | Question |
| --- | --- |
| `integration-tests` | Is the committed contract what this server produces? |
| `Semantic Diff` | Does the contract change in a way that breaks existing clients? |
| `SDK Provenance` | Was the web client's SDK generated from this contract? |

**`integration-tests`** runs `OpenApiContractTests`, which are also part of `./ci/run.sh`. When they
fail on a difference, the message names both digests and the command to run, and the two documents are
written to `artifacts/openapi-drift`.

**`Semantic Diff`** compares the contract of the merge base with the one of the pull request, using
`ci/openapi-compat.sh`. The engine is oasdiff, pinned by version and digest. The severity policy is
`ci/openapi-severity-levels.txt`. When the script cannot answer (invalid lock file, wrong digest,
engine crash or timeout), the check fails. There is no waiver. The only exception is a decision by the
owner, recorded in `ci/openapi-corrective-transition.json`: it lists every accepted finding, between
two named digests, and applies once.

**`SDK Provenance`** clones the web commit named in `ci/web-pair.lock.json` and compares the contract
its SDK was generated from with this one.

## Changing the API

1. Run `./ci/openapi-generate.sh` and commit both files in the same pull request as the code. A bump of
   `SharedVersion.cs` changes `info.version`, so it needs this too.
2. Read the diff of `openapi/openapi.json`. It is the review of the API change: a diff larger than
   expected means the API changed in a way nobody intended.
3. Generate the web SDK from the new contract, in tesserafin-web, with
   `npm run generate:tesserafin-sdk`. Then set `webCommit` in `ci/web-pair.lock.json` to the web commit
   that contains it. `SDK Provenance` stays red until then.

Removing a route takes two pull requests: the first marks it `[Obsolete]`, which makes it `deprecated`
in the contract, the second deletes it. Removing it directly is a breaking change. Removing a schema
property is one even when the property is deprecated, and needs the decision described above.

An operation cannot declare two responses with the same status code. When one code has two meanings,
tell them apart in the response body, otherwise generated clients cannot see the difference.

## Clients

Everything OpenAPI can generate is generated. No hand-written wrapper may duplicate an operation of
this contract.

- **Web:** `src/lib/tesserafin-sdk/spec/version.json` records the version, the digest and the server
  commit of the contract its SDK comes from.
- **Mobile:** `contract/contract.pin.json` records the same, next to a copy of the contract. No server
  check covers it, so it moves on its own schedule.
