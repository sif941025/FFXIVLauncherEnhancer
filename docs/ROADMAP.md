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
