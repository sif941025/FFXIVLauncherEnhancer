# Resource Loader — SqPack font workflow

## Decision

Use pre-launch SqPack resource replacement (Scheme A). The application does not load XivAlexander or any runtime resource-hook DLL for fonts. FFXIV must read its normal SqPack resources.

## Current implementation

- The Fonts window is now a SqPack font package manager.
- Font Generator exports .ttmp2; the manager stores the original archive under %APPDATA%/FFXIVLauncherEnhancer/FontProfiles.
- Each staged package is inspected without extraction and stored with SHA-256 integrity metadata.
- TTMP2 Simple and Wizard manifests are supported, including the older TTMP2 1.3s simple schema.
- The manager requires explicit Wizard option selection when generating a plan. Single-selection groups are enforced.
- The plan contains only FDT and font-related TEX entries, and preserves their target path, DAT identity, MPD offset/size, and IsDefault flag.
- Duplicate selected target paths and unsupported DAT identifiers are rejected.
- The old .ttmp archive importer and loose .mpl importer have been removed. This does not remove TTMP2 1.3s; that remains a TTMP2 package format.

## Safety boundary

The current implementation stages packages and builds a validated apply plan only. It does not modify .dat, .index, or .index2 files. There is deliberately no live Apply button in this build.

A production write backend must implement all of the following before it can be exposed:

1. Validate the selected FFXIV game directory and current ffxivgame.ver / repository layout.
2. Detect every running FFXIV client for the target installation. If process enumeration or module/path inspection is inconclusive, reject writes.
3. Map each package DatFile and internal path to the exact Windows SqPack repository and index pair.
4. Validate every FDT/TEX payload signature and binary header, not just the archive offset/size.
5. Create a pre-write backup of every affected .dat, .index, and .index2 file, including metadata, size, and SHA-256.
6. Apply changes as a transaction, flush and verify all writes, rebuild/validate index headers and checksums, then write a durable commit journal.
7. Support rollback after any failed write, unexpected shutdown, or interrupted process.
8. Test backup restoration and interrupted-transaction recovery against disposable FFXIV SqPack fixtures and a copied game installation.

## Writer dependency and licensing

The most complete existing TTMP2 + transactional SqPack implementation found is TexTools xivModdingFramework 3.1.1.7. It is GPL-3.0 and targets netstandard2.0, but has a substantial dependency tree and directly writes live DAT/index files through its transaction system. It must not be silently linked into this currently unlicensed repository: doing so would introduce GPL-3.0 licensing obligations for the distributed application. Running it in a separate worker process does not automatically remove those obligations.

The alternative is to implement and test a narrow independent FDT/TEX SqPack writer. No third-party GPL implementation has been copied into this project. Do not enable live writes until one of those approaches is selected and its licensing, rollback, and compatibility requirements are resolved.

## Validation completed

- [x] TTMP2 package inspection for Simple and Wizard layouts.
- [x] MPD range and internal path validation.
- [x] FDT/TEX identification and IsDefault preservation.
- [x] SqPack font package staging with SHA-256 verification.
- [x] Explicit Wizard option selection and single-selection enforcement.
- [x] Duplicate target-path and DAT-identifier checks.
- [ ] Live SqPack write / backup / restore transaction.
- [ ] Interrupted-write recovery.
- [ ] Test against a copied FFXIV installation with XivAlexander absent.