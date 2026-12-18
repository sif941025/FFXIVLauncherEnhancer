# Character Sync (Beta)

Character Sync transfers a complete local FFXIV character folder (FFXIV_CHR...) to another character folder. This mirrors the normal Windows Explorer folder-copy workflow instead of limiting transfers to a fixed list of DAT files.

## Workflow

1. For the most consistent result, log out of the source character to the title screen before capturing its files. Closing the entire FFXIV client is safest, but is not required.
2. Open Character Sync in Enhancer and confirm the FFXIV character data directory.
3. Select the source character and click **Save Full Folder Snapshot**.
4. Select the target character and click **Copy Full Folder to Target**.
5. Confirm the operation. Enhancer backs up the entire target folder, verifies the snapshot, then copies every source file and subfolder into the target.
6. Use **Restore Latest Backup** to return the target folder to its exact pre-sync contents.

If an FFXIV client is still running, Enhancer displays a risk warning before a manual snapshot, copy or restore. You may cancel or continue without closing the client.

## Copy behavior

- All files are copied, including unknown or newly added DAT files.
- All nested folders are copied, including the log folder and chat history.
- A source file overwrites a target file at the same relative path.
- Files and folders that exist only in the target are kept, matching the normal Windows Explorer copy/replace behavior.
- The target keeps its own FFXIV_CHR folder ID. Enhancer copies the contents into the existing target folder; it does not rename the target folder to the source ID.
- Full automatic login sync uses this same full-folder behavior. The UI warns that this includes local chat-history files.

Because the log folder is included, the source character's local chat-history files are copied too. Review this before using the feature on a character belonging to another person.

## Safety behavior

- Snapshot, apply and restore are allowed while an FFXIV game process is running, but Enhancer warns first and lets the user cancel or continue.
- For best results, log out of the character to the title screen before copying. The open client may still write its in-memory character state to disk during saves or when the character/client exits, potentially overwriting copied data. Fully closing FFXIV remains the safest option.
- Automatic sync before login also warns when a game client is already running. If the user cancels, that automatic copy is skipped for the launch, but launching through XIVLauncher is not blocked.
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
