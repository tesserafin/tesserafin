# SignPath Foundation application — readiness dossier

Status: **prepared, not submitted.** The owner submits the application at
<https://signpath.org/apply>; nothing here contacts SignPath.

The 2026-11-05 owner ruling on #386 selects the free SignPath Foundation OSS
programme. Admission remains pending. The conditions below were checked
against the [Foundation terms](https://signpath.org/terms) on 2026-11-30.

## 1. Conditions and Tesserafin's status

| Condition (signpath.org/terms) | Status | Evidence / gap |
| --- | --- | --- |
| **No malware / PUP** | met | Media server; no bundled offers, no adware. |
| **OSI licence, no commercial dual licensing, for all components** | met, to re-check at application time | Server and Web are GPL-2.0. Bundled FFmpeg runtime is LGPL/GPL, built from source (`docs/distribution/F0-ffmpeg-runtime.md`). .NET runtime is MIT. Confirm the shipped third-party notice list has no non-OSI component. |
| **No proprietary code** (system libraries allowed) | met, to re-check | Same list as above. |
| **Maintained** | met | Active commit history on `tesserafin/tesserafin`. |
| **Released in the form to be signed** | **gap** | GitHub reports no current release. Publish the unsigned 0.x pre-release containing both Windows formats before applying. The MSI needs the retained candidate from [W6 §2](W6-signing-and-msi-publication-plan.md). |
| **Documented on the download page** | **gap** | The download page must describe what the software does. Owner of that page: `tesserafin-website`. |
| **MFA for every team member, on SignPath and GitHub** | **gap** | GitHub reported `two_factor_requirement_enabled: false` on 2026-11-30. The owner can require 2FA for the organization and verify MFA coverage for both services. |
| **Roles: authors, reviewers, approvers** | to declare | Today one maintainer holds all three roles (org has 1 member, team `core`). That is allowed as long as it is stated; see §2. |
| **Code signing policy on home + download pages** | **gap** | Text drafted in §2; goes on `tesserafin-website` and the GitHub Release notes. |
| **Privacy:** no transfer to systems the user did not choose, otherwise policy + install-time display + opt-out | **to verify** | List every outbound connection the server makes **by default** (metadata providers enabled on new libraries, image providers, plugin repository, update checks). If any happens without the operator choosing it, it needs a privacy policy shown during installation and an opt-out, or the default changes. |
| **Announce system changes** | met | MSI installs a Windows service and sets ProgramData ACLs, as documented in `install-windows.md`. Re-check that the installer UI says so. |
| **Provide uninstallation** | met | `install-windows.md` §3.3 (`msiexec /x`, Add/Remove Programs). ZIP: document "stop the service and delete the folder" next to it. |
| **Verifiable automated build; manual approval per release** | met by design | GitHub Actions on GitHub-hosted runners; reproducible unsigned ZIP (W2/W5). Manual approval doubles the `release-signing` environment gate (#386 decision 5). |
| **Own binaries and embedded upstream components** | **to verify** | Inventory the EXE and assemblies proposed for individual signatures. Ask SignPath to confirm eligibility of the modified Jellyfin fork and its branch history. Include third-party OSS binaries in the ZIP/MSI under their upstream signatures or unsigned. Confirm the product name and version restrictions for the files the project will sign. |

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
| Download page | owner to fill (tesserafin.org download page) |
| Team | one maintainer (all roles) — owner to confirm |

## 4. Order of operations

1. Turn on required 2FA for the `tesserafin` org.
2. Verify the privacy row (§1) and choose the policy wording (§2).
3. Publish the code signing policy and a functional description on the download page.
4. Publish an unsigned 0.x Windows pre-release (ZIP + MSI).
5. Submit the application (owner).
6. On acceptance, configure the production SignPath job behind the
   `release-signing` environment. The separate PR rehearsal uses a generated
   test certificate and synthetic artifacts.
7. First signed release: the official **1.0** launch.
