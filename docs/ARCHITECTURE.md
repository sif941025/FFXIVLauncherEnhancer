# Architecture Notes — FFXIV Launcher Enhancer

These notes are a high-level map derived from the current README. Inspect actual source types and file paths before editing; add verified paths as the codebase is mapped.

## Functional areas

- Account discovery and selection: reads XIVLauncher-managed account list; passwords remain with XIVLauncher.
- Launch orchestration: launches the selected account and chooses normal, Dalamud-disabled or all-plugins-disabled mode.
- OTP: per-account TOTP secret stored in Windows Credential Manager; display, countdown, copy and dialog autofill.
- Process/session tracking: associates launched FFXIV process with account, mode, PID, start time and executable path.
- Safe termination: verifies PID, process start time and full executable path before terminating a tracked process.
- Launcher lifecycle: handles the specific XIVLauncher instance started by Enhancer and optional post-game close behavior.
- Settings and shortcuts: launcher path, behavior toggles, built-in and custom HTTP/HTTPS shortcuts.
- Beta channel: separate installation/data paths, stable backup validation and rollback.
- Dalamud profile isolation: shared or named profiles; copying plugin/config/UI/VFS data and rebasing standard devPlugins paths.

## Security boundaries

- Password ownership: XIVLauncher only.
- OTP secret storage: Windows Credential Manager only.
- Process identity: PID + start time + full executable path; no process-name-only termination.
- Stable/Beta: independent data and install roots; backup verification before switching/rollback.
- External downloads: verify source URL, expected asset and published SHA-256 before launching installer.

## Source inspection checklist

Before changing a feature, locate:
- Application entry point and dependency registration.
- Main window and secondary settings/account dialogs.
- Account discovery and launch argument construction.
- OTP/Credential Manager service and TOTP generation.
- Process tree/session tracking and safe termination.
- Launcher window lifecycle monitoring.
- Stable/Beta install/update/backup/rollback.
- Dalamud profile copy, path rebasing and deletion guards.
- Localization/resources and UI styles.
- CI workflows, test projects, installer packaging and updater.

Record actual source paths, key types and state transitions after verifying them in the current branch.
