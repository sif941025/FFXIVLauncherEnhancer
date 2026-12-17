# Beta testing channel

The Stable application includes a **測試版通道** switch under Settings.

1. In Stable Settings, enable **啟用測試版開關**.
2. Choose **備份資料並安裝最新測試版**.
3. Enhancer snapshots its Stable-owned settings, isolated Dalamud profiles, and game-session records into a verified ZIP archive. The archive is stored outside both Stable and Beta data roots.
4. The app fetches the latest GitHub Beta prerelease, verifies the installer SHA-256 digest, and launches the Beta installer.

Stable and Beta continue to use separate installation folders, settings folders, isolated profile roots, game-session records, and OTP credential namespaces. The Beta installer does not replace the Stable executable.

## Returning to Stable

Open **FFXIV Launcher Enhancer Beta → Settings → 返回正式版**. The action is enabled only when a verified Stable backup is available and the Stable installation can be located.

Before restoring, close FFXIV. The rollback validates the backup manifest and every archived file hash before replacing anything. It restores the exact Stable settings/profile/session snapshot, explicitly turns the Stable Beta switch off, then starts the installed Stable executable. Beta-only data remains in the separate Beta directory and is not merged into Stable. The rollback archive is retained until a later Stable-to-Beta switch creates a new snapshot.

The backup covers Enhancer-owned files under:

- `%APPDATA%\SIF Shifts\FFXIVLauncherEnhancer`
- `%LOCALAPPDATA%\SIF Shifts\FFXIVLauncherEnhancer` (excluding update caches and runtime logs)

XIVLauncher's own account data, passwords, and credential vault are not copied or modified. OTP secrets remain in Windows Credential Manager under the Stable-specific credential names; Beta uses separate names.

## Release versioning

Stable currently uses `v1.0.4`. The next major development line uses Beta prereleases named `beta-1.1.0.<run-number>`. Each Beta build keeps the `1.1.0` feature version and uses the GitHub Actions run number as its fourth version component. The next stable promotion will use `v1.1.0`. Beta installs side-by-side with Stable.

## SqPack Font Manager Beta test

The Fonts window can import TTMP2 font packs, preview their resources, apply a constrained set of FDT/TEX resources to SqPack, and restore the pre-transaction files. No XivAlexander or runtime-hook DLL is used.

1. Open **Fonts** in Enhancer.
2. Use **Download Font Generator** to install the official FontChanger generator (the download is checked against its published SHA-256).
3. Create a font pack and export it as .ttmp2.
4. Import the TTMP2 package into Enhancer. The app verifies the archive and stores it under its own FontProfiles directory.
5. For Wizard packages, select the exact options, then choose **Preview SqPack Plan**.
6. Select the FFXIV game folder, review the paths and resource count, fully close every FFXIV game process, then choose **Apply to SqPack**.
7. Keep the generated backup. **Restore Original** returns DAT0, INDEX and INDEX2 to the transaction's pre-apply state.

Legacy .ttmp imports and loose .mpl imports have been removed. TTMP2 manifest version 1.3s remains supported.

**Scope limitation:** this first writer only handles existing resources under common/font with FDT/TEX files in the Windows International client's 000000.win32.dat0 repository. It updates 000000.win32.index and 000000.win32.index2; it does not add new resource paths, support other DAT numbers, or apply general game mods. It refuses to write while FFXIV is running. It creates SHA-256-verified backups of all three repository files, stages and validates the updated DAT/index files, journals each commit stage, and attempts automatic rollback after a failed commit. Restore is blocked when the FFXIV game version no longer matches the backup version.

The writer has passed synthetic INDEX/INDEX2, DAT0, backup, restore and interruption-recovery tests, and the TTMP2 1.3s FDT/TEX block layouts have been checked. It has **not yet been integration-tested against a complete copied FFXIV installation**. Treat Apply as an experimental Beta feature, make a separate game backup before first use, and restore fonts before allowing the game to update.

For the International client, choose the ChnAXIS font preset for Chinese glyph coverage. The selected Windows font must contain the required glyphs.