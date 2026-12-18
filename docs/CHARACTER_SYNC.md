# Character Sync (Beta)

Character Sync uses one selected master character as the source of truth and an explicit list of target character folders. It does not depend on XIVLauncher identifying the character selected for a particular account.

## Initial setup

1. Open Character Sync and confirm the FFXIV character data directory.
2. Select the character whose settings should be the master source. Give it a friendly name in the folder label field if desired.
3. In **Add a sync target**, select another detected `FFXIV_CHR...` folder. Optionally enter a friendly name, then click **Add to sync list**.
4. Repeat for every character that should receive the master settings. Only folders explicitly added to this list can be modified by this feature.
5. Use the checkbox in the target list to opt each character into or out of automatic launch-time synchronization.
6. Enable **Automatically sync enabled targets before launching FFXIV** only when the master and target list are ready.

The master folder cannot also be a sync target. If you change the master later and it is already in the target list, remove it from the list before syncing.

## Automatic sync before launch

When the global automatic-sync switch is enabled, launching a game through Enhancer does the following before opening XIVLauncher:

1. Reads the latest contents of the selected master character folder and creates a fresh full-folder snapshot. It does not reuse an old snapshot.
2. Synchronizes every target whose **Auto sync** checkbox is enabled.
3. Creates a complete, independent backup of each target before changing it.
4. Verifies the snapshot payload and applies it to each target. A failed target is reported, while the remaining targets are still attempted.
5. If every enabled target succeeds, Enhancer proceeds to launch XIVLauncher. If any target fails, the launch is cancelled so the player is not told that a partially completed batch succeeded.

This does not use the selected XIVLauncher account, `ChosenCharacterName`, or `ChosenCharacterWorld`. It therefore works even if XIVLauncher does not expose the selected in-game character. The tradeoff is intentional: every enabled target is updated before every launch through Enhancer, not just the character associated with the selected launcher account.

The automatic-sync switch is off by default for new installations. Existing per-account mappings are migrated to target folders; if the old installation had mappings and no new target list yet, automatic sync is enabled to preserve the previous opt-in intent. Migrated mappings are then cleared and are no longer used.

Automatic sync runs only when the game is launched through Enhancer. Starting XIVLauncher directly or using another shortcut bypasses this pre-launch step.

## Manual synchronization

- **Sync selected now** updates only the selected target, even if its automatic-sync checkbox is off.
- **Sync all enabled targets now** updates every target whose checkbox is on.
- **Restore selected backup** restores the last complete pre-sync backup for the selected target.
- **Save Full Folder Snapshot** manually captures the current master folder. Launch-time and manual target syncs create a new fresh snapshot automatically, so saving a snapshot first is not required.

A manual batch tries every selected target. Each successful target keeps its own backup. If one target fails, other targets are still attempted and the result lists successes and failures separately.

## Copy behavior and safety

- All files are copied, including unknown or newly added DAT files.
- All nested folders are copied, including the log folder and local chat history.
- A master file overwrites a target file at the same relative path.
- Files and folders that exist only on the target are kept, matching the normal Windows Explorer copy/replace behavior.
- The target keeps its own `FFXIV_CHR` folder ID. Enhancer copies the contents into the existing target folder; it does not rename the target folder to the master's ID.
- Every target is fully backed up before it is changed. Snapshot payloads are verified before target files are modified. If a copy fails, Enhancer attempts to restore that target from its complete pre-sync backup.
- If an FFXIV client is running, Enhancer warns before manual or automatic synchronization. You may continue or cancel. Declining an automatic-sync warning skips that sync for the launch but does not block the game from opening.
- For best results, log out of the source character to the title screen before syncing. An open client may still write its in-memory character state to disk during saves or when the character/client exits; closing FFXIV remains safest.
- Only direct FFXIV_CHR child folders are accepted. Character folders or nested entries that are symbolic links / reparse points are rejected rather than followed.
- Local chat history is included. Review the target list carefully before syncing folders used by another person.

Snapshots and target backups are stored under:

- Stable: %LOCALAPPDATA%\SIF Shifts\FFXIVLauncherEnhancer\CharacterSync
- Beta: %LOCALAPPDATA%\SIF Shifts\FFXIVLauncherEnhancer-Beta\CharacterSync

Stable and Beta storage are deliberately isolated.
