# Development Workflow — FFXIV Launcher Enhancer

## Before editing

- [ ] Confirm branch, HEAD SHA and working-tree assumptions.
- [ ] Read `AI_CONTEXT.md` and `docs/HANDOFF.md`.
- [ ] Inspect the exact UI and service code involved.
- [ ] Read recent commits, open PRs and latest Actions logs.
- [ ] Identify reproducible steps and acceptance criteria.

## Change policy

- Prefer small, isolated changes.
- Preserve existing settings, account mappings and profile compatibility.
- Avoid changing process lifecycle or launch arguments without tracing all related paths.
- Do not remove existing controls or features unless explicitly requested.
- Keep UI labels localized consistently; test both supported languages if localization exists.
- Never expose OTP/password/account secrets in logs, UI diagnostics or artifacts.

## Security validation

- Test PID reuse, executable-path mismatch and process-start-time mismatch for process termination.
- Confirm only tracked session processes can be closed.
- Confirm passwords remain managed by XIVLauncher.
- Confirm OTP secrets remain in Credential Manager and never appear in logs.
- Confirm Beta updates cannot overwrite Stable data.
- Confirm rollback rejects missing/corrupt backup.
- Confirm profile operations are blocked while game processes are active.
- Confirm custom shortcut URLs are restricted to HTTP/HTTPS.

## Build and test

Inspect the current solution/project and workflow files first. Run restore, Release build, unit/integration tests and installer packaging as applicable. Inspect actual Actions logs and artifacts. A successful compile does not prove UI behavior or Windows process lifecycle correctness.

## Manual regression checklist

- Add/switch accounts without UI flicker or language flash.
- Verify account list refresh and launch mode selection.
- Show/hide OTP and delete stored OTP only through the intended guarded UX.
- Verify shortcut add/edit/delete and persistence.
- Launch with each mode and confirm correct plugin environment.
- Verify game-to-launcher process association and post-game behavior.
- Verify Stable/Beta install, update, backup and rollback.
- Create/copy/delete isolated Dalamud profiles and inspect path rebasing.
- Test restart/update with existing user data.

## Release checklist

- [ ] CI build/tests pass.
- [ ] Installer and portable outputs are correct.
- [ ] Version and release channel match.
- [ ] Update metadata and download hashes verified.
- [ ] Changelog and README updated.
- [ ] Stable/Beta isolation and rollback checked.
- [ ] Manual Windows regression status recorded.
- [ ] Handoff and roadmap updated.
