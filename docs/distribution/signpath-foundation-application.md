# SignPath Foundation application — readiness dossier

**Status as of 2026-12-03:** Application preparation. The 2026-11-05 owner
ruling in [#386](https://github.com/tesserafin/tesserafin/issues/386) selects the
free SignPath Foundation programme. The owner submits through the
[Foundation application form](https://signpath.org/apply) once the release
and evidence below are available.

The [Foundation terms](https://signpath.org/terms) require an existing
release in the form to be signed. GitHub reports no latest release, and the
[download page](https://tesserafin.org/download) reserves the first public
download for 1.0. The sequence needs an owner decision as recorded in
[W6 §6](W6-signing-and-msi-publication-plan.md#6-owner-decisions).

## 1. Conditions and Tesserafin's status

| Condition (signpath.org/terms) | Status | Evidence / gap |
| --- | --- | --- |
| **No malware / PUP** | met | Media server; no bundled offers, no adware. |
| **OSI licence, no commercial dual licensing, for all components** | met, to re-check at application time | Server and Web are GPL-2.0. Bundled FFmpeg runtime is LGPL/GPL, built from source (`docs/distribution/F0-ffmpeg-runtime.md`). .NET runtime is MIT. Confirm the shipped third-party notice list has no non-OSI component. |
| **No proprietary code** (system libraries allowed) | met, to re-check | Same list as above. |
| **Maintained** | met | Active commit history on `tesserafin/tesserafin`. |
| **Released in the form to be signed** | **gap** | Agree on a publication sequence. For ZIP and MSI coverage, prepare both unsigned formats for that release. Confirm with SignPath which public prerelease format it accepts if a 0.x preview is selected. |
| **Documented on the download page** | **gap** | The download page must describe what the software does. Owner of that page: `tesserafin-website`. |
| **MFA for every team member, on SignPath and GitHub** | **to verify** | GitHub reported `two_factor_requirement_enabled: false` on 2026-11-30. Organization enforcement and each member's MFA status are separate. Verify member coverage on both services and confirm the organization setting before submission. |
| **Roles: authors, reviewers, approvers** | to declare | Today one maintainer holds all three roles (org has 1 member, team `core`). That is allowed as long as it is stated; see §2. |
| **Code signing policy on home + download pages** | **gap** | Text drafted in §2; goes on `tesserafin-website` and the GitHub Release notes. |
| **Privacy and outbound requests** | **gap** | The source audit below identifies a catalog request that can run automatically. Confirm actual fresh-install behavior and record any data transfer to services the operator has not selected. For such transfers, SignPath requires disclosure, install-time display and an install-time opt-out. |
| **Announce system changes** | met | MSI installs a Windows service and sets ProgramData ACLs, as documented in `install-windows.md`. Re-check that the installer UI says so. |
| **Provide uninstallation** | met | `install-windows.md` §3.3 (`msiexec /x`, Add/Remove Programs). ZIP: document "stop the service and delete the folder" next to it. |
| **Verifiable automated build; manual approval per release** | **production integration pending** | The [hosted rehearsal](https://github.com/tesserafin/tesserafin/actions/runs/47104852656/job/144247816572) verified synthetic EXE and MSI signatures. Production also needs the [GitHub connector](https://docs.signpath.io/trusted-build-systems/github), the accepted candidate's provenance and manual approval per signing request. |
| **Own binaries and embedded upstream components** | **to verify** | The [README](../../README.md) and [NOTICE](../../NOTICE) identify the Jellyfin fork and its lineage. GitHub lists Tesserafin as a standalone repository. Provide the upstream base and signed Windows build evidence for the relevant branch, and ask SignPath to confirm eligibility. List each PE to sign separately from the embedded third-party payload. Verify the product name and version metadata of the exact candidate. |

### Outbound requests found in source

- The [setup migration](../../Tesserafin.Server/Migrations/Routines/20250420110000_ReaddDefaultPluginRepository.cs)
  adds the plugin repository when the list is empty. The
  [follow-up migration](../../Tesserafin.Server/Migrations/Routines/20250420170000_UpdateDefaultPluginRepository.cs)
  points it at `https://repo.jellyfin.org/files/plugin/manifest.json`.
  [Repository entries](../../Tesserafin.Model/Updates/RepositoryInfo.cs) default to enabled.
  The [plugin update task](../../Tesserafin.Server.Core/ScheduledTasks/Tasks/PluginUpdateTask.cs)
  runs at startup and every 24 hours. It calls
  [InstallationManager](../../Tesserafin.Server.Core/Updates/InstallationManager.cs),
  which loads enabled catalogs before filtering for available updates.
- The [library defaults](../../Tesserafin.Api/Controllers/LibraryController.cs) select remote
  metadata and image providers for some new libraries when those providers are available.
  TVmaze has a separate per-library opt-in. The [provider setup guide](../metadata-provider-keys.md)
  describes the required keys or switches. Verify the requests made during a fresh scan and
  after explicitly enabling each tested provider.

Capture the server and bundled Web client's outbound connections on a disposable Windows
installation at first start, after setup and during the first library scan. Record the
destination, trigger, transmitted data and operator controls. Use the resulting evidence
to choose the privacy wording and determine whether the installer needs an opt-out.

## 2. Draft "Code signing policy" (for the website and release pages)

> ### Code signing policy
>
> Free code signing provided by [SignPath.io](https://about.signpath.io),
> certificate by [SignPath Foundation](https://signpath.org).
>
> - Committers and reviewers: [Tesserafin core team](https://github.com/orgs/tesserafin/teams/core)
> - Approvers: [Owners](https://github.com/orgs/tesserafin/people?query=role%3Aowner)
>
> Only Windows artifacts built by this project's GitHub Actions workflows from the
> `tesserafin/tesserafin` repository are signed. Each signed release is approved
> manually by an approver.
>
> **Privacy policy:** This program will not transfer any information to other
> networked systems unless specifically requested by the user or the person
> installing or operating it.

The privacy sentence is SignPath's suggested wording. Use it **only** if the
privacy row in §1 is verified; otherwise link a real privacy policy that names
each default connection (metadata and image providers) and how to turn it off.

## 3. Application answers (draft)

| Field | Draft answer |
| --- | --- |
| Project | Tesserafin — self-hosted media server (server + web client), GPL-2.0 |
| Repository | <https://github.com/tesserafin/tesserafin> (server, Windows packaging), <https://github.com/tesserafin/tesserafin-web> (bundled web client) |
| Artifacts to sign | `tesserafin.exe` and the first-party .NET assemblies in the win-x64 portable ZIP, and the win-x64 MSI |
| Build system | GitHub Actions, GitHub-hosted `windows-latest` runners; unsigned ZIP is bit-for-bit reproducible across two runners |
| Release cadence | owner to fill |
| Download page | <https://tesserafin.org/download> (add the selected public release and its policy before submitting) |
| Team | one maintainer (all roles) — owner to confirm |

## 4. Order of operations

1. Verify team MFA and confirm who approves signing requests.
2. Capture outbound requests and finish the privacy wording and any installer changes.
3. Accept the retained ZIP and MSI. Confirm third-party licence notices, file metadata
   and upstream lineage for the binaries in scope.
4. Publish the functional description, code signing policy and unsigned Windows
   release in the sequence approved in W6 §6.
5. The owner submits the application with the release and build evidence.
6. On admission, configure the GitHub connector, restrict production signing to
   `master` and require both the `release-signing` review and SignPath approval.
   Publish the resulting signed files with their provenance.
