# SqPack Font Manager

The font workflow uses pre-launch SqPack replacement. It does not use XivAlexander or another runtime resource-hook DLL.

## Package workflow

1. Create a font replacement with the standalone Font Generator and export it as .ttmp2.
2. Import the TTMP2 file in the Enhancer SqPack Font Manager.
3. The app validates the MPL/MPD archive, the package SHA-256, resource paths, MPD payload ranges, and FDT/TEX block structures.
4. For Wizard packages, select the exact options to include. Single-selection groups are enforced.
5. Preview the planned resources, including the SqPack path, DAT identity, MPD offset/size, and IsDefault flag.

Only .ttmp2 is accepted. Legacy .ttmp and loose .mpl import paths have been removed. TTMP2 manifest version 1.3s remains supported.

## Live writer scope

The first writer is intentionally constrained to the Windows International client repository:

- Resource paths must already exist in the 000000.win32.index and 000000.win32.index2 files.
- Only common/font/*.fdt and common/font/*.tex resource paths are accepted.
- All selected resources must target 000000.win32.dat0 (TTMP2 DatFile value 000000).
- The writer does not create new INDEX/INDEX2 resource entries, write other DAT numbers, or apply general game mods.

FDT Type 2 and TEX Type 4 blocks are copied from the TTMP2 MPD without re-encoding. DAT0 is extended at 128-byte SqPack alignment boundaries. The data-size field at DAT0 header offset 0x0C is interpreted in 128-byte units. The writer requires the declared data length to match the physical file length exactly; extra trailing bytes are not automatically adopted or discarded. It verifies both the DAT0 header SHA-1 and (when present) the data-area SHA-1 covering bytes from offset 0x800 to EOF. A mismatch is reported before backup or writes; it does not repair or rewrite an inconsistent source header. The writer updates the DAT0 header size/digests, the existing INDEX and INDEX2 offsets, and the relevant SHA-1 segment/header digests. Exact-path synonym-table entries are handled separately from primary hash entries.

## Transaction and recovery

Before changing live files, the writer:

1. Resolves the selected game directory and reads ffxivgame.ver.
2. Refuses to proceed while any ffxiv_dx11 or ffxiv game process is running, or if process enumeration cannot be trusted.
3. Acquires a per-installation writer mutex.
4. Creates SHA-256-verified backups of 000000.win32.dat0, 000000.win32.index, and 000000.win32.index2.
5. Stages the enlarged DAT0 and rewritten INDEX/INDEX2 files beside their targets.
6. Reads back every selected resource payload and verifies each updated index offset before committing the staged files.
7. Journals each live-file replacement and automatically restores the original snapshots after a caught commit failure.

The backup journal is stored under:

sqpack/ffxiv/.ffxiv-launcher-enhancer-backups/<transaction-id>/

Use Restore Original to restore the three original files from the latest verified transaction backup. Restore itself snapshots the current state first and can roll back an interrupted restore. Restore is blocked if ffxivgame.ver no longer matches the backup version; this avoids overwriting files from a newer game patch. Keep the backup until the game has been launched and verified.

## Validation status

Automated tests cover:

- FFXIV path-hash and INDEX1/INDEX2 offset editing.
- Synonym-table lookups and exact-path offset updates.
- DAT0 append, header digest updates, and FDT/TEX payload preservation.
- Backup verification, restore, and interrupted commit/restore recovery.
- Running-game process guard and rejection of unsupported DAT identifiers.

TTMP2 1.3s Type 2 FDT and Type 4 TEX structures have been checked against the package layout. The writer has **not yet been integration-tested against a complete copied FFXIV installation**, so Apply remains an experimental Beta feature. Make a separate game backup before first use and do not enable this feature in Stable until a copied-install integration test has passed.

## Writer dependency and licensing

The most complete existing TTMP2 + transactional SqPack implementation found is TexTools xivModdingFramework 3.1.1.7. It is GPL-3.0 and targets netstandard2.0, but has a substantial dependency tree and directly writes live DAT/index files through its transaction system. It is not linked into this currently unlicensed repository; doing so would introduce GPL-3.0 licensing obligations for the distributed application. No third-party GPL implementation has been copied into this project.

See RESOURCE_LOADER_PLAN.md for the remaining compatibility gate.


## Windows administrator privileges

The Windows application manifest requests `requireAdministrator`. Windows therefore displays a UAC consent/credential prompt every time Enhancer is launched. This is intentional because applying or restoring SqPack files under protected installation folders such as `Program Files (x86)` requires elevated access.

The installer remains per-user (`PrivilegesRequired=lowest`); elevation is requested when the installed application starts, not while installing it.

Processes started by an elevated Enhancer may inherit its elevated token. In particular, launching XIVLauncher from the Enhancer can launch XIVLauncher elevated as well. Users who need XIVLauncher to remain unelevated should start it separately from Windows Explorer.
