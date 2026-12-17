# Resource Loader — SqPack font workflow

## Decision

Use pre-launch SqPack resource replacement (Scheme A). The font workflow does not load XivAlexander or any runtime resource-hook DLL. FFXIV reads the normal SqPack repositories.

## Current implementation

- The Fonts window imports TTMP2 packages and retains the original archive under %APPDATA%/FFXIVLauncherEnhancer/FontProfiles with SHA-256 integrity metadata.
- TTMP2 Simple and Wizard manifests are supported, including the 1.3s simple schema.
- Wizard plans require explicit option selection and enforce single-selection groups.
- The apply plan retains FDT/TEX target paths, DAT identity, MPD offset/size, and IsDefault.
- MPD payloads are extracted only after rechecking the original package hash and comparing the apply plan against the freshly inspected manifest.
- The SqPack writer copies existing Type 2 FDT and Type 4 TEX blocks without re-encoding them.
- INDEX1 and INDEX2 offset editing includes exact-path synonym table entries, and refreshes affected segment/header SHA-1 digests.
- The first writer is restricted to existing common/font FDT/TEX resources already indexed in the Windows International client's 000000.win32.dat0 repository. It does not create new index entries or write other DAT numbers.
- Apply/Restore UI is enabled in Beta builds only. Stable release remains unchanged.

## Write transaction and safety controls

1. Resolve the selected game directory and verify ffxivgame.ver.
2. Reject missing, reparse-point, malformed, or unsupported SqPack targets.
3. Detect running ffxiv_dx11 / ffxiv client processes; if process enumeration is inconclusive, reject writes.
4. Acquire a per-installation mutex to prevent overlapping writers.
5. Back up DAT0, INDEX, and INDEX2 and verify their sizes and SHA-256 hashes.
6. Stage an extended DAT0 and the updated INDEX/INDEX2 files beside the originals.
7. Verify the Type 2/Type 4 payload structures, all staged offsets, and byte-for-byte payload contents.
8. Journal each atomic live-file replacement and verify live-file hashes and resource pointers.
9. Roll back replaced files from the verified snapshot after a caught commit error.
10. Restore Original validates the FFXIV version and all backup hashes before replacing files. It also snapshots the pre-restore state, journals progress, and can return to that state after an interrupted restore.

The transaction journal and backups are stored under sqpack/ffxiv/.ffxiv-launcher-enhancer-backups/<transaction-id>/. A backup from a different FFXIV version is deliberately refused.

## Remaining release gate

- [x] TTMP2 package inspection for Simple and Wizard layouts.
- [x] MPD range and internal path validation.
- [x] FDT/TEX identification and IsDefault preservation.
- [x] SqPack font package staging with SHA-256 verification.
- [x] Explicit Wizard option selection and single-selection enforcement.
- [x] Duplicate target-path and DAT-identifier checks.
- [x] Existing INDEX1 / INDEX2 offset updates and exact-path synonym support.
- [x] DAT0 append, header digest, and selected-payload read-back verification.
- [x] SHA-256 backups, transaction journal, rollback, Restore Original, and synthetic interruption tests.
- [x] Running FFXIV process guard and per-installation writer mutex.
- [ ] Integration test against a complete copied FFXIV Windows International installation.
- [ ] Verify the exact supported font resource set and INDEX synonym distribution on a current game installation.
- [ ] Verify a real Apply → launch FFXIV → Restore cycle on a disposable game copy before enabling the feature in Stable.

Until the copied-install integration gate passes, this remains an experimental Beta feature and is restricted to existing common/font resources in 000000.win32.dat0.

## Writer dependency and licensing

The most complete existing TTMP2 + transactional SqPack implementation found is TexTools xivModdingFramework 3.1.1.7. It is GPL-3.0 and targets netstandard2.0, but has a substantial dependency tree and directly writes live DAT/index files through its transaction system. It is not linked into this currently unlicensed repository; doing so would introduce GPL-3.0 licensing obligations for the distributed application. No third-party GPL implementation has been copied into this project.
