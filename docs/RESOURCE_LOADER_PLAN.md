# Resource Loader — SqPack backend plan

## Decision

Use the pre-launch SqPack modification model (Scheme A). Do not use XivAlexander as the text/font resource provider. The game must read its normal SqPack files; no runtime DLL injection or Dalamud dependency is part of this design.

The implementation is staged. The first stage is read-only TTMP2 inspection. Actual game-file writes stay disabled until backup, rollback, process guards, and current-game compatibility checks are implemented and tested.

## Findings from the user's TTMP2 sample

The previously supplied `Untitled.ttmp2` was inspected directly:

- ZIP container with `TTMPL.mpl` and `TTMPD.mpd`.
- `TTMPVersion` is `1.3s` (legacy simple package format).
- 86 manifest entries: 54 `.fdt` and 32 `.tex`.
- All 86 entries have `IsDefault = true`.
- All inspected payload ranges fit inside the MPD entry; no duplicate internal paths were found.

The `IsDefault` flag must not be treated as “empty” or “skip”. The upstream framework's data model documents default entries as valid copies of original game assets retained for compatibility. The inspector therefore preserves the flag and validates every resource's offset/size.

These checks validate the archive structure and manifest ranges only. They do not prove that the FDT/TEX payload bytes are valid for the current game build.

## Architecture

### 1. Main WPF application

The main Enhancer process owns the UI, selected game installation, current process guard, settings, and user confirmation. It must not reference the GPL SqPack framework directly.

### 2. Read-only TTMP2 inspector

- Open TTMP2 as a ZIP archive without extracting its entries to disk.
- Locate exactly one MPL manifest and one MPD payload entry.
- Support simple packages and wizard packages, including legacy versions such as `1.3s`.
- Preserve group/option hierarchy and all manifest resource metadata.
- Validate internal resource paths, MPD offsets, payload sizes, duplicate paths, and supported extensions.
- Identify FDT font-description files and TEX font textures.
- Do not write to the game directory.

### 3. SqPack backend / worker

The TexTools `xivModdingFramework` is the most complete existing candidate located for TTMP2 import and transactional SqPack writes. It targets `netstandard2.0`, can be referenced by modern .NET projects, and its current upstream project is version 3.1.1.7. It is licensed GPL-3.0 and has a substantial dependency set.

Do not add this framework as a direct dependency of the Enhancer WPF executable. Evaluate a separately built worker process with a narrow JSON-over-stdin/stdout protocol. A process boundary is an architectural isolation mechanism, not a legal guarantee that distribution obligations disappear. Before packaging/distributing the worker with Enhancer, confirm the intended license and provide the GPL notices and corresponding source required for the worker.

The worker protocol should initially expose only:
- `inspect`: read archive metadata and list resources.
- `validate`: verify selected font resource payload ranges and binary headers.
- `backup`: create and verify an external recovery snapshot.
- `apply`: remain disabled until explicit acceptance tests pass.
- `restore`: restore a previously verified snapshot transactionally.

### 4. Backup and rollback

Before a SqPack mutation:
- Confirm no FFXIV process from the target installation is running.
- Snapshot the affected index/index2 and DAT files outside the game folder.
- Record game version, installation identity, original file sizes, SHA-256 hashes, backup file paths, selected package hash, and transaction ID in a manifest.
- Verify every backup hash before enabling the write operation.
- Write to a temporary transaction area first; commit only after preflight checks succeed.
- Preserve a recovery journal so interrupted operations can be detected on next launch.
- Do not automatically restore a backup across a game update unless its game version and original file hashes still match.

Rollback must be tested using both normal completion and forced interruption scenarios. No production write button is enabled until those tests pass.

### 5. Game process safety

SqPack changes are installation-wide, not per-process:
- Every game instance using the same installation will see the same modified resources.
- Different simultaneous text packs per game instance are not supported by this approach.
- Any resource apply/restore operation is blocked while any process using the target installation is running, including instances not launched by Enhancer.
- If process identity/path inspection is denied or uncertain, fail closed and block writes.
- Do not modify index or DAT files while the game is running.

### 6. Scope of first usable release

First target only FDT/TEX font resources from TTMP2. Do not import arbitrary models, materials, metadata, or other assets. Do not install every option in a wizard package implicitly; require explicit option selection and show duplicate-path precedence before applying.

## Acceptance criteria

- [ ] Inspect the supplied legacy `1.3s` package through the application UI and preserve its 86 manifest entries.
- [ ] Parse simple and wizard packages.
- [ ] Reject unsafe internal paths and invalid/overflowing MPD ranges.
- [ ] Validate FDT and TEX payload signatures/headers before writing.
- [ ] Show the exact selected files/options and target game installation.
- [ ] Block all writes when any matching game process is active or process state is unknown.
- [ ] Create and SHA-256 verify backups of every file that may be changed.
- [ ] Restore exactly the original index/DAT state after a test apply.
- [ ] Recover safely after an interrupted write.
- [ ] Demonstrate game startup with no XivAlexander resource hook enabled.
- [ ] Keep production write/apply disabled until all preceding safety criteria pass.

## Current status

- [x] Create isolated feature branch `feature/sqpack-resource-loader`.
- [x] Confirm candidate framework and its GPL-3.0 licensing.
- [x] Inspect the user's TTMP2 container and MPL/MPD layout.
- [x] Commit the read-only TTMP2 inspector and automated tests.
- [x] Add a read-only Font Resource Manager window for package inspection.
- [ ] Resolve the worker licensing/distribution approach.
- [ ] Implement backup/recovery worker.
- [ ] Implement guarded SqPack apply/restore and game validation.
