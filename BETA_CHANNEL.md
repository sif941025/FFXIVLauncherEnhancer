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

Stable is being promoted to `v1.2.4` with per-account XIVLauncher processes. New account launches start a dedicated XIVLauncher instance with that account's `--account` ID; only a retry for the same pending account reuses its exact launcher PID and start time. Beta prereleases continue to use `beta-1.2.0.<run-number>`; each Beta build keeps the `1.2.0` feature version and uses the GitHub Actions run number as its fourth version component. Beta installs side-by-side with Stable.

## TexTools-backed Font Manager Beta test

The Fonts window retains Enhancer's TTMP2 package library and preview UI. Game installation, resource writes, mod enable/disable, and uninstall are delegated to TexTools' `xivModdingFramework` transaction and mod-list APIs. The custom Enhancer DAT/INDEX writer has been removed from this development branch.

1. Open **Fonts** in Enhancer.
2. Use **Download Font Generator** to install the official FontChanger generator (the download is checked against its published SHA-256).
3. Create a font pack and export it as `.ttmp2`.
4. Import the TTMP2 package into Enhancer. The package is validated and stored under the Enhancer FontProfiles directory.
5. Select the target FFXIV game folder and choose the exact wizard options.
6. Choose **Preview Font Package**. Only `common/font/*.fdt` and `common/font/*.tex` entries are eligible for the TexTools install call; non-font resources in a larger package are excluded.
7. Close every FFXIV game client, then choose **Install Font Mod**. TexTools records the mod in its mod list and uses its own transaction flow.
8. Use **Disable Font Mod** to return those resources to their previous offsets while keeping the profile installed. Use **Uninstall & Delete** to remove the TexTools mod-pack entry and the stored TTMP2 profile.

The game client must be closed before install, enable, disable, or uninstall. The framework initializes its game cache on first use; this may take longer than later operations. The first implementation is Beta-only and has not yet passed a full in-game Apply → launch → disable/uninstall test on a disposable game installation. Back up the game before testing.

The integration pins TexTools `xivModdingFramework` version 3.1.1.7 at commit `25b3ae72099c12915eb68a574d1e2b40cee0d1c9`. The framework is GPL-3.0; the Enhancer project adopts GPL-3.0 for this integrated distribution. See `LICENSE` and `THIRD_PARTY_NOTICES.md`.
