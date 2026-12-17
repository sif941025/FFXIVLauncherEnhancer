# AI Development Context — FFXIV Launcher Enhancer

> Read this file first, then `docs/HANDOFF.md`, `docs/ARCHITECTURE.md`, and the relevant source files before making changes.

## Repository and source of truth

- Repository: https://github.com/sif941025/FFXIVLauncherEnhancer
- Default branch at handoff creation: `main`.
- Observed README feature baseline: includes account switching, launch modes, OTP, process association, stable/beta separation and isolated Dalamud profiles. README mentions profile isolation v0.1.19; verify the actual project/package version and branch HEAD before every task.
- GitHub source, current branch and CI artifacts are authoritative. Chat history is supporting context only.
- Stable remains v1.1.0 on `main`. Standalone Font Manager is being developed on `feature/standalone-font-manager` in Draft PR #28; it is not part of Stable until merged and released.

## Product purpose

Windows desktop companion for XIVLauncher. It enhances account selection, launch mode selection, OTP entry, process lifecycle management, shortcut customization, beta channel management and isolated Dalamud profiles. It does not replace XIVLauncher.

## Security invariants

1. XIVLauncher remains responsible for account passwords. Do not read, copy, log or persist passwords.
2. OTP secrets are stored in Windows Credential Manager; never move them into JSON, logs, crash reports, GitHub artifacts or source control.
3. Never log OTP secrets or live OTP codes. Redact account identifiers and paths when producing public diagnostics.
4. Process termination must verify PID, process start time and full executable path. Never kill by process name alone.
5. Only manage game/launcher processes positively associated with the current Enhancer-launched session/account. Do not guess or terminate unrelated instances.
6. Preserve stable/beta data isolation and validated rollback backups. Do not overwrite stable user data during beta install/update.
7. Profile copy/delete operations must respect active-game-process guards and preserve configuration path rebasing.
8. Downloads/installers must be validated against expected official asset URLs and published hashes before execution.
9. Do not commit secrets, account data, OTP material, personal logs or unredacted crash dumps.
10. Font-pack imports must enforce archive size/path limits, copy only the expected TTMP manifest/data files, and create the XivAlexander `disable` marker before copying. New packs remain disabled until explicitly enabled.
11. Do not enable, disable, or delete managed font profiles while any FFXIV client is running. Never inject XivAlexander DLLs or edit original game data as part of Font Manager.

## Current documented capabilities

- Reads saved XIVLauncher account list; does not store passwords.
- Selects launch modes: normal Dalamud, disable Dalamud, disable all plugins.
- OTP secrets stored in Windows Credential Manager; TOTP display and autofill.
- Google Authenticator migration QR import, local image decoding, clipboard paste, batch assembly, and supported-entry selection.
- Tracks launched FFXIV processes with PID, start time, executable path and associated account/mode.
- Optional closure of the specific XIVLauncher instance associated with a game session.
- Settings window for launcher path and post-game launcher behavior.
- Built-in and custom HTTP/HTTPS shortcuts.
- Stable release v1.1.0; Beta channel uses separate install/data locations and validated Stable backup/rollback.
- Shared or isolated Dalamud profiles, including plugin/config/UI/VFS data and standard devPlugins path rebasing.
- Standalone Font Manager preview in Draft PR #28: verifies and installs the official FontChanger generator on demand, imports generated TTMP2 packs into `%APPDATA%\\XivAlexander\\TexToolsMods`, and supports enable/disable/delete. Requires XivAlexander Modding at runtime; profiles are shared across clients using the same XivAlexander data directory.

## Required workflow for every task

1. Confirm repository, branch and HEAD commit.
2. Read this file, `docs/HANDOFF.md`, architecture notes and relevant source.
3. Reproduce issue and identify exact UI/logic path.
4. Trace state ownership, async operations, process identity and persistence before editing.
5. Make the smallest safe change; preserve existing settings and profile compatibility.
6. Build and run tests/CI; inspect complete logs.
7. Review diff for security regressions, unrelated deletions and UI regressions.
8. Update handoff, roadmap and changelog.
9. Report commit/PR, files changed, test evidence and manual Windows validation still required.

## Build/test discovery

Do not assume project/solution names or SDK versions from memory. Inspect `.sln`, `.csproj`, workflow files and scripts in the current branch first. Run the documented repository build/test commands after confirming them.

## Communication contract

- Separate verified facts, hypotheses and untested assumptions.
- Never claim a build, installer, release or test succeeded without tool/CI evidence.
- Explain the exact file and behavior changed.
- Preserve the user's existing functionality unless explicitly asked to remove it.
