# Font resource engine — TexTools integration

## Decision

Use TexTools `xivModdingFramework` as the TTMP2 import and live SqPack transaction engine. Do not maintain a second hand-written DAT/INDEX writer in Enhancer.

The framework is pinned as a Git submodule at:

- Repository: https://github.com/TexTools/xivModdingFramework
- Version: 3.1.1.7
- Commit: `25b3ae72099c12915eb68a574d1e2b40cee0d1c9`
- License: GPL-3.0

The WPF application references the framework project directly. Because it is linked into the same distributed application, this project treats the integrated Enhancer distribution as GPL-3.0. The matching source is obtained with `git clone --recurse-submodules`.

## Responsibilities

### Enhancer owns

- The Font Manager UI and user-selected game installation.
- Local TTMP2 archive storage and SHA-256 verification.
- Safe package inspection, option selection, and preview.
- A strict allow-list: only `common/font/*.fdt` and `common/font/*.tex` entries are passed to the framework.
- Explicit user actions for install/enable, disable, and uninstall.
- Game-process exclusion before any write operation.
- A small profile sidecar that maps an Enhancer profile to the TexTools mod-pack identifier and target game installation.

### TexTools framework owns

- Parsing the TTMP2 manifest and MPD data for installation.
- Writing the selected resource data through `TTMP.ImportModPackAsync`.
- DAT and INDEX/INDEX2 transaction processing through `ModTransaction`.
- Recording the original resource offsets and managing the mod-list state.
- Enabling/disabling a mod with `Modding.SetModpackState`.
- Removing a mod and returning its resources to their recorded previous offsets with `Modding.DeleteModPack`.

Enhancer does not copy, reimplement, or call its own SqPack DAT/INDEX writer. Non-font entries from a mixed TTMP2 package are not passed to the framework.

## Transaction flow

1. Resolve the selected FFXIV game folder to `game/sqpack/ffxiv` and verify the version file.
2. Refuse operations while an FFXIV game client process is running.
3. Initialize `XivCache` for the selected international game installation.
4. Verify the stored TTMP2 package and the selected font-only preview plan.
5. Use `TTMP.GetModpackList` to resolve the manifest and chosen simple/wizard entries.
6. Filter the chosen entries to safe `common/font` FDT/TEX resources in repository `000000`.
7. Begin a TexTools `ModTransaction`, import only those font entries, and commit through the framework.
8. Persist the framework mod-pack name so the user can enable, disable, or uninstall the same font profile later.

The framework writes its mod-list and game resources according to its own transaction model. Disabling or deleting a font mod restores the resource offsets recorded by TexTools. This is not the same as restoring a byte-for-byte snapshot of the three SqPack files; appended, now-unreferenced data may remain in DAT storage.

## Cache integrity and original-resource safety

Before initializing the framework, Enhancer now ensures the process working directory is the application base directory and that the framework's `Resources/SQL` schema and `Resources/DB/item_sets.db` are deployed beside the single-file executable. This is required because the pinned framework resolves these resources relative to the entry assembly/application directory.

If an existing `game/mod_cache.db` is missing tables from the framework's schema, Enhancer backs up the cache database and any SQLite WAL/SHM sidecars under the local application data directory, then applies the upstream `CREATE TABLE IF NOT EXISTS` schema. This repairs derived cache structure only; it does not modify game DAT, INDEX, INDEX2, or TexTools mod-list files.

Before starting a write transaction, Enhancer reads each selected font path's base/original offset using the same `forceOriginal` behavior used by TexTools import. It blocks the operation if:
- A selected path is already owned by another TexTools mod-list entry (to avoid silently replacing that package's record), or
- Its stored base offset points to a DAT that TexTools identifies as modified.

The UI reports each conflicting resource and any owning TexTools mod pack. A recorded, safe base can be freed by uninstalling the overlapping font pack in TexTools. If the stored base itself points to a modified DAT, merely disabling/uninstalling the overlay cannot recreate an official base; the game resource must be repaired through the launcher or restored from a verified clean source. Enhancer never bypasses TexTools' `AssertOriginalOffsetIsSafe` guard.

## .NET single-file application path compatibility

The pinned upstream framework originally derives its application directory from `Path.GetDirectoryName(Assembly.GetEntryAssembly().Location)`. In a .NET single-file deployment, the entry assembly's `Location` is an empty string, so `GetDirectoryName` returns null. During `XivCache` rebuild, the framework then calls `Path.Combine(cwd, "Resources", ...)`, which throws `ArgumentNullException` with parameter `path1`.

The Beta and Stable build workflow applies `scripts/ApplyTexToolsSingleFileCompatibility.ps1` immediately after recursively checking out the pinned submodule. It replaces all 17 instances of the single-file-incompatible entry-assembly path expression across the framework's cache, console-config, skeleton, model and texture helpers with `AppDomain.CurrentDomain.BaseDirectory`. This is the process application directory and remains valid when managed assemblies are bundled into the single-file EXE.

The patch is intentionally applied to the checked-out submodule during the build rather than modifying upstream history. The script checks the expected occurrence count in every pinned source file and fails closed if the upstream source changes unexpectedly. CI verifies that no old `Assembly.GetEntryAssembly().Location` lookup remains in the targeted files after patching. Anyone building this source manually must run the same script after `git clone --recurse-submodules` and before `dotnet build/publish`.

## Current limitations and release gates

- The first integration targets the Windows International client and font resource paths under `common/font`.
- It is Beta-only. Do not promote it to Stable until a disposable full-game-copy test passes.
- The framework initializes its cache on first use. Initial setup can be slower than subsequent operations.
- A profile is bound to the game installation where it was installed. It must be uninstalled from that installation before moving it to another one.
- A full in-game font-render test, disable test, and uninstall test are still required.
- The framework and its transitive NuGet dependencies need ongoing version and license review.
- The upstream framework transaction model is used as-is; Enhancer does not claim to create an independent SHA-256 snapshot of every live SqPack file.

## Validation

- [x] Pin the upstream framework submodule to a specific commit.
- [x] Add the framework project reference and recursive submodule checkout to CI.
- [x] Remove the custom DAT/INDEX writer source and its tests from this branch.
- [x] Add a font-only adapter using the framework TTMP2 parser and transaction APIs.
- [x] Add pre-initialization checks/repair for missing TexTools cache tables with sidecar backups.
- [x] Ensure the framework SQL schema and root cache DB are deployed beside the single-file application.
- [x] Add preflight detection for overlapping TexTools mod records and base offsets in modified DAT files.
- [x] Patch upstream entry-assembly directory lookups for .NET single-file EXE deployments.
- [ ] Pass Windows x64 CI with the framework restored from the submodule and compatibility patch applied.
- [ ] Verify cache repair against a real International installation containing an incomplete cache.
- [ ] Test install → launch FFXIV → disable → launch → uninstall on a disposable complete game installation.
- [ ] Verify that unrelated existing TexTools/Penumbra mods remain unaffected.
