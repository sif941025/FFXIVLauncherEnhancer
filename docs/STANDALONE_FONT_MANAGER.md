# Standalone Font Manager — Design and Implementation Notes

## Goal

Provide a font workflow that remains usable when Dalamud is unavailable. Users should be able to prepare and manage FFXIV font packs without installing Penumbra or importing a Dalamud plugin.

This feature is deliberately separate from the existing account, OTP, launch-mode, and Dalamud-profile flows.

## Recommended architecture

1. **Font authoring:** use the standalone `Soreepeong/FFXIV-FontChanger` Windows font generator. Its documented export format is a TexTools `.ttmp2` mod pack. It can create font replacements and add glyph coverage for scripts not present in a regional client.
2. **Pack management:** Enhancer imports `.ttmp` / `.ttmp2` archives or a standalone `TTMPL.mpl` with its companion `TTMPD.mpd` into an Enhancer-owned directory under XivAlexander's user-level `TexToolsMods` folder. It lists all recognized packs in that directory, while only enabling, disabling, and deleting profiles it owns.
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
- Supports importing `.ttmp2` files exported by the official font generator into Enhancer-owned XivAlexander mod folders.
- Newly imported profiles are disabled by default.
- Supports listing, enabling, disabling, and deleting Enhancer-owned profiles.
- Lists other valid TTMP folders already present in XivAlexander's `TexToolsMods` directory as read-only external packs; their `disable` marker is reflected in the status.
- Uses a staging directory and validates archive paths, symbolic links, entry count, expanded size, and the required TTMP manifest/data pair.
- Copies only `TTMPL.mpl`, `TTMPD.mpd`, and optional `choices.json` into the managed folder.
- Does not edit FFXIV game data, inject a DLL, launch XivAlexander, or manipulate game processes.

## Important limitations for the first milestone

- The first milestone uses the XivAlexander user-level mod directory and therefore treats font packs as a **shared profile set**, not per-XIVLauncher-account settings. Multiple game clients using the same XivAlexander data directory can see the same enabled packs.
- Importing a pack does not hot-reload the game. Enabling, disabling, or deleting profiles is blocked while a detected FFXIV game process is running; close all game clients first, then restart after changing a profile.
- The user must have XivAlexander loaded by the game and its Modding feature enabled for the overlay to be active. Closing the XivAlexander control window does not unload its DLL from an already-running game process; fully exit FFXIV to test changes. Disabling Dalamud does not disable XivAlexander.
- The Font Manager inspects per-client `game.*.json` files used by XivAlexander 1.14.9.3 as well as newer `config.runtime.json` files. It reads legacy `UseModding` and `AdditionalTexToolsModPackSearchDirectories` and current nested `Modding.Enabled` / TTMP search-directory settings, along with the separate native `FontReplacement.Enabled` switch.
- The default XivAlexander 1.14.9.3 TTMP folder is `%APPDATA%\\XivAlexander\\TexToolsMods`; the version's own `VirtualSqPacks` code always includes `ResolveConfigStorageDirectoryPath()\\TexToolsMods` and then appends any `AdditionalTexToolsModPackSearchDirectories`. The UI checks these paths before enabling a profile.
- When FFXIV is running, the Font Manager inspects its loaded modules for `XivAlexander64.dll` / `XivAlexander32.dll` or a proxy DLL whose version metadata identifies XivAlexander. If Windows denies module inspection, the state is reported as unknown rather than "not injected".
- XivAlexander's native `FontReplacement` feature is independent of its TTMP `Modding` feature. It can continue applying an older font configuration even when all Enhancer-managed TTMP profiles are disabled. Turn it off in XivAlexander's Font Replacement settings when testing TTMP font packs.
- The manager's "Enabled" label only reflects the presence or absence of the TTMP `disable` marker. For external packs, the entry is read-only and the marker is only observed. The separate process-level injection check confirms whether XivAlexander is loaded in a running FFXIV process, but the pack itself is only scanned on game startup.
- Fake Launch is a local development/test session only. It uses the official Injector's fake arguments and does not read or submit account credentials, create an authenticated online session, or grant access to online characters or servers. It is not a login bypass.
- **Restore Original Fonts** disables every Enhancer-managed font profile and sets `FontReplacement.Enabled=false` in each saved game section that currently enables XivAlexander's native font replacement. It creates a timestamped backup of `config.runtime.json` before changing it.
- The reset action does not disable or modify third-party TTMP packs, other XivAlexander features, or FFXIV game data. Other active font packs can still override fonts and must be reviewed separately.
- Fonts must contain the glyphs required by the target language. Selecting a font without Chinese glyph coverage cannot make missing Chinese characters appear.
- Some in-game text uses fonts outside the standard AXIS / Jupiter / Meidinger / TrumpGothic families. The font generator documents these unaffected areas.

## UI delivered in this branch

- Added a **Fonts** button on the main window and a separate Font Manager window; it does not reuse the Dalamud profile selector.
- Shows the XivAlexander user-level `TexToolsMods` directory and can open it in Explorer.
- Imports `.ttmp`, `.ttmp2`, or standalone `TTMPL.mpl` plus its sibling `TTMPD.mpd`, assigns an optional display name, and adds it as a disabled profile. Files and folders can also be dragged onto the window; multiple supported files are imported independently with per-file errors shown.
- Lists every valid TTMP pack in the configured XivAlexander `TexToolsMods` directory, including packs installed by other tools. External packs are read-only; Enhancer-owned profiles support enable, disable, and delete.
- Uses a dedicated outer ScrollViewer with explicit mouse-wheel routing so the list scrolls reliably even when the pointer is over action buttons.
- Uses readable custom button styles for default, accent, danger, hover, pressed, and disabled states.
- Adds **Fake Launch (Test)** to the main window. It invokes the official Dalamud Injector `launch -f` development mode using the configured XIVLauncher game path (or lets the user select `ffxiv_dx11.exe`). It offers a choice to load the shared plugins or Dalamud only.
- Shows a compact XivAlexander runtime summary with expandable details; enlarges the font profile list and improves text legibility.
- Adds **Restore Original Fonts**, with a confirmation prompt, pre-change config backup, and explicit reporting of third-party packs left untouched.
- Downloads the official standalone FontChanger v0.0.0.13 generator on demand, verifies the exact upstream SHA-256, recognizes the release's `XivRes.FontGenerator64.exe` package name, checks that the executable is AMD64, extracts it into the Enhancer tools folder, and opens it.
- The current injection detector requires permission to inspect the running FFXIV process modules. Protected or elevated processes may show an unknown state if Windows denies access. Portable/custom XivAlexander config paths are not auto-discovered yet.
- Does not automatically close, restart, or hot-reload a game. Importing a new pack leaves it disabled; enabling, disabling, or deleting profiles is blocked while any detected FFXIV game process is running.

## Chinese glyph coverage

- For the International client, the FontChanger README documents `ChnAXIS` for generating Chinese glyph coverage; `KrnAXIS` is for Korean.
- The FontChanger resource menu also includes `TCAXIS`, described in its release history as the Traditional Chinese font for the Userjoy Games client. This is a separate regional-client preset, not the general choice for an International client.
- The selected Windows font still needs to contain the Chinese glyphs required by the user. A replacement preset cannot create missing glyphs from a font that does not include them.
- Some interface or decorative text is outside the font families documented by FontChanger and will not be changed by this workflow.

## Release target

Treat this as a new feature milestone, tentatively `v1.2.0`. Do not change the Stable version metadata or publish a release until CI, compatibility checks, Beta testing, and Windows manual validation are complete.

## Dalamud Fake Launch test mode

- The main-window **Fake Launch (Test)** action reads `GamePath` from `%APPDATA%\\XIVLauncher\\launcherConfigV3.json`. If no valid game executable is found, the user can select `game\\ffxiv_dx11.exe`; that path is stored in Enhancer settings for later tests.
- The service starts the installed official `Dalamud.Injector.exe` with the upstream `launch -f -g <ffxiv_dx11.exe> -m inject` command. It provides the shared Dalamud configuration, plugin, asset, runtime, temp, and log paths.
- At launch, the user chooses whether to load the shared installed plugins or start with Dalamud only (`--no-plugin`). All existing FFXIV game processes must be closed first.
- The official Fake Launch command supplies local development arguments. It does not read or submit XIVLauncher credentials, OTP secrets, or account session tokens, and it cannot create a valid online login or enter online characters/servers.
