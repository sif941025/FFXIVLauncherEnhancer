# Character Sync (Beta)

Character Sync transfers a complete local FFXIV character folder (FFXIV_CHR...) to another character folder. This mirrors the normal Windows Explorer folder-copy workflow instead of limiting transfers to a fixed list of DAT files.

## Workflow

1. Exit every FFXIV client.
2. Open Character Sync in Enhancer.
3. Confirm the FFXIV character data directory.
4. Select the source character and click **Save Full Folder Snapshot**.
5. Select the target character and click **Copy Full Folder to Target**.
6. Confirm the operation. Enhancer backs up the entire target folder, then copies every source file and subfolder into the target.
7. Use **Restore Latest Backup** to return the target folder to its exact pre-sync contents.

## Copy behavior

- All files are copied, including unknown or newly added DAT files.
- All nested folders are copied, including the log folder and chat history.
- A source file overwrites a target file at the same relative path.
- Files and folders that exist only in the target are kept, matching the normal Windows Explorer copy/replace behavior.
- The target keeps its own FFXIV_CHR folder ID. Enhancer copies the contents into the existing target folder; it does not rename the target folder to the source ID.
- Full automatic login sync uses this same full-folder behavior. The UI warns that this includes local chat-history files.

Because the log folder is included, the source character's local chat-history files are copied too. Review this before using the feature on a character belonging to another person.

## Safety behavior

- Snapshot, apply and restore are blocked while any FFXIV game process is running.
- Only direct FFXIV_CHR child folders are accepted.
- Character folders or nested entries that are symbolic links / reparse points are rejected rather than followed.
- Every source snapshot file and every target backup file is recorded with a relative path, length and SHA-256 hash.
- The entire target folder is backed up before a copy begins.
- The snapshot payload is verified before any target file is changed.
- If the copy fails, Enhancer attempts to restore the entire target folder from the pre-sync backup.
- Manual restore removes files introduced after the backup and restores files and directories that existed before the sync.
- The target folder ID is never changed.

Snapshots and target backups are stored under:

- Stable: %LOCALAPPDATA%\SIF Shifts\FFXIVLauncherEnhancer\CharacterSync
- Beta: %LOCALAPPDATA%\SIF Shifts\FFXIVLauncherEnhancer-Beta\CharacterSync

Stable and Beta storage are deliberately isolated.

## Existing selective-file snapshots

Older snapshots created by the previous selective-DAT implementation are retained on disk, but they are not used for full-folder sync. Save a new full-folder snapshot from the source character before applying or linking automatic sync.
