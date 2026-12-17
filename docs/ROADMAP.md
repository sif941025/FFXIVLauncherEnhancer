# Roadmap — FFXIV Launcher Enhancer

> Working checklist only. Reconcile against current source, GitHub Issues/PRs and latest CI before assigning status.

## Immediate verification

- [ ] Confirm current app version, branch HEAD and latest installer/portable artifacts.
- [ ] Review the most recent account-switching and right-side panel UI changes.
- [ ] Verify OTP shortcut deletion guard and visual pressed/armed feedback.
- [ ] Verify account switching does not flash the wrong language before localized UI settles.
- [ ] Verify right-side panel first-open animation/rendering is smooth.
- [ ] Verify quick update check on startup and user confirmation behavior, if present in current source.
- [ ] Confirm latest GitHub Actions build and installer output.

## Reliability and security

- [ ] Regression tests for process identity and safe termination.
- [ ] Regression tests for stable/beta isolation and backup/rollback validation.
- [ ] Regression tests for profile copy, plugin configuration and devPlugins path rebasing.
- [ ] Ensure OTP secrets never enter logs or files.
- [ ] Ensure account switching and startup are resilient to slow XIVLauncher initialization.

## UX and maintenance

- [ ] Keep main screen focused; move low-frequency settings to Settings.
- [ ] Check all supported UI languages for clipping, contrast and transient wrong-language rendering.
- [ ] Keep keyboard shortcuts discoverable and guarded destructive actions deliberate.
- [ ] Keep README, release notes, installer metadata and in-app version aligned.
- [ ] Convert confirmed regressions into reproducible test cases or GitHub Issues.

## Status vocabulary

- `TODO`: not started.
- `IN_PROGRESS`: actively being implemented.
- `CI_PASS`: automated build/tests pass; not necessarily manually validated.
- `MANUAL_TEST_REQUIRED`: requires Windows/user validation.
- `DONE`: acceptance criteria verified and evidence recorded.


## Standalone Font Manager — Draft PR #28 (unreleased)

- [x] Add separate Fonts entry point and Font Manager window.
- [x] Add official FontChanger generator download with SHA-256 verification.
- [x] Import generated TTMP2 files into Enhancer-owned XivAlexander mod folders.
- [x] Disable new packs before copying their contents.
- [x] Add list, enable, disable and delete operations.
- [x] Block enable/disable/delete while an FFXIV game process is detected.
- [x] Add archive size, entry-count, symlink and path-traversal protections.
- [x] Add 11 automated font-profile tests; latest passing CI reported 11/11.
- [x] Verify latest PR #28 Windows CI after explicit System.IO imports were added (run #498 succeeded).
- [x] Review installer/portable artifact uploads and full build logs; Stable and Beta build artifacts were uploaded.
- [ ] Manual Windows test of FontChanger v0.0.0.13, ChnAXIS output, TTMP2 import and in-game Chinese glyphs.
- [ ] Validate XivAlexander Stable runtime, multi-client shared profile behavior and restart requirement.
- [ ] Validate Traditional Chinese localization and layout at supported display scaling.
- [x] Keep Stable v1.1.0 unchanged; candidate target remains v1.2.0 after validation.
