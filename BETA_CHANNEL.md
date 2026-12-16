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

Stable now uses `v1.1.0`. Beta prereleases use the separate `beta-1.1.0.<run-number>` tag format and remain installed side-by-side with Stable. Each Beta build uses the GitHub Actions run number as its fourth version component.

Version `1.1.0` promotes the tested Beta feature set to Stable, including Google Authenticator migration QR import, local QR image decoding, clipboard image paste, and the OTP dialog scrolling improvements. The QR migration data is parsed locally; OTP secrets continue to be stored in Windows Credential Manager.
