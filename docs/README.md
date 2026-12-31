# Tesserafin documentation

Start with the task you want to complete. Installation and operation use published
artifacts; contributor builds and historical acceptance records have a separate
role. [Versioning policy](versioning-policy.md) and [release contents](../CHANGELOG.md)
define what is published.

## Install and operate

| Task | Guide |
| --- | --- |
| Choose Docker/NAS, native Linux or Windows | [Install Tesserafin](install.md) |
| Set up a Docker/NAS installation | [A3 guided install](container/A3-guided-install.md) |
| Check the native Linux platform/filesystem contract | [L0 Linux packages](distribution/L0-linux-packages.md) |
| Run the Windows ZIP or MSI | [Windows installation](distribution/install-windows.md) |
| Complete onboarding, browse or play | [User guide](user-guide.md) |
| Operate an installed server | [Administrator guide](admin-guide.md) |
| Understand Docker state, back up or restore | [A2 persistent state](container/A2-persistent-state.md) |
| Inspect an image, pin it or plan an upgrade | [A6 versioning and upgrades](container/A6-versioning-and-upgrades.md) |
| Read health and logs | [A5 observability](container/A5-observability.md) |
| Configure container hardware acceleration | [A4 hardware acceleration](container/A4-hardware-acceleration.md) |
| Configure provider credentials | [Provider keys](metadata-provider-keys.md), [secret configuration](secret-configuration.md) |
| Connect Sonarr or Radarr | [Sonarr and Radarr](sonarr-radarr.md) |
| Let the lights follow the film | [Home Assistant](home-assistant.md) |
| Tell another application what happens | [Webhooks](webhooks.md) |
| Configure XMLTV input | [XMLTV path](xmltv-listings-path.md) |
| Know what is supported, in beta or without commitment | [Support levels](support-levels.md) |
| Report an ordinary problem | [Support](support.md) |
| Share an independent installation result | [Installation reports](installation-reports.md) |
| Report a suspected vulnerability privately | [Security policy](../SECURITY.md) |

## Develop and verify

| Task | Reference |
| --- | --- |
| Build, test and format the server | [BUILDING](../BUILDING.md) |
| Find your way in the code | [Architecture](../ARCHITECTURE.md) |
| Know what the product is for (in French) | [Product ambition](product-ambition.md) |
| Move to Tesserafin | [From Jellyfin](adoption/jellyfin-to-tesserafin.md), [from Plex](adoption/plex-to-tesserafin.md), [import contract](adoption/import-contract.md) |
| Build and test in Docker before you push | [Local CI](local-ci.md) |
| Change/generate the canonical API contract | [OpenAPI contract](openapi-contract.md) |
| Verify the paired generated Web SDK | [SDK provenance gate](../ci/verify-sdk-provenance.sh), [pair lock](../ci/web-pair.lock.json) |
| Understand content-pack semantics | [Content-pack contract](content-pack-contract.md) |
| Follow data-model reliability contracts and remaining work | [Data model reliability](data-model-reliability.md) |
| Understand playback credentials | [Playback credential contract](playback-credential-server-contract.md) |
| Run real-server integration evidence | [End-to-end guide](e2e-real-server.md) |

## Engineering records

The [item persistence contract](item-persistence-conservation.md) records deletion
ownership, history preparation, rollback evidence and remaining conflict cases.

The [metadata access proposal](metadata-provider-decision.md) records dated
primary-source findings and unresolved commercial/distribution questions for
TMDB, TheAudioDB and OMDb. It is pending owner decision and changes no credentials
or provider defaults.

- [Container A1](container/A1-implementation-note.md) and
  [A7](container/A7-server-web-release-pair.md) record implementation/release-pair
  work; start an installation with A3 instead.
- [Distribution records](distribution/) include F0 and W0–W5 build, lifecycle and
  acceptance packets. Their commit IDs, run IDs and exclusions identify what was
  actually measured; they are not a catalogue of downloadable artifacts.
- The design notes of finished migrations are not kept here. They are in the Git
  history, up to commit `ba8d882267`.

For current work and sequencing use
[the roadmap](https://github.com/tesserafin/tesserafin/issues/129), not
an old acceptance packet. No new platform, release, migration compatibility or
hardware support is established by this index.
