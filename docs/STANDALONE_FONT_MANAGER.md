# Standalone Font Manager — Design and Implementation Notes

## Goal

Provide a font workflow that remains usable when Dalamud is unavailable. Users should be able to prepare and manage FFXIV font packs without installing Penumbra or importing a Dalamud plugin.

This feature is deliberately separate from the existing account, OTP, launch-mode, and Dalamud-profile flows.

## Recommended architecture

1. **Font authoring:** use the standalone `Soreepeong/FFXIV-FontChanger` Windows font generator. Its documented export format is a TexTools `.ttmp2` mod pack. It can create font replacements and add glyph coverage for scripts not present in a regional client.
2. **Pack management:** Enhancer imports a generated `.ttmp2` / `.ttmpl` archive into an Enhancer-owned directory under XivAlexander's user-level `TexToolsMods` folder. It can enable, disable, list, and remove only the profiles it owns.
3. **Runtime overlay:** XivAlexander remains an optional external runtime dependency. Its TTMP overlay presents replacement resources to the game process without editing the original game data files. The manager must not silently install its native DLL or turn on global auto-loading.
4. **Dalamud:** no Dalamud API or plugin is used by this feature. The `FontChanger.DalamudPlugin` project is explicitly not the runtime path for this requirement.

## Compatibility facts verified during implementation

- The XivAlexander stable release visible in its official Releases page is `v1.14.9.3`; the newer `v1.14.10.0-TESTING` release is explicitly a testing prerelease and includes untested / higher-breakage-risk options. Do not silently install the testing build.
- XivAlexander's v1.14.9.0 release notes say several more invasive modding features were removed while TTMP / file replacement support remained.
- XivAlexander's Modding documentation describes extracting TTMP archives into `TexToolsMods` subfolders containing `TTMPL.mpl` and `TTMPD.mpd`, with a `disable` marker to disable a pack. It also describes path-order loading.
- The official font generator's latest published release located for this work is `0.0.0.13`, asset `XivRes.FontGenerator64.zip`. The official release metadata publishes SHA-256 `a0c1cd0427c32e8f6bd7848182b7a7111ed8ec184ef76e386ca340509568169b`.
- Both upstream projects publish Apache-2.0 licenses. Any future redistribution must preserve the required license and notice files.

## Current implementation in this branch

- Added `StandaloneFontModService`.
- Supports importing `.ttmp2` / `.ttmpl` files into Enhancer-owned XivAlexander mod folders.
- Newly imported profiles are disabled by default.
- Supports listing, enabling, disabling, and deleting profiles.
- Uses a staging directory and validates archive paths, symbolic links, entry count, expanded size, and the required TTMP manifest/data pair.
- Copies only `TTMPL.mpl`, `TTMPD.mpd`, and optional `choices.json` into the managed folder.
- Does not edit FFXIV game data, inject a DLL, launch XivAlexander, or manipulate game processes.

## Important limitations for the first milestone

- The first milestone uses the XivAlexander user-level mod directory and therefore treats font packs as a **shared profile set**, not per-XIVLauncher-account settings. Multiple game clients using the same XivAlexander data directory can see the same enabled packs.
- Importing or toggling a pack does not hot-reload the game. The user should restart the game unless the installed runtime and the specific mod explicitly support a safe reload.
- The user must have XivAlexander installed and its Modding feature enabled for the overlay to be active. Enhancer will not enable global automatic loading or modify the game folder as a side effect.
- Fonts must contain the glyphs required by the target language. Selecting a font without Chinese glyph coverage cannot make missing Chinese characters appear.
- Some in-game text uses fonts outside the standard AXIS / Jupiter / Meidinger / TrumpGothic families. The font generator documents these unaffected areas.

## Planned UI work

- Add a dedicated **Fonts** window, separate from the account-side Dalamud profile selector.
- Show whether the default XivAlexander `TexToolsMods` directory exists and let the user choose another directory.
- Import a generated TTMP pack, rename it, enable/disable it, and remove it.
- Offer a button to install/open the official standalone FontChanger generator after validating the downloaded archive against upstream SHA-256.
- Show a clear warning when XivAlexander is not detected or when game/runtime compatibility has not been verified.
- Never auto-apply a font profile while a game process is running. Ask the user to restart the game for changes to take effect.

## Release target

Treat this as a new feature milestone, tentatively `v1.2.0`. Do not change the Stable version metadata or publish a release until the UI, generator setup, compatibility checks, tests, and Windows manual validation are complete.
