# TexTools Font Manager

The Beta font workflow uses the upstream TexTools `xivModdingFramework` for TTMP2 installation and live game-file transactions. Enhancer does not use its former hand-written SqPack DAT/INDEX writer.

## Package workflow

1. Create a font pack with the standalone FontChanger generator and export it as `.ttmp2`.
2. Import the TTMP2 into Enhancer. Enhancer stores the original package under `%APPDATA%/FFXIVLauncherEnhancer/FontProfiles`, verifies its SHA-256, and inspects the manifest and MPD ranges for preview.
3. Select the exact Wizard options, then choose **Preview Font Package**.
4. Only resources under `common/font/` with `.fdt` or `.tex` extensions are passed to TexTools. Other entries in a mixed package are excluded.
5. Choose **Install Font Mod** with the game client fully closed. TexTools parses the TTMP2 again and installs the filtered entries using its transaction engine.
6. **Disable Font Mod** asks TexTools to disable the installed mod and return the affected resources to the original offsets recorded in its mod list.
7. **Uninstall & Delete** asks TexTools to remove the mod-pack entry before deleting the local TTMP2 profile.
8. **Restore Default Fonts** removes every font mod pack that Enhancer itself installed into the currently selected FFXIV installation. It only acts on install records whose profile ID, Enhancer-owned mod-pack name, and game path all match. Each pack is removed through TexTools `Modding.DeleteModPack`; the corresponding Enhancer install record is deleted only after that removal succeeds. Imported TTMP2 packages remain available for reuse.

The bulk restore action does not remove unrelated TexTools or Penumbra mods. If the operation stops partway through, already-removed packs stay removed and unprocessed install records remain so the player can retry. A stale Enhancer record whose matching mod pack no longer exists is cleaned up without deleting any other pack.

## Transaction ownership

The following operations are performed by TexTools:

- TTMP2 manifest/MPD import using `TTMP.GetModpackList` and `TTMP.ImportModPackAsync`.
- DAT and INDEX/INDEX2 write processing using `ModTransaction`.
- Mod state changes using `Modding.SetModpackState`.
- Uninstall using `Modding.DeleteModPack`.

Enhancer does not write SqPack DAT or INDEX bytes itself. It initializes `XivCache` for the selected `game/sqpack/ffxiv` directory, enables the framework's write gate only for the operation, and refuses to proceed while an FFXIV game process is running.

## Restore Default Fonts

The batch restore action is scoped to the selected FFXIV installation. It enumerates Enhancer-owned font profiles and requires all of the following to match before acting:

- The install record's profile ID matches the local TTMP2 profile ID.
- The TexTools mod-pack name is exactly `FFXIV Launcher Enhancer Font <profile-id>`.
- The recorded `game/sqpack/ffxiv` directory matches the selected installation.

For each match, Enhancer asks TexTools to delete that one mod pack through its transaction engine, then removes only that profile's `texTools-font-install.json` sidecar. It does not delete the stored TTMP2 archive. Other TexTools/Penumbra mod packs and other FFXIV installations are not targeted.

This operation restores the resource offsets recorded by TexTools before Enhancer installed each font pack. It is **not** a byte-for-byte restore of official game files. If the recorded base resource was already modified before the Enhancer font pack was installed, the action cannot recreate the official original; use XIVLauncher **Repair game files** or a verified clean source for that underlying resource. FFXIV must be completely closed before this operation.

## Cache and base-resource checks

The TexTools cache is stored under the selected game's `game/mod_cache.db`. Before the framework initializes, Enhancer checks for required cache tables. Missing tables are created from the pinned upstream SQL schema after copying the previous database and SQLite `-wal`/`-shm` sidecars to:

`%LOCALAPPDATA%/SIF Shifts/FFXIVLauncherEnhancer/TexToolsCacheBackups/`

This is a repair of derived cache data only; it does not touch game SqPack files or the TexTools mod list. Enhancer also sets the working directory to the application directory and packages the framework SQL/root-cache resources beside the single-file executable.

Before install, every selected font resource is checked against its original/base offset in the TexTools mod list:

- If another TexTools mod pack already owns the path, the install is stopped before any write. Uninstall that overlapping font pack in TexTools before retrying.
- If the saved base offset points to a DAT that TexTools marks as modified, the install is stopped. Disabling the mod cannot make a modified DAT into an official original. Use XIVLauncher **Repair game files** or restore the resource from a verified clean source.
- If a modified DAT offset has no matching TexTools mod-list entry, the resource is treated as an untracked modification and is also blocked.

Do not delete the TexTools `.modlist`, DAT files, or INDEX files manually. Enhancer does not bypass TexTools' original-offset safety check.

## Framework version and license

- Repository: https://github.com/TexTools/xivModdingFramework
- Version: 3.1.1.7
- Pinned commit: `25b3ae72099c12915eb68a574d1e2b40cee0d1c9`
- License: GPL-3.0

The framework is included as a Git submodule at `external/xivModdingFramework` and referenced directly by the Enhancer project. The integrated Enhancer distribution is therefore licensed under GPL-3.0. Clone with `git clone --recurse-submodules` to obtain the complete corresponding source.

See `RESOURCE_LOADER_PLAN.md` for implementation details and release gates.

## Framework version and license

- Repository: https://github.com/TexTools/xivModdingFramework
- Version: 3.1.1.7
- Pinned commit: `25b3ae72099c12915eb68a574d1e2b40cee0d1c9`
- License: GPL-3.0

The framework is included as a Git submodule at `external/xivModdingFramework` and referenced directly by the Enhancer project. The integrated Enhancer distribution is therefore licensed under GPL-3.0. Clone with `git clone --recurse-submodules` to obtain the complete corresponding source.

See `RESOURCE_LOADER_PLAN.md` for implementation details and release gates.

## Scope and remaining validation

- This Beta integration targets the Windows International client and only the `common/font/*.fdt` and `common/font/*.tex` resources in the `000000` repository.
- A profile is tied to the game installation where it was installed.
- First-time framework cache creation can take longer than later operations.
- The integration still requires a complete disposable-game test: install → launch → disable → launch → uninstall.
- Existing unrelated TexTools/Penumbra mods must be verified as unaffected before Stable promotion.
- TexTools disable/uninstall restores recorded resource offsets; it does not byte-for-byte restore the entire DAT container.

