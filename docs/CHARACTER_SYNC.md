# Character Sync (Beta)

Character Sync stores a local snapshot of selected per-character FFXIV settings and can apply those files to a different character folder.

## User workflow

1. Exit every FFXIV client.
2. Open Character Sync in Enhancer.
3. Confirm the character data directory. By default, Enhancer checks the Windows Documents location used by FFXIV.
4. Select the source character folder and click Save Source Snapshot.
5. Select a different target character folder. A friendly label can be assigned to make FFXIV_CHR folder IDs easier to recognize.
6. Select the setting files to transfer and click Apply Snapshot to Target.
7. Confirm the operation. Enhancer verifies the snapshot, backs up the target files, and then copies only the selected files.
8. Use Restore Latest Backup to restore the most recent pre-sync target state.

Snapshots and target backups are stored under:

- Stable: %LOCALAPPDATA%\SIF Shifts\FFXIVLauncherEnhancer\CharacterSync
- Beta: %LOCALAPPDATA%\SIF Shifts\FFXIVLauncherEnhancer-Beta\CharacterSync

Stable and Beta storage are deliberately isolated.

## Supported file list

| File | Purpose shown in community-maintained references | Default |
|---|---|---:|
| ADDON.DAT | HUD and window layout | On |
| HOTBAR.DAT | Hotbar / cross-hotbar contents | On |
| KEYBIND.DAT | Key bindings | On |
| COMMON.DAT | Character settings | Off |
| CONTROL0.DAT | Keyboard and mouse settings | Off |
| CONTROL1.DAT | Gamepad controls | Off |
| LOGFLTR.DAT | Chat filters | Off |
| MACRO.DAT | Individual macros | Off |

The game file formats are opaque and are not parsed or edited. File-purpose mappings come from community-maintained references rather than a complete official file-format specification. In particular, HUD positioning can require adjustment on a different display resolution, and macros can contain language-specific commands. Shared macros, system-wide configuration, gear sets, inventory arrangement, screenshots, character appearance and chat logs are not included.

## Optional login-time sync

An account can be linked to a target character folder. Enhancer records the character name and world currently remembered by XIVLauncher as a guard. When Launch Game is clicked, Enhancer applies the latest source snapshot to that target folder before opening XIVLauncher.

Automatic sync is opt-in per account. If XIVLauncher now remembers a different character, the source snapshot is missing, the game is running, or the operation fails, Enhancer blocks that login attempt rather than proceeding with uncertain settings.

## Safety behavior

- Character capture, apply and restore are blocked while any ffxiv_dx11 or ffxiv process is running.
- Only direct FFXIV_CHR child folders and the exact allow-listed file names above are accepted.
- Symbolic-link character folders are excluded.
- Every snapshot and backup file has a SHA-256 hash recorded in its manifest.
- A target backup is created before applying any file.
- Target files are written through temporary files and rename.
- On an apply failure, Enhancer attempts to roll back from the just-created backup.
- A selected file absent from the snapshot blocks the whole apply operation; it is not silently skipped.

This feature is a local file snapshot/copy helper. It does not call or automate the official FFXIV Configuration Sharing service.
