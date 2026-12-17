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

## Transaction ownership

The following operations are performed by TexTools:

- TTMP2 manifest/MPD import using `TTMP.GetModpackList` and `TTMP.ImportModPackAsync`.
- DAT and INDEX/INDEX2 write processing using `ModTransaction`.
- Mod state changes using `Modding.SetModpackState`.
- Uninstall using `Modding.DeleteModPack`.

Enhancer does not write SqPack DAT or INDEX bytes itself. It initializes `XivCache` for the selected `game/sqpack/ffxiv` directory, enables the framework's write gate only for the operation, and refuses to proceed while an FFXIV game process is running.

## Scope and limitations

- This first integration is restricted to the International client's `common/font/*.fdt` and `common/font/*.tex` resource paths in the `000000` repository.
- A profile is bound to the game installation where it was installed. Uninstall it from that game installation before moving it to another one.
- The first use may take longer while TexTools initializes its cache.
- TexTools' disable/uninstall restores its recorded resource offsets. It is not a byte-for-byte snapshot restore of the complete DAT files; appended but unreferenced data may remain in the DAT container.
- Do not operate while the game client is running. Keep a separate game backup before Beta testing.
- The framework transaction integration still needs an end-to-end test on a disposable full FFXIV installation. This feature must remain Beta-only until install → launch → disable → uninstall has been verified.

## Framework version and license

- Repository: https://github.com/TexTools/xivModdingFramework
- Version: 3.1.1.7
- Pinned commit: `25b3ae72099c12915eb68a574d1e2b40cee0d1c9`
- License: GPL-3.0

The framework is included as a Git submodule at `external/xivModdingFramework` and referenced directly by the Enhancer project. The integrated Enhancer distribution is therefore licensed under GPL-3.0. Clone with `git clone --recurse-submodules` to obtain the complete corresponding source.

See `RESOURCE_LOADER_PLAN.md` for implementation details and release gates.
