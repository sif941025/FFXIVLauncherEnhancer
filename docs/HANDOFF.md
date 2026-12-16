# Current Development Handoff — FFXIV Launcher Enhancer

**Last initialized:** 2026-12-16  
**Repository:** `sif941025/FFXIVLauncherEnhancer`  
**Branch:** `main`  
**Version:** verify from current project/installer/release metadata before work; README feature notes are not a substitute for the live version.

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
