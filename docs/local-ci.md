# Local CI

`./ci/run.sh` builds the server and runs its tests in Docker, on the checkout as it is on disk. Run
it before you push: it finds the build and test failures the pull request would find.

It does not decide whether a pull request can merge. The required checks run on GitHub; they are
listed in [BUILDING](../BUILDING.md#what-runs-in-ci).

## Run it

```bash
./ci/run.sh
```

It takes no argument. It needs Docker and, on the host, `git`, `python3` and the .NET SDK, because
its last step builds outside the container.

In order:

1. check that the Windows runtime retention gates are still the pinned ones
   (`ci/windows/verify-retention-gate-pinned.py`);
2. build the `tesserafin-ci` image from `Dockerfile.ci`;
3. delete every `bin/` and `obj/` in the checkout;
4. in the container, restore and build `Tesserafin.sln`, then run its tests except the ones tagged
   `Category=Smoke`;
5. give the files the container wrote back to your user;
6. check that the grader of the Live TV hostile controls can still fail
   (`ci/hostile-controls/prove-undeclared-reporting.py` and `prove-schema-lockdown.py`).

Steps 1 and 6 run nowhere else: no hosted workflow covers them.

The repository is mounted, not copied, so uncommitted changes are tested too. NuGet packages are kept
in the `tesserafin-nuget` Docker volume, which makes later runs faster.

## Why it deletes `bin/` and `obj/`

MSBuild skips a project whose `obj/` is up to date, and a skipped project skips its Roslyn analyzers.
The run then reports PASS for a tree that fails from a clean checkout. It happened: #45 and #46 were
merged on such a PASS, and `master` then failed on CA1034.

The deletion is part of the script and cannot be turned off. It runs in the container, so that it also
removes files `root` left there, and the script stops if any of these directories remains. The
contract is in `ci/lib/clean-artifacts.sh`, its tests in `ci/tests/clean-artifacts.test.sh`.

A `dotnet build` on the host has the same trap. Delete both directories before you trust it.

## What it does not cover

| Check | How to run it |
| --- | --- |
| Tests tagged `Category=Smoke`: a real FFmpeg HLS output, and the playback URL contract on a booted server | `./ci/smoke.sh`, which also calls `./ci/smoke-e2e.sh`. No hosted workflow runs them either |
| Formatting and required documentation | `dotnet format --verify-no-changes` |
| ABI and OpenAPI compatibility | `ci/abi-compat.sh`, `ci/openapi-compat.sh`; see [OpenAPI contract](openapi-contract.md) |
| Vulnerable or banned packages | `ci/dependency-audit.sh` |
| The web client's generated SDK matching this contract | `ci/verify-sdk-provenance.sh` |
| Secrets | see [Secret scan](#secret-scan) |
| CodeQL | on GitHub only |
| A server image and a web build being the same release | `./ci/verify-release-pair.sh`, by hand before a release |

## Known traps

**`ParseNetworkTests` on the host.** Two cases of `ParseNetworkTests.TestNetworks` fail when
`localhost` has no IPv6 address on the machine. They pass in the container, whose `/etc/hosts` maps
`::1` to `localhost`. If they ever fail there, restore that mapping; do not filter the tests out.

**Files owned by `root`.** The container runs as `root`, so `bin/` and `obj/` belong to `root` until
step 5 hands them back. If you interrupt the script before that, the next host build fails with
"Access denied". Repair it with:

```bash
docker run --rm -v "$PWD":/repo tesserafin-ci chown -R "$(id -u):$(id -g)" /repo
```

## Secret scan

`.github/workflows/secret-scan.yml` runs on every pull request, on every push to `master` and once a
week, and its jobs are required checks. To run the same checks here:

```bash
# Install the pinned scanner, outside the working tree. The archive is verified before use.
./ci/install-gitleaks.sh

# Prove that the scan can fail. Add --no-live to skip the real scans.
./ci/tests/secret-scan.test.sh

# The current tree. The historical baseline does not apply to it.
./ci/secret-scan.sh --mode tree --repo-name tesserafin

# The complete history, compared with the committed baseline.
./ci/secret-scan.sh --mode history --repo-name tesserafin \
  --default-branch master --min-commits 25000 --min-refs 10

# The baseline alone.
./ci/secret-scan.sh --mode baseline --repo-name tesserafin
```

| Exit code | Verdict | Meaning |
| --- | --- | --- |
| `0` | CLEAN | the scan ran and found no secret |
| `1` | FINDINGS | the scan ran and found one |
| `2` | INDETERMINATE | the scan could not answer |

Both `1` and `2` are failures. A missing scanner, a wrong version, a bad checksum, a shallow clone, a
crash, a timeout or an invalid baseline would all look like "no finding" to a naive wrapper; here they
end in `2`. Gitleaks itself is run with `--exit-code 7`, because its default `1` is also what it
returns for an unknown flag.

**What it cannot see.** Gitleaks does not decode .NET metadata: a C# `const string` is stored in
UTF-16LE inside the assembly. Two of the three provider credentials removed from this repository were
six and eight characters long, below any length or entropy threshold. The
[provider authentication audit](provider-auth-audit.md) covers both cases. It reads the compiled
assembly, looks at where a value is used, and runs with the test suite. A green scan never means that
no credential is compiled in.

**The historical baseline.** `.gitleaksignore` and `ci/secret-history-baseline.json` list the same 30
fingerprints, each one `<commit>:<path>:<rule>:<line>`, with no wildcard. The JSON file adds where
each one comes from and what was decided, plus three entries for the provider credentials the scanner
never saw. No value is stored. A new finding needs a decision by the owner; editing these files to
make CI pass is not a fix.

## Parked workflows

Five inherited workflows only start by hand:

| Workflow | Why |
| --- | --- |
| `local-ci.yml` | Runs `./ci/run.sh` on a self-hosted runner labelled `self-hosted, linux, x64, reefin`. None is registered, and an automatic run would stay queued for ever. |
| `openapi-merge.yml` | Publishes the contract to a Reefin server over SSH. Its publishing jobs only run for an owner whose name contains `reefin`. |
| `issue-stale.yml`, `pull-request-stale.yaml` | Their jobs only run in a `jellyfin/` repository. |
| `issue-template-check.yml` | Runs a Jellyfin script with a Jellyfin bot token. |

Their headers describe the July 2026 outage and point to "Retour à la normale" and "Runner
self-hosted", two sections this page used to have. This section replaces both.

## History

In July 2026 this repository was private, GitHub refused to start hosted runners for it, and
`./ci/run.sh` was the only merge gate (#62). Hosted runs came back on 27 July and became required
checks in August (#94). The detailed record is in the Git history of this page.
