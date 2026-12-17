# Current Development Handoff — FFXIV Launcher Enhancer

**Last initialized:** 2026-12-17  
**Repository:** `sif941025/FFXIVLauncherEnhancer`  
**Branch:** `feature/sqpack-resource-loader` (base `f2c1c9a7c771df3a854d7dbc861540a715bb0490`)  
**Version:** verify from current project/installer/release metadata before work; README feature notes are not a substitute for the live version.

## 2026-12-17 — SqPack resource loader (Scheme A)

- User selected pre-launch SqPack modification instead of XivAlexander runtime resource hooking.
- Created isolated branch `feature/sqpack-resource-loader`; `main` remains unchanged.
- Added `Ttmp2Inspector` and `Ttmp2InspectionResult` for read-only TTMP2 manifest parsing. The inspector does not extract archive paths to disk and does not write game files.
- Added automated tests for legacy/simple packages, wizard options, `IsDefault` preservation, MPD bounds, path traversal, missing MPD, corrupt archives, and extension rejection.
- Added a read-only Font Resource Manager window to select and inspect TTMP2 packages. It shows package metadata, resource entries, wizard options, and validation warnings; it has no apply/write action.
- Inspected the user's `Untitled.ttmp2`: `TTMPVersion=1.3s`, 86 entries (54 FDT / 32 TEX), all `IsDefault=true`; archive ranges fit the MPD entry. This validates container/manifest structure only, not binary font validity.
- Evaluated `TexTools/xivModdingFramework` v3.1.1.7 (netstandard2.0, GPL-3.0) as the SqPack writer candidate. Do not reference it directly from the WPF app; resolve worker packaging/licensing before distribution.
- No SqPack writes or backups are enabled yet. Worker licensing and the write/restore implementation remain pending.

## Current documented baseline

README describes account switching, launch modes, OTP through Windows Credential Manager, tracked game/launcher process lifecycle, custom shortcuts, Stable/Beta separation with validated rollback, and isolated Dalamud profiles. README includes profile-isolation notes labelled v0.1.19; verify current code and latest CI before assuming this is the latest version.

## Recent user-reported work areas (verify against current source)

- First-open rendering/animation of the right-side panel feels stuttery.
- OTP secret deletion should use a deliberate guarded keyboard shortcut with clear visual feedback.
- Right-side panel language should not briefly flash the wrong locale during account switching.
- Startup should quickly check for updates and ask before applying an update.
- Account creation UI and destructive account removal should remain deliberate and protected.

These are carry-over reports from development conversations, not proof that the current branch still contains the defects.

## Next actions

1. Inspect latest branch HEAD, version metadata, open PRs and recent Actions.
2. Map the current UI structure and identify the right-side panel/account-switching lifecycle.
3. Confirm which reported UX fixes are already implemented; do not duplicate or regress them.
4. Review OTP secret add/delete paths and ensure secrets remain in Credential Manager.
5. Review update-check and installer/update flows for safe user confirmation and Stable/Beta separation.
6. Build, run automated tests and perform manual Windows regression tests.
7. Update this handoff with exact commit and evidence.

## Non-negotiable constraints

- Never store or log XIVLauncher passwords.
- Never write OTP secrets or live TOTP codes into files, logs or GitHub.
- Never terminate a process without matching PID, start time and full executable path.
- Never let Beta overwrite Stable data or bypass backup verification.
- Preserve user settings, accounts and profile data.
- Do not claim success without CI/manual evidence.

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
