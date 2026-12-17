# Current Development Handoff — FFXIV Launcher Enhancer

**Last initialized:** 2026-12-17  
**Repository:** `sif941025/FFXIVLauncherEnhancer`  
**Stable branch:** `main`  
**Stable version:** `v1.1.0`  
**Active feature branch:** `feature/standalone-font-manager`  
**Draft PR:** https://github.com/sif941025/FFXIVLauncherEnhancer/pull/28

## Current task — Standalone Font Manager

A standalone font-management workflow is being developed separately from Dalamud profile management. It is not part of Stable until PR #28 is reviewed, CI passes, and Windows manual validation is complete.

### Implemented in the feature branch

- A dedicated Fonts button and a separate Font Manager window.
- On-demand download of the official FFXIV-FontChanger v0.0.0.13 generator, with upstream SHA-256 verification before extraction.
- TTMP2 import into Enhancer-owned folders under `%APPDATA%\\XivAlexander\\TexToolsMods`.
- New profiles are disabled before any mod files are copied, avoiding a partially imported pack appearing enabled.
- Profile listing, enable/disable and delete; profile toggling and deletion are blocked while a detected FFXIV game process is running.
- Safe archive extraction limits and ZIP path traversal checks.
- 11 automated font-profile tests were recorded as passing in the first CI attempt. That CI run later failed at app compilation because the two new service files lacked explicit `System.IO` imports; both imports have since been added. Verify the latest PR Actions run before making any success claim.

### Runtime and compatibility boundaries

- FontChanger generates the font pack; XivAlexander provides the in-game TTMP overlay.
- XivAlexander must already be installed and its `Modding → Enable` setting enabled. Enhancer does not install/inject the XivAlexander DLL or configure global automatic loading.
- Profiles are shared by FFXIV clients using the same XivAlexander configuration directory; they are not account-specific.
- Font profile changes require all game clients to be closed before enabling, disabling or deleting profiles, then the game must be restarted.
- For the International client, FontChanger documents `ChnAXIS` for Chinese glyph coverage. `TCAXIS` is intended for the Userjoy Traditional Chinese regional client. The chosen Windows font must contain the required glyphs.
- This feature does not edit original game data files, terminate processes, or hot-reload the game.

## Next actions

1. Confirm the latest PR #28 head SHA and final Windows CI result.
2. Inspect complete build/test logs, including the WPF/XAML compilation and installer packaging steps.
3. Fix any remaining compile, static verification or test failures on the feature branch.
4. Manually validate on Windows: download/open FontChanger; create an International-client Chinese font pack; export TTMP2; import; confirm disabled default; close all game clients; enable; launch through XivAlexander; verify Chinese glyphs; disable/delete after closing all clients.
5. Validate that multiple game clients share the expected profile state and that the UI blocks changes while any client is running.
6. Keep Stable at v1.1.0. Consider v1.2.0 only after CI, Beta testing and manual Windows validation.

## Non-negotiable constraints

- Never store or log XIVLauncher passwords.
- Never write OTP secrets or live TOTP codes into files, logs or GitHub.
- Never terminate a process without matching PID, start time and full executable path.
- Never let Beta overwrite Stable data or bypass backup verification.
- Preserve user settings, accounts and profile data.
- Do not claim a build, installer, release or test succeeded without tool/CI evidence.
- Font pack imports must remain disabled until explicitly enabled and must never copy untrusted files outside the managed TTMP payload.
- Never inject XivAlexander DLLs or modify game data as a side effect of Font Manager.

## Session update template

```markdown
## YYYY-MM-DD — <task>
- Branch / commit:
- Goal:
- Changes:
- Build:
- Automated tests:
- Manual Windows test:
- Evidence (Actions / PR / logs):
- Remaining risks:
- Next step:
```
