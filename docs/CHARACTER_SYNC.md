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

## Automatic sync before login

1. Save a full-folder snapshot from the source character.
2. In **XIVLauncher account**, select the account you use to launch the target character.
3. In **Target character folder**, select the target `FFXIV_CHR...` folder you have already identified.
4. Click **Link**. If XIVLauncher does not provide a remembered character name and world, Enhancer asks you to confirm that this manually selected folder belongs to the character launched by this account.
5. Later, launch that account from Enhancer. The latest source snapshot is copied into the linked target folder before XIVLauncher opens.
6. Use **Unlink** to remove the automatic mapping.

XIVLauncher's `ChosenCharacterName` and `ChosenCharacterWorld` fields are optional and may be empty even after a successful login. Empty fields no longer prevent a manual link. When both the current account and saved mapping contain a character name and world, Enhancer compares them and blocks the sync if they conflict. When that identity is unavailable, Enhancer uses the target folder explicitly selected by the user and reports that it could not verify the character identity.

This mapping is per XIVLauncher account ID. If one service account can launch multiple in-game characters, make sure the account's next login is the character corresponding to the selected target folder. The launcher does not provide enough information to distinguish multiple in-game characters when those identity fields are empty.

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
- Missing XIVLauncher chosen-character fields do not block a manually confirmed account-to-folder mapping. If the launcher provides both saved and current character identity, mismatches are still blocked; if identity is unavailable, the explicitly selected target folder is used and the UI reports that it could not verify the character.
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
